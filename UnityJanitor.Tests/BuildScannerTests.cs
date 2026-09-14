using System.Text;
using UnityJanitor.Core;
using UnityJanitor.Core.BuildScanning;
using Xunit;

namespace UnityJanitor.Tests;

public class BuildScannerTests : IDisposable {
    readonly string _root;

    public BuildScannerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorBuildTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    /// <summary>构造一个可被识别的假 Unity 打包目录。</summary>
    static string CreateBuild(string parent, string name, string? version = "2022.3.41f1") {
        var dir = Path.Combine(parent, name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".exe"), "MZ");
        File.WriteAllText(Path.Combine(dir, "UnityPlayer.dll"), "x");
        var dataDir = Path.Combine(dir, name + "_Data");
        Directory.CreateDirectory(dataDir);
        if (version != null)
            File.WriteAllText(Path.Combine(dataDir, "globalgamemanagers"), version + "\0\0rest-of-binary");
        File.WriteAllText(Path.Combine(dataDir, "level0"), "x");
        return dir;
    }

    [Fact]
    public async Task Scan_FindsBuildAndParsesVersion() {
        var dir = CreateBuild(_root, "MyGame");
        var entries = await BuildScanner.ScanAsync(_root, depth: 1);
        var entry = Assert.Single(entries);
        Assert.Equal(dir, entry.BuildPath);
        Assert.Equal("MyGame", entry.ProductName);
        Assert.Equal("2022.3.41f1", entry.UnityVersion);
        Assert.True(entry.SizeBytes > 0);
    }

    [Fact]
    public async Task Scan_DetectsBuildWithoutVersionFile() {
        // 无 globalgamemanagers 时凭其他特征仍应识别，版本为 null
        var dir = CreateBuild(_root, "NoVer", version: null);
        var entries = await BuildScanner.ScanAsync(_root, depth: 1);
        var entry = Assert.Single(entries);
        Assert.Equal(dir, entry.BuildPath);
        Assert.Null(entry.UnityVersion);
    }

    [Fact]
    public async Task Scan_IgnoresNonUnityExe() {
        // 有 exe 但无 _Data；有 _Data 但无任何特征 —— 都不应识别
        var plain = Path.Combine(_root, "Plain");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "Plain.exe"), "MZ");

        var fake = Path.Combine(_root, "Fake");
        Directory.CreateDirectory(fake);
        File.WriteAllText(Path.Combine(fake, "Fake.exe"), "MZ");
        Directory.CreateDirectory(Path.Combine(fake, "Fake_Data"));

        var entries = await BuildScanner.ScanAsync(_root, depth: 1);
        Assert.Empty(entries);
    }

    [Fact]
    public async Task Scan_RespectsDepth() {
        var nested = Path.Combine(_root, "a", "b");
        Directory.CreateDirectory(nested);
        CreateBuild(nested, "DeepBuild");

        var shallow = await BuildScanner.ScanAsync(_root, depth: 2);
        Assert.Empty(shallow);

        var deep = await BuildScanner.ScanAsync(_root, depth: 3);
        Assert.Single(deep);
    }

    [Fact]
    public async Task Delete_Permanent_RemovesWholeDirectory() {
        var dir = CreateBuild(_root, "DelPerm");
        var entries = await BuildScanner.ScanAsync(_root, depth: 1);

        var results = await BuildScanner.DeleteAsync(entries, sendToRecycleBin: false);

        Assert.All(results, r => Assert.True(r.Success, r.Error ?? "unknown error"));
        Assert.False(Directory.Exists(dir));
    }

    class CollectingProgress : IProgress<DeleteProgress> {
        public List<DeleteProgress> Items { get; } = new();
        public void Report(DeleteProgress value) => Items.Add(value);
    }

    [Fact]
    public async Task Delete_ReportsProgressPerBuild() {
        CreateBuild(_root, "BuildA");
        CreateBuild(_root, "BuildB");
        var entries = await BuildScanner.ScanAsync(_root, depth: 1);

        var progress = new CollectingProgress();
        await BuildScanner.DeleteAsync(entries, sendToRecycleBin: false, progress);

        Assert.Equal(2, progress.Items.Count);
        Assert.Equal(new[] { 0, 1 }, progress.Items.Select(p => p.ProjectsCompleted));
        Assert.All(progress.Items, p => Assert.Equal(2, p.TotalProjects));
    }

    [Fact]
    public async Task Delete_CancelledBeforeStart_ThrowsAndKeepsDirectory() {
        var dir = CreateBuild(_root, "CancelMe");
        var entries = await BuildScanner.ScanAsync(_root, depth: 1);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => BuildScanner.DeleteAsync(entries, sendToRecycleBin: false, null, cts.Token));

        Assert.True(Directory.Exists(dir));
    }
}
