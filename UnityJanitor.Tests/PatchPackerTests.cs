using System.IO.Compression;
using System.Text;
using UnityJanitor.Core.PatchPackaging;
using Xunit;

namespace UnityJanitor.Tests;

public class PatchPackerTests : IDisposable {
    readonly string _root;
    readonly string _old;
    readonly string _new;
    readonly string _output;

    public PatchPackerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorPatchTests_" + Guid.NewGuid().ToString("N"));
        _old = Path.Combine(_root, "v1");
        _new = Path.Combine(_root, "v2");
        _output = Path.Combine(_root, "out");
        Directory.CreateDirectory(_old);
        Directory.CreateDirectory(_new);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    /// <summary>
    /// v1/v2 目录对：相同×1、同大小不同内容×1（大小捷径必须放行到内容比对）、
    /// 大小不同×1（不读盘即判变）、新增×1、仅旧有×1、子目录新增×1。
    /// </summary>
    void CreateDiffFixture() {
        File.WriteAllText(Path.Combine(_old, "same.txt"), "same");
        File.WriteAllText(Path.Combine(_new, "same.txt"), "same");
        File.WriteAllText(Path.Combine(_old, "same-size.txt"), "AAAA");
        File.WriteAllText(Path.Combine(_new, "same-size.txt"), "AAAB");
        File.WriteAllText(Path.Combine(_old, "grown.txt"), "short");
        File.WriteAllText(Path.Combine(_new, "grown.txt"), "much longer now");
        File.WriteAllText(Path.Combine(_new, "brand-new.txt"), "new");
        File.WriteAllText(Path.Combine(_old, "obsolete.txt"), "old only");
        Directory.CreateDirectory(Path.Combine(_new, "Data"));
        File.WriteAllText(Path.Combine(_new, "Data", "extra.bin"), "nested");
    }

    [Fact]
    public async Task Analyze_ClassifiesSizesContentAndRemoval() {
        CreateDiffFixture();

        var analysis = await PatchPacker.AnalyzeAsync(_old, _new);

        Assert.Equal(5, analysis.NewFilesScanned);
        Assert.Equal(1, analysis.IdenticalCount);
        Assert.Single(analysis.RemovedFiles, "obsolete.txt");
        var byRel = analysis.Changed.ToDictionary(c => c.RelativePath);
        Assert.Equal(PatchFileStatus.Changed, byRel["same-size.txt"].Status);
        Assert.Equal(PatchFileStatus.Changed, byRel["grown.txt"].Status);
        Assert.Equal(PatchFileStatus.Added, byRel["brand-new.txt"].Status);
        Assert.Equal(PatchFileStatus.Added, byRel["Data/extra.bin"].Status);
    }

    [Fact]
    public async Task Create_PackagesOnlyDiffs_WithNewContent() {
        CreateDiffFixture();
        var zipPath = Path.Combine(_output, "patch.zip");

        var result = await PatchPacker.CreateAsync(_old, _new, new PatchOptions { OutputZipPath = zipPath });

        Assert.Equal(zipPath, result.ArchivePath);
        Assert.Equal(4, result.Packaged.Count);
        using var zip = ZipFile.OpenRead(zipPath);
        var names = zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "Data/extra.bin", "brand-new.txt", "grown.txt", "same-size.txt" }, names);
        // 进包的必须是新版本内容
        var entry = zip.GetEntry("same-size.txt")!;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        Assert.Equal("AAAB", reader.ReadToEnd());
    }

    [Fact]
    public async Task Create_NoDifferences_WritesNoZip() {
        File.WriteAllText(Path.Combine(_old, "x.txt"), "x");
        File.WriteAllText(Path.Combine(_new, "x.txt"), "x");

        var result = await PatchPacker.CreateAsync(_old, _new, new PatchOptions { OutputDirectory = _output });

        Assert.Null(result.ArchivePath);
        Assert.Empty(result.Packaged);
        Assert.False(Directory.Exists(_output)); // 无差异不动输出目录
    }

    [Fact]
    public async Task Pack_ExactPathExistsWithoutOverwrite_ThrowsAndKeepsOldFile() {
        CreateDiffFixture();
        Directory.CreateDirectory(_output);
        var zipPath = Path.Combine(_output, "patch.zip");
        File.WriteAllText(zipPath, "旧包内容");
        var analysis = await PatchPacker.AnalyzeAsync(_old, _new);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => PatchPacker.PackAsync(analysis, new PatchOptions { OutputZipPath = zipPath }));
        Assert.Equal("旧包内容", File.ReadAllText(zipPath)); // 拒绝时不动既有文件

        var overwritten = await PatchPacker.PackAsync(
            analysis, new PatchOptions { OutputZipPath = zipPath, Overwrite = true });
        Assert.Equal(zipPath, overwritten.ArchivePath);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Equal(4, zip.Entries.Count);
    }

    [Fact]
    public async Task Pack_AutoName_TimestampedNeverOverwrites() {
        CreateDiffFixture();

        var first = await PatchPacker.CreateAsync(_old, _new, new PatchOptions { OutputDirectory = _output });
        var second = await PatchPacker.CreateAsync(_old, _new, new PatchOptions { OutputDirectory = _output });

        Assert.StartsWith("v2_patch_", Path.GetFileName(first.ArchivePath!));
        Assert.NotEqual(first.ArchivePath, second.ArchivePath); // 同分钟重跑换名不覆盖
    }

    [Fact]
    public async Task Analyze_ReportsPhasedProgressWithRealDenominator() {
        CreateDiffFixture();
        var sink = new List<PatchProgress>();
        var progress = new SyncProgress(sink);

        await PatchPacker.AnalyzeAsync(_old, _new, progress, CancellationToken.None);

        Assert.Contains(sink, p => p.Phase == PatchPhase.EnumeratingNew);
        Assert.Contains(sink, p => p.Phase == PatchPhase.EnumeratingOld);
        // 比对期分母 = 新文件总数（identical 也算处理过），差异数单独给：踩坑 17 的回归闸
        var last = sink.Last(p => p.Phase == PatchPhase.Comparing);
        Assert.Equal(5, last.Done);
        Assert.Equal(5, last.Total);
        Assert.Equal(4, last.Differences);
    }

    sealed class SyncProgress(List<PatchProgress> sink) : IProgress<PatchProgress> {
        public void Report(PatchProgress value) => sink.Add(value);
    }
}
