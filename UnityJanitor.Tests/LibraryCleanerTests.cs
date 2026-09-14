using UnityJanitor.Core;
using UnityJanitor.Core.LibraryCleaning;
using Xunit;

namespace UnityJanitor.Tests;

public class LibraryCleanerTests : IDisposable {
    readonly string _root;

    public LibraryCleanerTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    static string CreateUnityProject(string parent, string name, bool valid = true, int fileCount = 3) {
        var proj = Path.Combine(parent, name);
        Directory.CreateDirectory(Path.Combine(proj, "Assets"));
        Directory.CreateDirectory(Path.Combine(proj, valid ? "Packages" : "SomethingElse"));
        var lib = Path.Combine(proj, "Library");
        Directory.CreateDirectory(lib);
        for (int i = 0; i < fileCount; i++)
            File.WriteAllText(Path.Combine(lib, $"file{i}.txt"), new string('x', 1024));
        return proj;
    }

    [Fact]
    public async Task Scan_FindsValidUnityProject() {
        var proj = CreateUnityProject(_root, "ProjA");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });
        var entry = Assert.Single(entries);
        Assert.Equal(proj, entry.ProjectPath);
        Assert.True(entry.LibrarySizeBytes >= 3 * 1024);
    }

    [Fact]
    public async Task Scan_IgnoresNonUnityLibrary() {
        CreateUnityProject(_root, "NotUnity", valid: false);
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });
        Assert.Empty(entries);
    }

    [Fact]
    public async Task Scan_DetectsProjectAtRootItself() {
        Directory.CreateDirectory(Path.Combine(_root, "Assets"));
        Directory.CreateDirectory(Path.Combine(_root, "Packages"));
        Directory.CreateDirectory(Path.Combine(_root, "Library"));
        File.WriteAllText(Path.Combine(_root, "Library", "f.txt"), "x");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 0 });
        Assert.Single(entries);
        Assert.Equal(_root, entries[0].ProjectPath);
    }

    [Fact]
    public async Task Scan_RespectsDepth() {
        // 工程位于 _root/a/b/DeepProj，Library 在第 3 层
        var nested = Path.Combine(_root, "a", "b");
        Directory.CreateDirectory(nested);
        CreateUnityProject(nested, "DeepProj");

        var shallow = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 2 });
        Assert.Empty(shallow);

        var deep = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 3 });
        Assert.Single(deep);
    }

    [Fact]
    public async Task Scan_IncludesExtraFoldersWhenEnabled() {
        var proj = CreateUnityProject(_root, "ProjB");
        Directory.CreateDirectory(Path.Combine(proj, "Temp"));
        File.WriteAllText(Path.Combine(proj, "Temp", "t.log"), new string('y', 2048));

        var withExtras = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1, IncludeTemp = true });
        var entry = Assert.Single(withExtras);
        Assert.Contains(entry.ExtraFolders, f => f.Kind == ExtraFolderKind.Temp && f.SizeBytes >= 2048);

        var withoutExtras = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });
        Assert.Empty(Assert.Single(withoutExtras).ExtraFolders);
    }

    [Fact]
    public async Task Delete_Permanent_RemovesOnlyCacheFolders() {
        var proj = CreateUnityProject(_root, "DelPerm");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });

        var results = await LibraryCleaner.DeleteAsync(entries, sendToRecycleBin: false);

        Assert.All(results, r => Assert.True(r.Success, r.Error ?? "unknown error"));
        Assert.False(Directory.Exists(Path.Combine(proj, "Library")));
        Assert.True(Directory.Exists(Path.Combine(proj, "Assets")));
    }

    [Fact]
    public async Task Delete_RecycleBin_RemovesFolders() {
        var proj = CreateUnityProject(_root, "DelRecycle");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });

        var results = await LibraryCleaner.DeleteAsync(entries, sendToRecycleBin: true);

        Assert.All(results, r => Assert.True(r.Success, r.Error ?? "unknown error"));
        Assert.False(Directory.Exists(Path.Combine(proj, "Library")));
    }

    class CollectingProgress : IProgress<DeleteProgress> {
        public List<DeleteProgress> Items { get; } = new();
        public void Report(DeleteProgress value) => Items.Add(value);
    }

    [Fact]
    public async Task Delete_ReportsProgressPerProject() {
        CreateUnityProject(_root, "ProgA");
        CreateUnityProject(_root, "ProgB");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });

        var progress = new CollectingProgress();
        await LibraryCleaner.DeleteAsync(entries, sendToRecycleBin: false, progress);

        Assert.Equal(2, progress.Items.Count);
        Assert.Equal(new[] { 0, 1 }, progress.Items.Select(p => p.ProjectsCompleted));
        Assert.All(progress.Items, p => Assert.Equal(2, p.TotalProjects));
        Assert.All(progress.Items, p => Assert.False(string.IsNullOrEmpty(p.CurrentPath)));
    }

    [Fact]
    public async Task Delete_CancelledBeforeStart_ThrowsAndKeepsFolders() {
        var proj = CreateUnityProject(_root, "CancelMe");
        var entries = await LibraryCleaner.ScanAsync(_root, new LibraryCleanOptions { Depth = 1 });

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => LibraryCleaner.DeleteAsync(entries, sendToRecycleBin: false, null, cts.Token));

        Assert.True(Directory.Exists(Path.Combine(proj, "Library")));
    }
}
