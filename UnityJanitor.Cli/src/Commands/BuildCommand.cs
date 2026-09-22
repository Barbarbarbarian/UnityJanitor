using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.BuildScanning;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// build scan：只读。刻意不提供删除子命令——目标是 agent 已从扫描拿到的明确路径，
/// 工具不比 rm -rf 多交付任何语义；删除建议直接印在输出里交接给 shell（确认规则写在 SKILL.md）。
/// </summary>
internal static class BuildCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var rootArg = new Argument<string>("root") { Description = "Directory tree to scan for Unity builds" };
        var depthOpt = new Option<int>("--depth") {
            Description = "Directory depth to descend (0 = root only, default 3, same as GUI)",
            DefaultValueFactory = _ => 3,
        };
        var cmd = new Command("build", "Scan for Unity build output folders (exe + _Data, read-only)");
        cmd.Arguments.Add(rootArg);
        cmd.Options.Add(depthOpt);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunScanAsync(ctx, pr.GetValue(rootArg)!, pr.GetValue(depthOpt)).ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunScanAsync(CliContext ctx, string rootPath, int depth) {
        var writer = new CliWriter(ctx);
        if (!Directory.Exists(rootPath)) {
            return writer.Fail($"Directory not found: {rootPath}.", "Check the path.", CliExitCodes.UsageError);
        }
        try {
            var builds = await BuildScanner.ScanAsync(rootPath, depth, ctx.CreateScanProgress("build", "builds found"), ctx.Ct)
                .ConfigureAwait(false);
            var sorted = builds.OrderByDescending(b => b.SizeBytes).ToList();
            return writer.Report(
                new BuildScanReport(rootPath, depth, sorted),
                TextRenderers.RenderBuildScan(sorted, rootPath, depth),
                JsonContext.Default.BuildScanReport);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
