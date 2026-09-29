using UnityJanitor.Cli;
using UnityJanitor.Cli.Output;
using UnityJanitor.Core;
using UnityJanitor.Core.BuildScanning;
using UnityJanitor.Core.LibraryCleaning;
using UnityJanitor.Core.MetaScanning;
using Xunit;

namespace UnityJanitor.Tests;

/// <summary>
/// CLI 适配层单元测试：参数解析、输出契约（截断逃生门 / JSON 单文档 / --out 指针）、退出码语义。
/// 引擎本身各归其位，这里只测「包装」。
/// </summary>
public class CliUnitTests : IDisposable {
    readonly string _root;

    public CliUnitTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorCliTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    // ── ExtractLeadingGlobal：全局选项前置兼容 ──────────────────────

    [Fact]
    public void ExtractLeadingGlobal_JsonBeforeSubcommand_Extracted() {
        var (remaining, overrides) = CommandKit.ExtractLeadingGlobal(["--json", "guid", "C:\\proj"]);

        Assert.Equal(["guid", "C:\\proj"], remaining);
        Assert.True(overrides.Json);
        Assert.Null(overrides.OutFile);
        Assert.False(overrides.Progress);
    }

    [Fact]
    public void ExtractLeadingGlobal_OutEqualsForm_Consumed() {
        var (remaining, overrides) = CommandKit.ExtractLeadingGlobal(["--progress", "--out=C:\\r.json", "dup", "scan", "D:\\x"]);

        Assert.Equal(["dup", "scan", "D:\\x"], remaining);
        Assert.True(overrides.Progress);
        Assert.Equal("C:\\r.json", overrides.OutFile);
    }

    [Fact]
    public void ExtractLeadingGlobal_OutWithSeparateValue_Consumed() {
        var (remaining, overrides) = CommandKit.ExtractLeadingGlobal(["--out", "C:\\r.json", "guid", "D:\\p"]);

        Assert.Equal(["guid", "D:\\p"], remaining);
        Assert.Equal("C:\\r.json", overrides.OutFile);
    }

    [Fact]
    public void ExtractLeadingGlobal_AfterSubcommand_Untouched() {
        // 子命令之后的选项由子命令解析，前置提取只看第一个非选项 token 之前
        var (remaining, overrides) = CommandKit.ExtractLeadingGlobal(["guid", "D:\\p", "--json"]);

        Assert.Equal(["guid", "D:\\p", "--json"], remaining);
        Assert.False(overrides.Json);
    }

    [Fact]
    public void ExtractLeadingGlobal_UnknownRootOption_Preserved() {
        var (remaining, overrides) = CommandKit.ExtractLeadingGlobal(["--help"]);

        Assert.Equal(["--help"], remaining);
        Assert.False(overrides.Json);
    }

    // ── CliWriter：输出契约 ──────────────────────────────────────────

    static CliContext MakeContext(TextWriter @out, TextWriter err, bool json = false, string? outFile = null) =>
        new(@out, err, json, outFile, Progress: false, Ct: CancellationToken.None);

    [Fact]
    public void Writer_TextMode_TruncatesWithEscapeHatch() {
        var @out = new StringWriter();
        var report = new TextReport(
            ["header"],
            Enumerable.Range(1, TextReport.MaxItemLines + 10).Select(i => $"item {i}").ToList(),
            ["footer"]);
        var writer = new CliWriter(MakeContext(@out, new StringWriter()));

        int code = writer.Report(new JsonError("unused", null), report, JsonContext.Default.JsonError);

        Assert.Equal(CliExitCodes.Success, code);
        var lines = @out.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(1 + TextReport.MaxItemLines + 1 + 1, lines.Length); // header + 50 items + 逃生门 + footer
        Assert.Contains("more lines", lines[TextReport.MaxItemLines + 1]);
        Assert.Contains("--out FILE or --json", lines[TextReport.MaxItemLines + 1]);
    }

    [Fact]
    public void Writer_JsonMode_SingleDocumentOnStdout() {
        var @out = new StringWriter();
        var writer = new CliWriter(MakeContext(@out, new StringWriter(), json: true));

        writer.Report(new JsonError("boom", "fix it"), new TextReport([], [], []), JsonContext.Default.JsonError);

        Assert.Equal("""{"message":"boom","hint":"fix it"}""".Replace("\r", ""), @out.ToString().Trim());
    }

    [Fact]
    public void Writer_OutFile_WritesFullResultsAndPointer() {
        var outFilePath = Path.Combine(_root, "results.json");
        var @out = new StringWriter();
        var writer = new CliWriter(MakeContext(@out, new StringWriter(), outFile: outFilePath));
        var report = new TextReport(["h"], ["i1", "i2"], ["f"]);

        writer.Report(new JsonError("unused", null), report, JsonContext.Default.JsonError);

        Assert.Contains("Full results written to:", @out.ToString());
        Assert.Contains("i2", @out.ToString()); // 文本视图仍完整（未超上限）
        Assert.True(File.Exists(outFilePath));
    }

    [Fact]
    public void Writer_Fail_ErrorPrefixOnStderr_ExitCodePreserved() {
        var @out = new StringWriter();
        var err = new StringWriter();
        var writer = new CliWriter(MakeContext(@out, err));

        int code = writer.Fail("Directory not found: X.", "Check the path.", CliExitCodes.UsageError);

        Assert.Equal(CliExitCodes.UsageError, code);
        Assert.Empty(@out.ToString());
        Assert.StartsWith("Error: Directory not found: X. Check the path.", err.ToString());
    }

    [Fact]
    public void Writer_Fail_JsonMode_StillSingleDocumentOnStdout() {
        var @out = new StringWriter();
        var writer = new CliWriter(MakeContext(@out, new StringWriter(), json: true));

        writer.Fail("bad", null, CliExitCodes.UsageError);

        Assert.Contains("\"message\":\"bad\"", @out.ToString());
    }

    // ── 渲染器：下一跳与零结果 ───────────────────────────────────────

    [Fact]
    public void RenderBuildScan_EmbedsRemoveHint() {
        var build = new UnityBuildEntry(@"D:\B\MyGame", @"D:\B\MyGame\MyGame.exe", "MyGame", "2022.3.41f1", 10, DateTime.Now);
        var report = TextRenderers.RenderBuildScan([build], @"D:\B", 3);

        var hintLine = Assert.Single(report.Items, l => l.Contains("to remove"));
        Assert.Contains("rm -rf", hintLine);
        Assert.Contains(build.BuildPath, hintLine);
    }

    [Fact]
    public void RenderBuildScan_ZeroResults_ExitPathStillSaysZero() {
        var report = TextRenderers.RenderBuildScan([], @"D:\B", 3);

        Assert.Single(report.Header);
        Assert.Contains("No Unity builds found", report.Header[0]);
        Assert.Empty(report.Items);
    }

    [Fact]
    public void RenderLibCleanPreview_InstructsExecuteRerun() {
        var entry = new ProjectCleanEntry(
            @"D:\P", @"D:\P\Library", 100, [], 100, DateTime.Now);
        var report = TextRenderers.RenderLibCleanPreview([entry], recycleBin: false);

        Assert.Contains(report.Footer, f => f.Contains("--execute"));
        Assert.Contains(@"D:\P", report.Items.Single());
    }

    [Fact]
    public void RenderDupLinkPreview_MarksKeeperAndLinks() {
        var group = new UnityJanitor.Core.DuplicateLinking.DuplicateFileGroup(
            new string('A', 32), 10, [@"D:\a.txt", @"D:\b.txt", @"D:\c.txt"], 0);
        var result = new UnityJanitor.Core.DuplicateLinking.DuplicateScanResult([group], 3, 20, 0);
        var report = TextRenderers.RenderDupLinkPreview(result);

        Assert.Contains(report.Items, l => l.Contains("keep:") && l.Contains(@"D:\a.txt"));
        Assert.Equal(2, report.Items.Count(l => l.Contains("link:")));
    }

    [Fact]
    public void RenderFind_VcsSegment_NeverBlank() {
        var withVcs = new UnityJanitor.Core.ProjectDiscovery.DiscoveredProject(
            @"D:\P1", "2022.3.10f1", HasLibrary: true, HasSvn: true, HasGit: false, LibrarySizeBytes: null, AssetsLastWriteTime: DateTime.Now);
        var withoutVcs = new UnityJanitor.Core.ProjectDiscovery.DiscoveredProject(
            @"D:\P2", null, HasLibrary: false, HasSvn: false, HasGit: false, LibrarySizeBytes: null, AssetsLastWriteTime: DateTime.MinValue);

        var report = TextRenderers.RenderFind([withVcs, withoutVcs], [@"D:\"], 4);

        Assert.Contains("svn", report.Items.Single(l => l.Contains(@"D:\P1")));
        // 无版本控制必须显式写 No VCS，「没有」和「没显示」不可混淆
        Assert.Contains("No VCS", report.Items.Single(l => l.Contains(@"D:\P2")));
    }

    // ── 进度行渲染契约：阶段 + 分母/百分比 + 耗时 ────────────────────

    [Fact]
    public void ScanProgress_WithTotal_RendersFractionPercentElapsed() {
        var err = new StringWriter();
        var ctx = new CliContext(new StringWriter(), err, Json: false, OutFile: null, Progress: true, Ct: CancellationToken.None);

        ctx.CreateScanProgress("dup", "files hashed")!.Report(new ScanProgress("msg", 100, 400));

        var line = err.ToString().Trim();
        Assert.StartsWith("[dup] 100/400 files hashed (25%), ", line);
        Assert.EndsWith("elapsed", line);
    }

    [Fact]
    public void ScanProgress_WithoutTotal_RendersPlainCounter() {
        var err = new StringWriter();
        var ctx = new CliContext(new StringWriter(), err, Json: false, OutFile: null, Progress: true, Ct: CancellationToken.None);

        ctx.CreateScanProgress("find", "projects found")!.Report(new ScanProgress("msg", 12));

        Assert.Equal("[find] 12 projects found, 0s elapsed", err.ToString().Trim());
    }

    [Fact]
    public void DiffProgress_Comparing_RendersPhasePercentAndDifferences() {
        var err = new StringWriter();
        var ctx = new CliContext(new StringWriter(), err, Json: false, OutFile: null, Progress: true, Ct: CancellationToken.None);

        ctx.CreateDiffProgress()!.Report(new DiffProgress(DiffPhase.Comparing, 50, 200, 7));
        ctx.CreateDiffProgress()!.Report(new DiffProgress(DiffPhase.EnumeratingB, 9200, 0, 0));

        var lines = err.ToString().Trim().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("[diff] comparing 50/200 (25%), 7 differences, 0s elapsed", lines[0]);
        Assert.Equal("[diff] enumerating B: 9200 assets, 0s elapsed", lines[1]);
    }

    [Fact]
    public void RenderPatchPreview_MarksStatusesAndRemovedWarning() {
        var analysis = new UnityJanitor.Core.PatchPackaging.PatchAnalysis(
            @"D:\B\v1", @"D:\B\v2",
            [
                new UnityJanitor.Core.PatchPackaging.PatchFileEntry("new.bin", 10, UnityJanitor.Core.PatchPackaging.PatchFileStatus.Added),
                new UnityJanitor.Core.PatchPackaging.PatchFileEntry("mod.bin", 20, UnityJanitor.Core.PatchPackaging.PatchFileStatus.Changed),
            ],
            ["stale.bin"], NewFilesScanned: 9, IdenticalCount: 7);

        var report = TextRenderers.RenderPatchPreview(analysis);

        Assert.Contains(report.Items, l => l.StartsWith("[added]") && l.Contains("new.bin"));
        Assert.Contains(report.Items, l => l.StartsWith("[changed]") && l.Contains("mod.bin"));
        Assert.Contains(report.Items, l => l.StartsWith("[removed]") && l.Contains("stale.bin"));
        // 「仅旧目录有」是 zip 覆盖解压解决不了的残留，必须给警示行
        Assert.Contains(report.Footer, f => f.Contains("cannot delete"));
        Assert.Contains(report.Footer, f => f.Contains("--preview"));
    }

    [Fact]
    public void RenderPatchResult_ZeroDiff_SaysNoZip() {
        var result = new UnityJanitor.Core.PatchPackaging.PatchResult(
            @"D:\B\v1", @"D:\B\v2", ArchivePath: null, [], [], [],
            NewFilesScanned: 3, IdenticalCount: 3, PatchBytes: 0, ArchiveBytes: 0, Elapsed: TimeSpan.FromSeconds(1));

        var report = TextRenderers.RenderPatchResult(result);

        Assert.Single(report.Header);
        Assert.Contains("No differences", report.Header[0]);
        Assert.Contains("No zip written", report.Header[0]);
    }

    [Fact]
    public void RenderPatchResult_FailedRead_SaysDoNotShip() {
        var result = new UnityJanitor.Core.PatchPackaging.PatchResult(
            @"D:\B\v1", @"D:\B\v2", @"E:\p.zip",
            [new UnityJanitor.Core.PatchPackaging.PatchFileEntry("mod.bin", 20, UnityJanitor.Core.PatchPackaging.PatchFileStatus.Changed)],
            [], [new UnityJanitor.Core.PatchPackaging.PatchFailure("locked.bin", "locked")],
            NewFilesScanned: 3, IdenticalCount: 1, PatchBytes: 20, ArchiveBytes: 18, Elapsed: TimeSpan.FromSeconds(2));

        var report = TextRenderers.RenderPatchResult(result);

        Assert.Contains(report.Items, l => l.StartsWith("[FAIL]") && l.Contains("locked.bin"));
        Assert.Contains(report.Footer, f => f.Contains("NOT in the zip"));
    }

    [Fact]
    public void PatchProgress_Phases_RenderLabelsAndTotals() {
        var err = new StringWriter();
        var ctx = new CliContext(new StringWriter(), err, Json: false, OutFile: null, Progress: true, Ct: CancellationToken.None);

        ctx.CreatePatchProgress()!.Report(new UnityJanitor.Core.PatchPackaging.PatchProgress(
            UnityJanitor.Core.PatchPackaging.PatchPhase.Comparing, 50, 200, 7));
        ctx.CreatePatchProgress()!.Report(new UnityJanitor.Core.PatchPackaging.PatchProgress(
            UnityJanitor.Core.PatchPackaging.PatchPhase.EnumeratingNew, 120, 0, 0));
        ctx.CreatePatchProgress()!.Report(new UnityJanitor.Core.PatchPackaging.PatchProgress(
            UnityJanitor.Core.PatchPackaging.PatchPhase.Packing, 10, 40, 10, BytesDone: 1 << 20, BytesTotal: 4 << 20));

        var lines = err.ToString().Trim().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("[patch] comparing 50/200 (25%), 7 differences, 0s elapsed", lines[0]);
        Assert.Equal("[patch] enumerating new: 120 files, 0s elapsed", lines[1]);
        Assert.Equal("[patch] packing 10/40 files (1 MB/4 MB), 0s elapsed", lines[2]);
    }

    // ── 参数解析件 ───────────────────────────────────────────────────

    [Theory]
    [InlineData("temp,logs", true, true, false, false)]
    [InlineData("usersettings", false, false, false, true)]
    [InlineData("none", false, false, false, false)]
    [InlineData("obj", false, false, true, false)]
    public void TryParseInclude_Tokens(string text, bool temp, bool logs, bool obj, bool userSettings) {
        Assert.True(CommandKit.TryParseInclude(text, depth: 3, out var options, out var error));

        Assert.Null(error);
        Assert.Equal(temp, options.IncludeTemp);
        Assert.Equal(logs, options.IncludeLogs);
        Assert.Equal(obj, options.IncludeObj);
        Assert.Equal(userSettings, options.IncludeUserSettings);
    }

    [Fact]
    public void TryParseInclude_UnknownToken_FailsWithMessage() {
        Assert.False(CommandKit.TryParseInclude("temp,banana", depth: 0, out _, out var error));

        Assert.Contains("banana", error);
    }

    [Theory]
    [InlineData("1048576", 1048576)]
    [InlineData("1MB", 1 << 20)]
    [InlineData("2gb", 2L << 30)]
    [InlineData("512KB", 512 << 10)]
    [InlineData("0", 0)]
    public void TryParseSizeBytes_Units(string text, long expectedBytes) {
        Assert.True(CommandKit.TryParseSizeBytes(text, out var sizeBytes, out var error));

        Assert.Null(error);
        Assert.Equal(expectedBytes, sizeBytes);
    }

    [Fact]
    public void TryParseSizeBytes_BadUnit_Fails() {
        Assert.False(CommandKit.TryParseSizeBytes("1XB", out _, out var error));

        Assert.NotNull(error);
    }

    [Fact]
    public void CommonAncestor_SiblingProjects_Parent() {
        var ancestor = CommandKit.CommonAncestor([@"D:\Work\P1", @"D:\Work\P2"]);

        Assert.Equal(@"D:\Work", ancestor);
    }

    [Fact]
    public void CommonAncestor_DifferentDrives_Null() {
        Assert.Null(CommandKit.CommonAncestor([@"C:\P1", @"D:\P2"]));
    }

    [Fact]
    public void IsDriveRoot_DriveRoot_True() {
        Assert.True(CommandKit.IsDriveRoot(@"C:\"));
        Assert.False(CommandKit.IsDriveRoot(Path.Combine(_root, "sub")));
    }
}
