using UnityJanitor.Core.DuplicateLinking;
using Xunit;

namespace UnityJanitor.Tests;

public class HardLinkerTests : IDisposable {
    readonly string _root;

    public HardLinkerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorLinkTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    [Fact]
    public async Task Link_ReplacesDuplicatesWithHardLinks() {
        // 安排一组重复文件（内容相同、路径不同）
        var keeper = Path.Combine(_root, "keep.txt");
        var dupA = Path.Combine(_root, "a.txt");
        var dupB = Path.Combine(_root, "sub", "b.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(dupB)!);
        File.WriteAllText(keeper, "shared-content");
        File.WriteAllText(dupA, "shared-content");
        File.WriteAllText(dupB, "shared-content");
        var group = new DuplicateFileGroup("HASH", "shared-content".Length, [keeper, dupA, dupB]);

        var results = await HardLinker.LinkAsync([group]);

        // 每个替换文件都成功，释放字节 = 2 × 文件大小，且不残留 .bak
        Assert.All(results, r => Assert.True(r.Success, r.Error ?? "unknown error"));
        Assert.Equal(2, results.Count);
        Assert.Equal(2 * "shared-content".Length, results.Sum(r => r.FreedBytes));
        Assert.False(File.Exists(dupA + ".bak"));
        Assert.False(File.Exists(dupB + ".bak"));

        // 硬链接生效的证明：改写保留文件内容，链接副本读到相同变化（共享同一份数据）
        File.WriteAllText(keeper, "modified-through-keeper");
        Assert.Equal("modified-through-keeper", File.ReadAllText(dupA));
        Assert.Equal("modified-through-keeper", File.ReadAllText(dupB));
    }

    [Fact]
    public async Task Link_MissingDuplicate_FailsWithoutAffectingOthers() {
        var keeper = Path.Combine(_root, "keep.txt");
        File.WriteAllText(keeper, "content");
        var dupA = Path.Combine(_root, "a.txt");
        File.WriteAllText(dupA, "content");
        var gone = Path.Combine(_root, "gone.txt");
        var group = new DuplicateFileGroup("HASH", 7, [keeper, dupA, gone]);

        var results = await HardLinker.LinkAsync([group]);

        Assert.Equal(2, results.Count);
        // 不存在的文件以失败结果返回，不影响其他文件正常链接
        var goneResult = Assert.Single(results, r => !r.Success);
        Assert.Equal(gone, goneResult.FilePath);
        Assert.Contains("不存在", goneResult.Error);
        var success = Assert.Single(results, r => r.Success);
        Assert.Equal(dupA, success.FilePath);
        Assert.Equal(7, success.FreedBytes);
    }

    [Fact]
    public async Task Link_EmptyGroups_ReturnsEmpty() {
        var results = await HardLinker.LinkAsync([]);
        Assert.Empty(results);
    }
}
