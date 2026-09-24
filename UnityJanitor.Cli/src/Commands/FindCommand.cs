using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.ProjectDiscovery;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// find：只读工程盘点。刻意只做扫描、不印下一步命令——扫描结果的交接（选工程 → 带入清理/归档）
/// 是 GUI 的职责；agent 侧的编排由 agent 读 JSON 自己完成（2026-09-24 与用户敲定）。
/// </summary>
internal static class FindCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var rootsArg = new Argument<string[]>("roots") {
            Description = "Directory trees to scan for Unity projects (one or more)",
            Arity = ArgumentArity.OneOrMore,
        };
        var depthOpt = new Option<int>("--depth") {
            Description = "Directory depth to descend (0 = root only, default 4)",
            DefaultValueFactory = _ => 4,
        };
        var sizesOpt = new Option<bool>("--library-sizes") {
            Description = "Also compute Library folder sizes (full size walk per project, slower)",
        };
        var cmd = new Command("find", "Discover Unity projects under one or more trees: version, Library presence, VCS, activity (read-only)");
        cmd.Arguments.Add(rootsArg);
        cmd.Options.Add(depthOpt);
        cmd.Options.Add(sizesOpt);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunScanAsync(ctx, pr.GetValue(rootsArg)!, pr.GetValue(depthOpt), pr.GetValue(sizesOpt)).ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunScanAsync(CliContext ctx, IReadOnlyList<string> roots, int depth, bool librarySizes) {
        var writer = new CliWriter(ctx);
        var missing = roots.Where(r => !Directory.Exists(r)).ToList();
        if (missing.Count > 0) {
            return writer.Fail($"Directory not found: {string.Join(", ", missing)}.", "Check the paths.", CliExitCodes.UsageError);
        }
        try {
            var options = new ProjectDiscoveryOptions { Depth = depth, IncludeLibrarySizes = librarySizes };
            var projects = await ProjectFinder.FindAsync(roots, options, ctx.CreateScanProgress("find", "projects found"), ctx.Ct)
                .ConfigureAwait(false);
            var sorted = projects.OrderBy(p => p.ProjectPath, StringComparer.Ordinal).ToList();
            return writer.Report(
                new FindReport(roots, depth, librarySizes, sorted),
                TextRenderers.RenderFind(sorted, roots, depth),
                JsonContext.Default.FindReport);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
