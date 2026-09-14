using System.Collections.Concurrent;
using UnityJanitor.Core.MetaScanning;
using Xunit;

namespace UnityJanitor.Tests;

public class GuidDuplicateScannerTests : IDisposable {
    readonly string _root;

    public GuidDuplicateScannerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorGuidTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(Path.Combine(_root, "Assets"));
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    static void CreateAsset(string projectRoot, string relativePath, string guid, string? content = "x", bool isFolder = false) {
        var assetPath = Path.Combine(projectRoot, relativePath);
        var dir = Path.GetDirectoryName(assetPath)!;
        Directory.CreateDirectory(dir);
        if (isFolder) {
            Directory.CreateDirectory(assetPath);
        } else if (content != null) {
            // content 参数为 null 表示只留 meta 不建资源文件（模拟对应文件缺失）
            File.WriteAllText(assetPath, content);
        }
        var meta = isFolder
            ? $"fileFormatVersion: 2\nfolderAsset: yes\nguid: {guid}\n"
            : $"fileFormatVersion: 2\nguid: {guid}\n";
        File.WriteAllText(assetPath + ".meta", meta);
    }

    [Fact]
    public async Task Scan_IdenticalContent_Detected() {
        CreateAsset(_root, "Assets/a.cs", "00000000000000000000000000000001", "same");
        CreateAsset(_root, "Assets/sub/b.cs", "00000000000000000000000000000001", "same");

        var groups = await GuidDuplicateScanner.ScanAsync(_root);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateGuidStatus.Identical, group.Status);
        Assert.Equal(2, group.Assets.Count);
        Assert.All(group.Assets, a => Assert.True(a.Exists));
    }

    [Fact]
    public async Task Scan_DifferentContent_Detected() {
        CreateAsset(_root, "Assets/a.png", "00000000000000000000000000000002", "AAA");
        CreateAsset(_root, "Assets/b.png", "00000000000000000000000000000002", "BBB");

        var groups = await GuidDuplicateScanner.ScanAsync(_root);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateGuidStatus.Different, group.Status);
        Assert.NotNull(group.Assets[0].ContentHash);
        Assert.NotEqual(group.Assets[0].ContentHash, group.Assets[1].ContentHash);
    }

    [Fact]
    public async Task Scan_MissingAssetFile_Detected() {
        CreateAsset(_root, "Assets/a.mat", "00000000000000000000000000000003", "x");
        CreateAsset(_root, "Assets/b.mat", "00000000000000000000000000000003", content: null);

        var groups = await GuidDuplicateScanner.ScanAsync(_root);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateGuidStatus.MissingFile, group.Status);
        Assert.Contains(group.Assets, a => !a.Exists);
    }

    [Fact]
    public async Task Scan_DuplicateFolders_Detected() {
        CreateAsset(_root, "Assets/DirOne", "00000000000000000000000000000004", isFolder: true);
        CreateAsset(_root, "Assets/DirTwo", "00000000000000000000000000000004", isFolder: true);

        var groups = await GuidDuplicateScanner.ScanAsync(_root);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateGuidStatus.Folder, group.Status);
        Assert.All(group.Assets, a => Assert.True(a.IsFolder));
    }

    [Fact]
    public async Task Scan_UniqueGuids_Excluded() {
        CreateAsset(_root, "Assets/only.cs", "00000000000000000000000000000005", "x");
        var groups = await GuidDuplicateScanner.ScanAsync(_root);
        Assert.Empty(groups);
    }

    [Fact]
    public async Task Scan_InvalidOrMissingGuid_SkippedSafely() {
        // 非法 GUID 与无 GUID 的 meta 都不应抛异常，也不应产生结果
        File.WriteAllText(Path.Combine(_root, "Assets", "bad.cs"), "x");
        File.WriteAllText(Path.Combine(_root, "Assets", "bad.cs.meta"),
            "fileFormatVersion: 2\nguid: not-a-valid-guid!!\n");
        File.WriteAllText(Path.Combine(_root, "Assets", "noguid.cs"), "x");
        File.WriteAllText(Path.Combine(_root, "Assets", "noguid.cs.meta"),
            "fileFormatVersion: 2\nMonoImporter:\n");

        CreateAsset(_root, "Assets/good1.cs", "00000000000000000000000000000006", "x");
        CreateAsset(_root, "Assets/good2.cs", "00000000000000000000000000000006", "x");

        var groups = await GuidDuplicateScanner.ScanAsync(_root);
        Assert.Single(groups);
    }

    [Fact]
    public async Task Scan_PackagesFolder_Included() {
        Directory.CreateDirectory(Path.Combine(_root, "Packages"));
        CreateAsset(_root, "Packages/pkg/Embed/a.cs", "00000000000000000000000000000007", "same");
        CreateAsset(_root, "Assets/b.cs", "00000000000000000000000000000007", "same");

        var groups = await GuidDuplicateScanner.ScanAsync(_root);

        var group = Assert.Single(groups);
        Assert.Equal(2, group.Assets.Count);
    }

    [Fact]
    public async Task Scan_ProjectWithoutAssets_Throws() {
        var empty = Path.Combine(_root, "NotUnity");
        Directory.CreateDirectory(empty);
        await Assert.ThrowsAsync<ArgumentException>(
            () => GuidDuplicateScanner.ScanAsync(empty));
    }

    private class ConcurrentGroupCollector : IProgress<DuplicateGuidGroup> {
        public ConcurrentQueue<DuplicateGuidGroup> Items { get; } = new();
        public void Report(DuplicateGuidGroup value) => Items.Enqueue(value);
    }

    [Fact]
    public async Task Scan_ReportsGroupsIncrementally() {
        // 每组分类完成即上报，上报数量与最终结果一致
        CreateAsset(_root, "Assets/a1.cs", "00000000000000000000000000000001", "same");
        CreateAsset(_root, "Assets/a2.cs", "00000000000000000000000000000001", "same");
        CreateAsset(_root, "Assets/b1.cs", "00000000000000000000000000000002", "v1");
        CreateAsset(_root, "Assets/b2.cs", "00000000000000000000000000000002", "v2");

        var collector = new ConcurrentGroupCollector();
        var groups = await GuidDuplicateScanner.ScanAsync(_root, null, collector);

        Assert.Equal(2, groups.Count);
        Assert.Equal(2, collector.Items.Count);
        var reportedGuids = collector.Items.Select(g => g.Guid).ToHashSet();
        Assert.Equal(groups.Select(g => g.Guid).ToHashSet(), reportedGuids);
    }

    [Fact]
    public async Task Scan_ThreeMembers_ReportsUpdatedGroupPerArrival() {
        // 3 个同 GUID 资源：第 2 个成员到来上报一次（2 项），第 3 个到来整组更新再上报（3 项）
        CreateAsset(_root, "Assets/m1.cs", "00000000000000000000000000000003", "same");
        CreateAsset(_root, "Assets/m2.cs", "00000000000000000000000000000003", "same");
        CreateAsset(_root, "Assets/m3.cs", "00000000000000000000000000000003", "same");

        var collector = new ConcurrentGroupCollector();
        var groups = await GuidDuplicateScanner.ScanAsync(_root, null, collector);

        var group = Assert.Single(groups);
        Assert.Equal(3, group.Assets.Count);
        Assert.Equal(DuplicateGuidStatus.Identical, group.Status);
        Assert.Equal(2, collector.Items.Count);
        Assert.Equal(2, collector.Items.First().Assets.Count);
        Assert.Equal(3, collector.Items.Last().Assets.Count);
    }
}
