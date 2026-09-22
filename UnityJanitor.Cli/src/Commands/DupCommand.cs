using System.CommandLine;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core.DuplicateLinking;

namespace UnityJanitor.Cli.Commands;

/// <summary>
/// dup scan / dup link。link 是有协议的变更（FileId 预检、.bak、失败还原、幂等可重跑），
/// 不放手给 shell 手搓；keeper 取组内字典序首路径（引擎已排序，确定性可复现）。
/// 整盘扫描必须带 --min-size：负担预检用精确建议拒绝，而不是让 agent 等一个哈希整盘的作业。
/// </summary>
internal static class DupCommand {
    // 与 HardLinker 的卷预检同一口径；CLI 侧先查是为了给出英文错误（引擎消息面向 GUI 中文用户）
    static readonly HashSet<string> LinkCapableFileSystems = new(StringComparer.OrdinalIgnoreCase) { "NTFS", "ReFS" };

    public static Command Create(CancellationTokenSource cancelSource, CommandKit.GlobalOverrides globalOverrides) {
        var dup = new Command("dup", "Duplicate files and NTFS hardlink conversion");

        // ── dup scan：只读 ──
        var scanRootArg = new Argument<string>("root") { Description = "Directory tree to scan for duplicate files" };
        var scanMinSizeOpt = CreateMinSizeOption();
        var scanExcludeOpt = CreateExcludeOption();
        var scan = new Command("scan", "Find duplicate files (size-then-hash two-phase, read-only)");
        scan.Arguments.Add(scanRootArg);
        scan.Options.Add(scanMinSizeOpt);
        scan.Options.Add(scanExcludeOpt);
        var scanPorts = CommandKit.AttachGlobal(scan);
        scan.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, scanPorts, globalOverrides, linked.Token);
            return await RunScanAsync(ctx, pr.GetValue(scanRootArg)!, pr.GetValue(scanMinSizeOpt)!, pr.GetValue(scanExcludeOpt))
                .ConfigureAwait(false);
        });

        // ── dup link：预览（默认）/ --execute ──
        var linkRootArg = new Argument<string>("root") { Description = "Directory tree to deduplicate" };
        var linkMinSizeOpt = CreateMinSizeOption();
        var linkExcludeOpt = CreateExcludeOption();
        var executeOpt = new Option<bool>("--execute") { Description = "Actually replace duplicates with hardlinks (without it: preview only)" };
        var link = new Command("link", "Replace duplicate files with hardlinks to the keeper (preview unless --execute)");
        link.Arguments.Add(linkRootArg);
        link.Options.Add(linkMinSizeOpt);
        link.Options.Add(linkExcludeOpt);
        link.Options.Add(executeOpt);
        var linkPorts = CommandKit.AttachGlobal(link);
        link.SetAction(async (pr, ct) => {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelSource.Token, ct);
            var ctx = CommandKit.MakeContext(pr, linkPorts, globalOverrides, linked.Token);
            return await RunLinkAsync(
                    ctx, pr.GetValue(linkRootArg)!, pr.GetValue(linkMinSizeOpt)!, pr.GetValue(linkExcludeOpt), pr.GetValue(executeOpt))
                .ConfigureAwait(false);
        });

        dup.Subcommands.Add(scan);
        dup.Subcommands.Add(link);
        return dup;
    }

    static Option<string> CreateMinSizeOption() => new("--min-size") {
        Description = "Skip files smaller than this, e.g. 1MB (plain bytes also accepted)",
    };

    static Option<string> CreateExcludeOption() => new("--exclude") {
        Description = "Extra directory names to exclude, comma-separated (defaults like .svn, Library always apply)",
    };

    internal static async Task<int> RunScanAsync(CliContext ctx, string rootPath, string? minSizeText, string? excludeText) {
        var writer = new CliWriter(ctx);
        if (!TryPrepare(ctx, rootPath, minSizeText, excludeText, writer, out var options)) {
            return CliExitCodes.UsageError;
        }
        try {
            var result = await DuplicateFileScanner.ScanAsync(rootPath, options, ctx.CreateScanProgress("dup", "files hashed"), null, ctx.Ct)
                .ConfigureAwait(false);
            return writer.Report(result, TextRenderers.RenderDupScan(result), JsonContext.Default.DuplicateScanResult);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }

    internal static async Task<int> RunLinkAsync(CliContext ctx, string rootPath, string? minSizeText, string? excludeText, bool execute) {
        var writer = new CliWriter(ctx);
        if (!TryPrepare(ctx, rootPath, minSizeText, excludeText, writer, out var options)) {
            return CliExitCodes.UsageError;
        }
        try {
            var result = await DuplicateFileScanner.ScanAsync(rootPath, options, ctx.CreateScanProgress("dup", "files hashed"), null, ctx.Ct)
                .ConfigureAwait(false);

            if (!execute) {
                return writer.Report(
                    new DupLinkReport(result, Results: null),
                    TextRenderers.RenderDupLinkPreview(result),
                    JsonContext.Default.DupLinkReport);
            }

            // 卷能力预检：FAT/exFAT 等整批拒绝，免得逐文件失败一轮
            foreach (var volumeRoot in result.Groups.SelectMany(g => g.Paths).Select(Path.GetPathRoot).Distinct()) {
                var drive = new DriveInfo(volumeRoot!);
                if (!drive.IsReady || !LinkCapableFileSystems.Contains(drive.DriveFormat)) {
                    return writer.Fail(
                        $"Volume {volumeRoot} is {drive.DriveFormat}; hardlinks require NTFS or ReFS.",
                        "Restrict the root to an NTFS/ReFS location.",
                        CliExitCodes.RuntimeError);
                }
            }

            var linkResults = await HardLinker.LinkAsync(result.Groups, ctx.CreateDeleteProgress("link"), ctx.Ct).ConfigureAwait(false);
            long freedBytes = linkResults.Sum(r => r.FreedBytes);
            int exitCode = linkResults.Any(r => !r.Success) ? CliExitCodes.PartialFailure : CliExitCodes.Success;
            return writer.Report(
                new DupLinkReport(result, linkResults),
                TextRenderers.RenderDupLinkResults(linkResults, freedBytes),
                JsonContext.Default.DupLinkReport,
                exitCode);
        }
        catch (OperationCanceledException) {
            return writer.Fail("Cancelled by user.", null, CliExitCodes.RuntimeError);
        }
    }

    /// <summary>共用前置：目录存在、--min-size 可解析、整盘负担预检、排除清单合并。</summary>
    static bool TryPrepare(CliContext ctx, string rootPath, string? minSizeText, string? excludeText, CliWriter writer, out DuplicateScanOptions options) {
        options = new DuplicateScanOptions();
        if (!Directory.Exists(rootPath)) {
            writer.Fail($"Directory not found: {rootPath}.", "Check the path.", CliExitCodes.UsageError);
            return false;
        }
        long minSizeBytes = 0;
        if (!string.IsNullOrEmpty(minSizeText)) {
            if (!CommandKit.TryParseSizeBytes(minSizeText, out minSizeBytes, out var sizeError)) {
                writer.Fail(sizeError!, null, CliExitCodes.UsageError);
                return false;
            }
        }
        // 负担预检：整盘哈希是小时级作业且产出常以万计，无过滤时拒绝并给出可用的下一跳
        if (minSizeBytes <= 0 && CommandKit.IsDriveRoot(rootPath)) {
            writer.Fail(
                $"Refusing to hash an entire drive ({rootPath}) without a size filter.",
                "Add --min-size 1MB (or larger), or point at a narrower directory.",
                CliExitCodes.UsageError);
            return false;
        }
        var excludedDirectories = DuplicateScanOptions.DefaultExcludedDirectories
            .Concat(CommandKit.ParseNameList(excludeText))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        options = new DuplicateScanOptions { ExcludedDirectories = excludedDirectories, MinSizeBytes = minSizeBytes };
        return true;
    }
}
