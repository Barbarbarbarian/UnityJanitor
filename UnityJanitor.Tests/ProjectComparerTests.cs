using System.Collections.Concurrent;
using UnityJanitor.Core.MetaScanning;
using Xunit;

namespace UnityJanitor.Tests;

public class ProjectComparerTests : IDisposable {
    readonly string _root;
    readonly string _projectA;
    readonly string _projectB;

    public ProjectComparerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorDiffTests_" + Guid.NewGuid().ToString("N"));
        _projectA = Path.Combine(_root, "A");
        _projectB = Path.Combine(_root, "B");
        foreach (var dir in new[] { _projectA, _projectB })
            Directory.CreateDirectory(Path.Combine(dir, "Assets"));
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    static void CreateAsset(string projectRoot, string relativePath, string guid, string content = "x") {
        var assetPath = Path.Combine(projectRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(assetPath)!);
        File.WriteAllText(assetPath, content);
        File.WriteAllText(assetPath + ".meta", $"fileFormatVersion: 2\nguid: {guid}\n");
    }

    [Fact]
    public async Task Diff_OnlyInOneProject_Detected() {
        CreateAsset(_projectA, "Assets/onlyA.cs", "00000000000000000000000000000001");
        CreateAsset(_projectB, "Assets/onlyB.cs", "00000000000000000000000000000002");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        Assert.Equal(2, result.Entries.Count);
        Assert.All(result.Entries, e => Assert.Null(e.ContentEqual));
        Assert.Contains(result.Entries, e => e.Status == ProjectDiffStatus.OnlyInA && e.SizeA > 0);
        Assert.Contains(result.Entries, e => e.Status == ProjectDiffStatus.OnlyInB && e.SizeB > 0);
    }

    [Fact]
    public async Task Diff_MovedGuid_WithEqualContent() {
        CreateAsset(_projectA, "Assets/old/thing.png", "00000000000000000000000000000003", "same-bytes");
        CreateAsset(_projectB, "Assets/new/thing.png", "00000000000000000000000000000003", "same-bytes");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        var entry = Assert.Single(result.Entries);
        Assert.Equal(ProjectDiffStatus.Moved, entry.Status);
        Assert.True(entry.ContentEqual);
    }

    [Fact]
    public async Task Diff_ChangedGuid_SamePathDifferentContent() {
        CreateAsset(_projectA, "Assets/script.cs", "00000000000000000000000000000004", "version 1");
        CreateAsset(_projectB, "Assets/script.cs", "00000000000000000000000000000004", "version 2");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        var entry = Assert.Single(result.Entries);
        Assert.Equal(ProjectDiffStatus.Changed, entry.Status);
        Assert.False(entry.ContentEqual);
    }

    [Fact]
    public async Task Diff_IdenticalGuid_Excluded() {
        CreateAsset(_projectA, "Assets/same.cs", "00000000000000000000000000000005", "same");
        CreateAsset(_projectB, "Assets/same.cs", "00000000000000000000000000000005", "same");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        Assert.Empty(result.Entries);
        Assert.Equal(1, result.IdenticalCount);
    }

    [Fact]
    public async Task Diff_DuplicateGuidInProject_SafeAndReported() {
        // 旧工具 Dictionary.Add 遇同工程 GUID 重复直接抛异常；重写版必须安全处理
        CreateAsset(_projectA, "Assets/copy1.cs", "00000000000000000000000000000006", "a");
        CreateAsset(_projectA, "Assets/copy2.cs", "00000000000000000000000000000006", "b");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        var entry = Assert.Single(result.Entries);
        Assert.Equal(ProjectDiffStatus.OnlyInA, entry.Status);
        Assert.Equal(2, entry.RelativePathsA.Count);
    }

    [Fact]
    public async Task Diff_FolderAsset_SkipsContentCompare() {
        // 两边同路径的文件夹：内容比对跳过，视为相同
        var dirA = Path.Combine(_projectA, "Assets", "Folder");
        var dirB = Path.Combine(_projectB, "Assets", "Folder");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        File.WriteAllText(Path.Combine(_projectA, "Assets", "Folder.meta"),
            "fileFormatVersion: 2\nfolderAsset: yes\nguid: 00000000000000000000000000000007\n");
        File.WriteAllText(Path.Combine(_projectB, "Assets", "Folder.meta"),
            "fileFormatVersion: 2\nfolderAsset: yes\nguid: 00000000000000000000000000000007\n");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        Assert.Empty(result.Entries);
        Assert.Equal(1, result.IdenticalCount);
    }

    [Fact]
    public async Task Diff_ProjectMissingAssets_Throws() {
        var notUnity = Path.Combine(_root, "NotUnity");
        Directory.CreateDirectory(notUnity);
        await Assert.ThrowsAsync<ArgumentException>(
            () => ProjectComparer.DiffAsync(notUnity, _projectA));
    }

    private class ConcurrentEntryCollector : IProgress<ProjectDiffEntry> {
        public ConcurrentQueue<ProjectDiffEntry> Items { get; } = new();
        public void Report(ProjectDiffEntry value) => Items.Enqueue(value);
    }

    [Fact]
    public async Task Diff_ReportsEntriesIncrementally() {
        // B 扫描过程中逐条上报确认的差异；"仅 A 有"要等 B 扫完才能判定，只出现在最终结果里
        CreateAsset(_projectA, "Assets/shared.cs", "00000000000000000000000000000001", "v1");
        CreateAsset(_projectA, "Assets/onlyA.cs", "00000000000000000000000000000002", "x");
        CreateAsset(_projectB, "Assets/shared.cs", "00000000000000000000000000000001", "v2");
        CreateAsset(_projectB, "Assets/onlyB.cs", "00000000000000000000000000000003", "y");

        var collector = new ConcurrentEntryCollector();
        var result = await ProjectComparer.DiffAsync(_projectA, _projectB, null, collector);

        Assert.Equal(3, result.Entries.Count);
        var reportedGuids = collector.Items.Select(e => e.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Changed（B 扫到 shared.cs 时）与 OnlyInB（B 扫到 onlyB.cs 时）会上报；OnlyInA 不会
        Assert.Contains("00000000000000000000000000000001", reportedGuids);
        Assert.Contains("00000000000000000000000000000003", reportedGuids);
        Assert.DoesNotContain("00000000000000000000000000000002", reportedGuids);
        // 最终结果包含全部三类
        Assert.Equal(result.Entries.Select(e => e.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase), reportedGuids.Append("00000000000000000000000000000002").ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Diff_DuplicateGuidIdenticalInBoth_StaleStreamEntryRetracted() {
        // 回归：同 GUID 多资源两边完全一致时，流式比对早先基于不完整成员集上报的
        // 临时 Moved/Changed 必须在后续成员到来后撤回，不得留进最终结果
        const string guid = "00000000000000000000000000000009";
        CreateAsset(_projectA, "Assets/a.png", guid, "same");
        CreateAsset(_projectA, "Assets/d.png", guid, "same");
        CreateAsset(_projectB, "Assets/a.png", guid, "same");
        CreateAsset(_projectB, "Assets/d.png", guid, "same");

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB);

        Assert.Empty(result.Entries);
        Assert.Equal(1, result.GuidsCompared);
        Assert.Equal(1, result.IdenticalCount);
    }

    [Fact]
    public async Task Diff_ReportsPhasedProgress_WithCompareDenominator() {
        // 进度契约：阶段单调推进（枚举 A → 枚举 B → 比对 → 收尾），
        // 比对期 Total = B 侧 meta 总数（分母已知），结束时 Done == Total
        CreateAsset(_projectA, "Assets/a.cs", "00000000000000000000000000000011", "v1");
        CreateAsset(_projectA, "Assets/b.cs", "00000000000000000000000000000012", "x");
        CreateAsset(_projectB, "Assets/a.cs", "00000000000000000000000000000011", "v2");
        CreateAsset(_projectB, "Assets/b.cs", "00000000000000000000000000000012", "x");
        CreateAsset(_projectB, "Assets/onlyB.cs", "00000000000000000000000000000013", "y");
        var reports = new List<DiffProgress>();
        var progress = new CollectProgress(reports);

        var result = await ProjectComparer.DiffAsync(_projectA, _projectB, progress);

        Assert.NotEmpty(reports);
        Assert.Equal(DiffPhase.EnumeratingA, reports[0].Phase);
        Assert.Equal(DiffPhase.Finalizing, reports[^1].Phase);
        // 阶段不回退：按枚举序应为递增序列
        Assert.Equal(reports.Select(r => (int)r.Phase).OrderBy(v => v).ToList(),
            reports.Select(r => (int)r.Phase).ToList());

        var comparing = reports.Where(r => r.Phase == DiffPhase.Comparing).ToList();
        Assert.NotEmpty(comparing);
        Assert.All(comparing, r => Assert.Equal(3, r.Total)); // B 侧 3 个 meta
        Assert.Equal(3, comparing[^1].Done);                   // 结束时 Done == Total
        Assert.Equal(result.Entries.Count, comparing[^1].Differences);
    }

    sealed class CollectProgress(List<DiffProgress> sink) : IProgress<DiffProgress> {
        public void Report(DiffProgress value) => sink.Add(value);
    }
}
