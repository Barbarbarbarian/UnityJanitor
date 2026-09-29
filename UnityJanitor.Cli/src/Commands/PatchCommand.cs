using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.PatchPackaging;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// patch：对两个目录打差分包——新目录里「新增 + 内容有变」的文件按原相对路径压成 zip，
/// 解压覆盖到旧目录即完成增量更新。只读源目录，非破坏，与 archive 同级不加 --execute 门。
/// 与 diff 的分工：diff 按 GUID 对比 Unity 工程资源；patch 按文件路径对比任意目录（典型是两个打包输出）。
/// </summary>
internal static class PatchCommand {
    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var oldArg = new Argument<string>("old") { Description = "Baseline folder (e.g. the previous build)" };
        var newArg = new Argument<string>("new") { Description = "Current folder (e.g. the new build); its added/changed files get packaged" };
        var outputOpt = new Option<string>("--output", "-o") {
            Description = "Output path: a .zip file (exact name, refuses to overwrite unless --overwrite) or a directory (auto timestamped name)",
        };
        var previewOpt = new Option<bool>("--preview") { Description = "Analyze and list the diff plan without writing a zip" };
        var overwriteOpt = new Option<bool>("--overwrite") { Description = "Replace the output zip if it exists (exact path mode only)" };
        var fastestOpt = new Option<bool>("--fastest") { Description = "Fastest compression (larger zips)" };
        var noSkipOpt = new Option<bool>("--no-skip-compressed") {
            Description = "Compress already-compressed formats (png/mp4/zip...) instead of storing them",
        };

        var cmd = new Command("patch", "Build an incremental diff zip (added/changed files) between two folders, e.g. two build outputs");
        cmd.Arguments.Add(oldArg);
        cmd.Arguments.Add(newArg);
        cmd.Options.Add(outputOpt);
        cmd.Options.Add(previewOpt);
        cmd.Options.Add(overwriteOpt);
        cmd.Options.Add(fastestOpt);
        cmd.Options.Add(noSkipOpt);
        var ports = CommandKit.AttachGlobal(cmd);
        cmd.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, ports, globalOverrides, linked.Token);
            return await RunAsync(
                    ctx,
                    pr.GetValue(oldArg)!,
                    pr.GetValue(newArg)!,
                    pr.GetValue(outputOpt),
                    pr.GetValue(previewOpt),
                    pr.GetValue(overwriteOpt),
                    pr.GetValue(fastestOpt),
                    !pr.GetValue(noSkipOpt))
                .ConfigureAwait(false);
        });
        return cmd;
    }

    internal static async Task<int> RunAsync(
        CliContext ctx,
        string oldPath,
        string newPath,
        string? outputPath,
        bool preview,
        bool overwrite,
        bool fastestCompression,
        bool skipCompressedAssets) {
        var writer = new CliWriter(ctx);
        if (!Directory.Exists(oldPath)) {
            return writer.Fail($"Directory not found: {oldPath}.", "Check the old path.", CliExitCodes.UsageError);
        }
        if (!Directory.Exists(newPath)) {
            return writer.Fail($"Directory not found: {newPath}.", "Check the new path.", CliExitCodes.UsageError);
        }

        string? outputZipPath = null;
        string? outputDirectory = null;
        if (preview) {
            // 预览不落盘，--output 与 --overwrite 均忽略
        } else if (string.IsNullOrWhiteSpace(outputPath)) {
            return writer.Fail("Missing --output.",
                "Pass --output <file.zip|directory>, or use --preview to analyze without writing.",
                CliExitCodes.UsageError);
        } else if (Path.GetExtension(outputPath).Equals(".zip", StringComparison.OrdinalIgnoreCase)) {
            if (File.Exists(outputPath) && !overwrite) {
                return writer.Fail($"Output zip already exists: {outputPath}.",
                    "Delete it, pick another name, or pass --overwrite.", CliExitCodes.UsageError);
            }
            outputZipPath = outputPath;
        } else {
            outputDirectory = outputPath;
        }
        var options = new PatchOptions {
            OutputZipPath = outputZipPath ?? "",
            OutputDirectory = outputDirectory ?? "",
            Overwrite = overwrite,
            FastestCompression = fastestCompression,
            SkipCompressedAssets = skipCompressedAssets,
        };

        try {
            if (preview) {
                var analysis = await PatchPacker.AnalyzeAsync(oldPath, newPath, ctx.CreatePatchProgress(), ctx.Ct)
                    .ConfigureAwait(false);
                return writer.Report(
                    new PatchReport(true, analysis, null),
                    TextRenderers.RenderPatchPreview(analysis),
                    JsonContext.Default.PatchReport);
            }
            var result = await PatchPacker.CreateAsync(oldPath, newPath, options, ctx.CreatePatchProgress(), ctx.Ct)
                .ConfigureAwait(false);
            // 读失败的文件不在包里，包是不完整的——部分失败必须让调用方看见
            return writer.Report(
                new PatchReport(false, null, result),
                TextRenderers.RenderPatchResult(result),
                JsonContext.Default.PatchReport,
                result.FailedFiles.Count > 0 ? CliExitCodes.PartialFailure : CliExitCodes.Success);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }
}
