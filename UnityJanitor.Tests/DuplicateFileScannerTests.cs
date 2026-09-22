using System.Collections.Concurrent;
using UnityJanitor.Core.DuplicateLinking;
using Xunit;

namespace UnityJanitor.Tests;

public class DuplicateFileScannerTests : IDisposable {
    readonly string _root;

    public DuplicateFileScannerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorDupTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    static void WriteFile(string root, string relativePath, string content) {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public async Task Scan_FindsDuplicateFilesByContent() {
        WriteFile(_root, "a.txt", "same content");
        WriteFile(_root, "sub/b.txt", "same content");
        WriteFile(_root, "c.txt", "unique");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        var group = Assert.Single(result.Groups);
        Assert.Equal(2, group.Paths.Count);
        Assert.All(group.Paths, p => Assert.True(File.Exists(p)));
        Assert.Equal(3, result.FilesScanned); // 阶段一会枚举全部文件（含内容唯一的），去重在分组时发生
        Assert.Equal("same content".Length, result.SavableBytes);
    }

    [Fact]
    public async Task Scan_SameSizeDifferentContent_NotGrouped() {
        // 大小→哈希两阶段的关键场景：大小相同但内容不同，绝不能误判为重复
        WriteFile(_root, "x.bin", "AAAA");
        WriteFile(_root, "y.bin", "BBBB");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        Assert.Empty(result.Groups);
        Assert.Equal(0, result.SavableBytes);
    }

    [Fact]
    public async Task Scan_ExcludedDirectories_Pruned() {
        WriteFile(_root, "keep/a.dat", "dup-data");
        WriteFile(_root, "keep/a copy.dat", "dup-data");
        WriteFile(_root, "bin/b.dat", "dup-data");
        WriteFile(_root, "bin/b copy.dat", "dup-data");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        var group = Assert.Single(result.Groups);
        Assert.All(group.Paths, p => Assert.StartsWith(Path.Combine(_root, "keep"), p));
        Assert.DoesNotContain(group.Paths, p => p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
    }

    [Fact]
    public async Task Scan_ZeroByteFiles_NotGrouped() {
        // 0 字节文件无空间可省且链接无意义，不参与分组
        WriteFile(_root, "e1.dat", "");
        WriteFile(_root, "e2.dat", "");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        Assert.Empty(result.Groups);
    }

    [Fact]
    public async Task Scan_GroupsSortedBySavableBytesDescending() {
        var big = new string('B', 3000);
        WriteFile(_root, "big1.dat", big);
        WriteFile(_root, "big2.dat", big);
        WriteFile(_root, "small1.dat", "s");
        WriteFile(_root, "small2.dat", "s");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        Assert.Equal(2, result.Groups.Count);
        Assert.True(result.Groups[0].FileSize > result.Groups[1].FileSize);
        Assert.Equal(3000 + 1, result.SavableBytes);
    }

    [Fact]
    public async Task Scan_MissingRoot_Throws() {
        var missing = Path.Combine(_root, "Nope");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => DuplicateFileScanner.ScanAsync(missing));
    }

    private class ConcurrentGroupCollector : IProgress<DuplicateFileGroup> {
        public ConcurrentQueue<DuplicateFileGroup> Items { get; } = new();
        public void Report(DuplicateFileGroup value) => Items.Enqueue(value);
    }

    [Fact]
    public async Task Scan_ReportsGroupsIncrementally_BySizeDescending() {
        // 桶按大小降序处理：大文件的组先上报；2 成员组各上报一次
        var big = new string('B', 3000);
        WriteFile(_root, "big1.dat", big);
        WriteFile(_root, "big2.dat", big);
        WriteFile(_root, "small1.dat", "s");
        WriteFile(_root, "small2.dat", "s");

        var collector = new ConcurrentGroupCollector();
        var result = await DuplicateFileScanner.ScanAsync(_root, null, null, collector);

        Assert.Equal(2, result.Groups.Count);
        Assert.Equal(2, collector.Items.Count);
        Assert.Equal(3000, collector.Items.First().FileSize); // 大桶先处理，先上报
        var reportedHashes = collector.Items.Select(g => g.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(result.Groups.Select(g => g.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase), reportedHashes);
    }

    [Fact]
    public async Task Scan_AlreadyLinkedDuplicates_AccountedSeparately() {
        // 先建一次链接使 a、b、c 互为硬链接，再扫描：组仍列出但可节省为 0，已链接成员单独计数
        WriteFile(_root, "a.txt", "shared");
        WriteFile(_root, "b.txt", "shared");
        WriteFile(_root, "c.txt", "shared");
        var first = await DuplicateFileScanner.ScanAsync(_root);
        await HardLinker.LinkAsync(first.Groups);

        var result = await DuplicateFileScanner.ScanAsync(_root);

        var group = Assert.Single(result.Groups);
        Assert.Equal(3, group.Paths.Count);
        Assert.Equal(2, group.AlreadyLinkedCount);
        Assert.Equal(0, group.SavableBytes);
        Assert.Equal(0, result.SavableBytes);
        Assert.Equal(2, result.AlreadyLinkedFiles);
    }

    [Fact]
    public async Task Scan_PartiallyLinkedGroup_SavesOnlyDistinctCopies() {
        // a、b 互为硬链接，c 是独立副本：3 路径中只有 c 的份额可省
        WriteFile(_root, "a.txt", "shared");
        WriteFile(_root, "b.txt", "shared");
        var first = await DuplicateFileScanner.ScanAsync(_root);
        await HardLinker.LinkAsync(first.Groups);
        WriteFile(_root, "c.txt", "shared");

        var result = await DuplicateFileScanner.ScanAsync(_root);

        var group = Assert.Single(result.Groups);
        Assert.Equal(3, group.Paths.Count);
        Assert.Equal(1, group.AlreadyLinkedCount);
        Assert.Equal("shared".Length, result.SavableBytes);
    }

    [Fact]
    public async Task Scan_MinSizeBytes_FiltersSmallFiles() {
        WriteFile(_root, "big1.bin", new string('A', 100));
        WriteFile(_root, "big2.bin", new string('A', 100));
        WriteFile(_root, "small1.txt", "tiny");
        WriteFile(_root, "small2.txt", "tiny");

        var result = await DuplicateFileScanner.ScanAsync(_root, new DuplicateScanOptions { MinSizeBytes = 50 });

        var group = Assert.Single(result.Groups);
        Assert.Equal(2, group.Paths.Count);
        Assert.All(group.Paths, p => Assert.EndsWith(".bin", p));
    }

    [Fact]
    public async Task Scan_MinSizeBytes_Zero_KeepsEverything() {
        WriteFile(_root, "s1.txt", "tiny");
        WriteFile(_root, "s2.txt", "tiny");

        var result = await DuplicateFileScanner.ScanAsync(_root, new DuplicateScanOptions { MinSizeBytes = 0 });

        Assert.Single(result.Groups);
    }
}
