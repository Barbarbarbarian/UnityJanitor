using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.Cli.Commands;

/// <summary>guid：扫描一个 Unity 工程内被多个资源共享的 GUID，按组分类。零组是好事，退出码 0。</summary>
internal static class GuidCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var projectArg = new Argument<string>("project") { Description = "Unity project root (the folder containing Assets)" };
        var cmd = new Command("guid", "Scan one Unity project for GUIDs shared by multiple assets (read-only)");
        cmd.Arguments.Add(projectArg);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunAsync(ctx, pr.GetValue(projectArg)!).ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunAsync(CliContext ctx, string projectPath) {
        var writer = new CliWriter(ctx);
        if (CommandKit.ValidateUnityProject(projectPath) is { } error) {
            return writer.Fail(error, null, CliExitCodes.UsageError);
        }
        try {
            var groups = await GuidDuplicateScanner.ScanAsync(projectPath, ctx.CreateScanProgress("guid", "metas parsed"), null, ctx.Ct)
                .ConfigureAwait(false);
            return writer.Report(
                groups,
                TextRenderers.RenderGuidScan(groups),
                JsonContext.Default.IReadOnlyListDuplicateGuidGroup);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
