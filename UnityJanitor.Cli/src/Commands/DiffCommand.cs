using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.Cli.Commands;

/// <summary>diff：按 GUID 对比两个 Unity 工程的资源差异。无差异是好事，退出码 0。</summary>
internal static class DiffCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var projectAArg = new Argument<string>("projectA") { Description = "First Unity project root (the folder containing Assets)" };
        var projectBArg = new Argument<string>("projectB") { Description = "Second Unity project root" };
        var cmd = new Command("diff", "Compare two Unity projects by asset GUID (read-only)");
        cmd.Arguments.Add(projectAArg);
        cmd.Arguments.Add(projectBArg);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunAsync(ctx, pr.GetValue(projectAArg)!, pr.GetValue(projectBArg)!).ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunAsync(CliContext ctx, string rootA, string rootB) {
        var writer = new CliWriter(ctx);
        if (CommandKit.ValidateUnityProject(rootA) is { } errorA) {
            return writer.Fail(errorA, null, CliExitCodes.UsageError);
        }
        if (CommandKit.ValidateUnityProject(rootB) is { } errorB) {
            return writer.Fail(errorB, null, CliExitCodes.UsageError);
        }
        try {
            var result = await ProjectComparer.DiffAsync(rootA, rootB, ctx.CreateScanProgress("diff", "differences"), null, ctx.Ct)
                .ConfigureAwait(false);
            return writer.Report(
                result,
                TextRenderers.RenderDiff(result, rootA, rootB),
                JsonContext.Default.ProjectDiffResult);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
