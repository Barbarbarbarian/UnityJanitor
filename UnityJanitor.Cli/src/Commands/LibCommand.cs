using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.LibraryCleaning;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// lib scan / lib clean。
/// clean 的删除目标集由工具从工程结构推导（Library + 勾选缓存目录），调用方只传工程根——
/// 错拼路径也删不到 Assets/Packages，这是它区别于裸 rm -rf 的全部价值。
/// </summary>
internal static class LibCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var lib = new Command("lib", "Unity Library and cache folder cleanup");

        // ── lib scan：只读 ──
        var scanRootArg = new Argument<string>("root") { Description = "Directory tree to scan for Unity projects" };
        var depthOpt = new Option<int>("--depth") {
            Description = "Directory depth to descend (0 = root only, default 3)",
            DefaultValueFactory = _ => 3,
        };
        var scanIncludeOpt = CreateIncludeOption();
        var scan = new Command("scan", "List Unity projects and reclaimable cache sizes (read-only)");
        scan.Arguments.Add(scanRootArg);
        scan.Options.Add(depthOpt);
        scan.Options.Add(scanIncludeOpt);
        var scanPorts = CommandKit.AttachGlobal(scan);
        scan.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, scanPorts, globalOverrides, linked.Token);
            if (!CommandKit.TryParseInclude(pr.GetValue(scanIncludeOpt)!, pr.GetValue(depthOpt), out var options, out var error)) {
                return new CliWriter(ctx).Fail(error!, null, CliExitCodes.UsageError);
            }
            return await RunScanAsync(ctx, pr.GetValue(scanRootArg)!, options).ConfigureAwait(false);
        });

        // ── lib clean：预览（默认）/ --execute ──
        var cleanProjectsArg = new Argument<string[]>("projects") {
            Description = "Unity project roots to clean (targets are derived from project structure)",
            Arity = ArgumentArity.OneOrMore,
        };
        var cleanIncludeOpt = CreateIncludeOption();
        var executeOpt = new Option<bool>("--execute") { Description = "Actually delete (without it: preview only)" };
        var recycleOpt = new Option<bool>("--recycle-bin") { Description = "Send to recycle bin instead of permanent delete" };
        var clean = new Command("clean", "Delete Library and selected cache folders of the given projects (preview unless --execute)");
        clean.Arguments.Add(cleanProjectsArg);
        clean.Options.Add(cleanIncludeOpt);
        clean.Options.Add(executeOpt);
        clean.Options.Add(recycleOpt);
        var cleanPorts = CommandKit.AttachGlobal(clean);
        clean.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, cleanPorts, globalOverrides, linked.Token);
            if (!CommandKit.TryParseInclude(pr.GetValue(cleanIncludeOpt)!, depth: 0, out var options, out var error)) {
                return new CliWriter(ctx).Fail(error!, null, CliExitCodes.UsageError);
            }
            return await RunCleanAsync(ctx, pr.GetValue(cleanProjectsArg)!, options, pr.GetValue(executeOpt), pr.GetValue(recycleOpt))
                .ConfigureAwait(false);
        });

        lib.Subcommands.Add(scan);
        lib.Subcommands.Add(clean);
        return lib;
    }

    static Option<string> CreateIncludeOption() => new("--include") {
        Description = "Extra cache folders to clean: comma list of temp,logs,obj,usersettings, or none (default: all)",
        DefaultValueFactory = _ => "temp,logs,obj,usersettings",
    };

    internal static async Task<int> RunScanAsync(CliContext ctx, string rootPath, LibraryCleanOptions options) {
        var writer = new CliWriter(ctx);
        if (!Directory.Exists(rootPath)) {
            return writer.Fail($"Directory not found: {rootPath}.", "Check the path.", CliExitCodes.UsageError);
        }
        try {
            var entries = await LibraryCleaner.ScanAsync(rootPath, options, ctx.CreateScanProgress("scan", "projects found"), ctx.Ct)
                .ConfigureAwait(false);
            var sorted = entries.OrderByDescending(e => e.TotalSizeBytes).ToList();
            return writer.Report(
                new LibScanReport(rootPath, options.Depth, sorted),
                TextRenderers.RenderLibScan(sorted, rootPath, options.Depth),
                JsonContext.Default.LibScanReport);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }

    internal static async Task<int> RunCleanAsync(
        CliContext ctx, IReadOnlyList<string> projectPaths, LibraryCleanOptions options, bool execute, bool recycleBin) {
        var writer = new CliWriter(ctx);
        var entries = new List<ProjectCleanEntry>();
        foreach (var projectPath in projectPaths) {
            if (CommandKit.ValidateUnityProject(projectPath) is { } projectError) {
                return writer.Fail(projectError, null, CliExitCodes.UsageError);
            }
            try {
                // Depth 0：只判定传入根自身，不向下枚举——目标是这一个工程，不是它下面的子树
                var found = await LibraryCleaner.ScanAsync(projectPath, options, null, ctx.Ct).ConfigureAwait(false);
                if (found.Count == 0) {
                    return writer.Fail(
                        $"No Library folder found in Unity project: {projectPath}.",
                        "Nothing to clean (a project never opened in the Editor has no Library yet).",
                        CliExitCodes.UsageError);
                }
                entries.AddRange(found);
            }
            catch (OperationCanceledException) {
                return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
            }
        }

        if (!execute) {
            var sorted = entries.OrderByDescending(e => e.TotalSizeBytes).ToList();
            return writer.Report(
                new LibCleanReport(Executed: false, recycleBin, sorted, Results: null),
                TextRenderers.RenderLibCleanPreview(sorted, recycleBin),
                JsonContext.Default.LibCleanReport);
        }

        try {
            var results = await LibraryCleaner.DeleteAsync(entries, recycleBin, ctx.CreateDeleteProgress("clean"), ctx.Ct)
                .ConfigureAwait(false);
            int exitCode = results.Any(r => !r.Success) ? CliExitCodes.PartialFailure : CliExitCodes.Success;
            return writer.Report(
                new LibCleanReport(Executed: true, recycleBin, Preview: null, Results: results),
                TextRenderers.RenderLibCleanResults(results, recycleBin),
                JsonContext.Default.LibCleanReport,
                exitCode);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
