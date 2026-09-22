using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.Archiving;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// archive：压 zip，非破坏（可重跑复原），不加 --execute 门。
/// 排除清单 = 引擎默认 + 各工程版本控制忽略规则 + --exclude 追加，与 GUI 口径一致。
/// </summary>
internal static class ArchiveCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var projectsArg = new Argument<string[]>("projects") {
            Description = "Unity project roots to archive",
            Arity = ArgumentArity.OneOrMore,
        };
        var outputOpt = new Option<string>("--output", "-o") {
            Description = "Output directory for the zip file(s), created if missing",
            Required = true,
        };
        var singleOpt = new Option<bool>("--single") {
            Description = "Pack all projects plus misc files under --root into one zip (default: one zip per project)",
        };
        var rootOpt = new Option<string>("--root") {
            Description = "Scan root for misc files in --single mode (default: common ancestor of the projects)",
        };
        var fastestOpt = new Option<bool>("--fastest") { Description = "Fastest compression (larger zips)" };
        var noSkipOpt = new Option<bool>("--no-skip-compressed") {
            Description = "Compress already-compressed formats (png/mp4/zip...) instead of storing them",
        };
        var excludeOpt = new Option<string>("--exclude") {
            Description = "Extra names to exclude, comma-separated (default excludes always apply)",
        };

        var cmd = new Command("archive", "Zip Unity projects (links are materialized; excludes Library and caches by default)");
        cmd.Arguments.Add(projectsArg);
        cmd.Options.Add(outputOpt);
        cmd.Options.Add(singleOpt);
        cmd.Options.Add(rootOpt);
        cmd.Options.Add(fastestOpt);
        cmd.Options.Add(noSkipOpt);
        cmd.Options.Add(excludeOpt);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunAsync(
                    ctx,
                    pr.GetValue(projectsArg)!,
                    pr.GetValue(outputOpt)!,
                    pr.GetValue(singleOpt),
                    pr.GetValue(rootOpt),
                    pr.GetValue(fastestOpt),
                    !pr.GetValue(noSkipOpt),
                    pr.GetValue(excludeOpt))
                .ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunAsync(
        CliContext ctx,
        IReadOnlyList<string> projectPaths,
        string outputDirPath,
        bool singleArchive,
        string? rootPath,
        bool fastestCompression,
        bool skipCompressedAssets,
        string? excludeText) {
        var writer = new CliWriter(ctx);
        foreach (var projectPath in projectPaths) {
            if (CommandKit.ValidateUnityProject(projectPath) is { } error) {
                return writer.Fail(error, null, CliExitCodes.UsageError);
            }
        }

        string scanRootPath;
        if (!singleArchive) {
            scanRootPath = projectPaths[0]; // 单包之外的杂项收集用不到 scanRoot，引擎忽略该参数
        } else if (!string.IsNullOrEmpty(rootPath)) {
            scanRootPath = rootPath;
            if (!Directory.Exists(scanRootPath)) {
                return writer.Fail($"Directory not found: {scanRootPath}.", "Check the --root path.", CliExitCodes.UsageError);
            }
        } else {
            var ancestor = CommandKit.CommonAncestor(projectPaths);
            if (ancestor is null || CommandKit.IsDriveRoot(ancestor)) {
                return writer.Fail(
                    "Cannot infer a safe scan root for misc files (projects are on different volumes, or their common ancestor is a drive root).",
                    "Pass --root explicitly to choose where misc files are collected from.",
                    CliExitCodes.UsageError);
            }
            scanRootPath = ancestor;
        }

        // 默认排除 + 各工程版本控制忽略（GUI 同款合并，仅取消了 8 个的 UI 截断）+ --exclude 追加
        var excludes = new HashSet<string>(ArchiveOptions.DefaultExcludes, StringComparer.OrdinalIgnoreCase);
        foreach (var projectPath in projectPaths) {
            foreach (var name in await IgnoreRules.CollectAsync(projectPath, ctx.Ct).ConfigureAwait(false)) {
                excludes.Add(name);
            }
        }
        foreach (var name in CommandKit.ParseNameList(excludeText)) {
            excludes.Add(name);
        }

        var options = new ArchiveOptions {
            Excludes = excludes.ToList(),
            SingleArchive = singleArchive,
            OutputDirectory = outputDirPath,
            FastestCompression = fastestCompression,
            SkipCompressedAssets = skipCompressedAssets,
        };
        try {
            var results = await ProjectArchiver.ArchiveAsync(projectPaths, scanRootPath, options, ctx.CreateArchiveProgress(), ctx.Ct)
                .ConfigureAwait(false);
            return writer.Report(
                new ArchiveReport(singleArchive, results),
                TextRenderers.RenderArchive(results),
                JsonContext.Default.ArchiveReport);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
