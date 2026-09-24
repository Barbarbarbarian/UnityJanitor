using UnityJanitor.Core.ProjectDiscovery;
using Xunit;

namespace UnityJanitor.Tests;

/// <summary>
/// ProjectFinder 引擎测试。夹具纪律（AGENTS 踩坑 13）：工程夹具必须符合 Unity 真实结构，
/// 否则引擎静默跳过是正确行为——排查「扫不到」前先核对夹具。
/// </summary>
public class ProjectFinderTests : IDisposable {
    readonly string _root;

    public ProjectFinderTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorFindTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    /// <summary>造一个 Unity 工程夹具：Assets + Packages + ProjectSettings/ProjectVersion.txt；Library 可选。</summary>
    static string CreateProject(string dir, string? version = "2022.3.10f1", bool withLibrary = false, bool withSvn = false) {
        Directory.CreateDirectory(Path.Combine(dir, "Assets"));
        Directory.CreateDirectory(Path.Combine(dir, "Packages"));
        Directory.CreateDirectory(Path.Combine(dir, "ProjectSettings"));
        if (version is not null)
            File.WriteAllText(Path.Combine(dir, "ProjectSettings", "ProjectVersion.txt"),
                $"m_EditorVersion: {version}\nm_EditorVersionWithRevision: {version} (abcdef01234567890123456789012345)\n");
        if (withLibrary) {
            Directory.CreateDirectory(Path.Combine(dir, "Library"));
            File.WriteAllBytes(Path.Combine(dir, "Library", "artifact.bin"), new byte[1000]);
        }
        if (withSvn)
            Directory.CreateDirectory(Path.Combine(dir, ".svn"));
        return dir;
    }

    [Fact]
    public async Task FindsProjectWithVersionAndLibrary() {
        var project = CreateProject(Path.Combine(_root, "ProjA"), withLibrary: true);

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        var entry = Assert.Single(found);
        Assert.Equal(project, entry.ProjectPath);
        Assert.Equal("2022.3.10f1", entry.UnityVersion);
        Assert.True(entry.HasLibrary);
    }

    [Fact]
    public async Task FindsProjectWithoutLibrary_NeverOpened() {
        // 无 Library 的工程是「盘点有哪些工程」最想看到的，恰是 lib scan 的盲区
        CreateProject(Path.Combine(_root, "FreshProj"), withLibrary: false);

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        var entry = Assert.Single(found);
        Assert.False(entry.HasLibrary);
        Assert.Null(entry.LibrarySizeBytes);
    }

    [Fact]
    public async Task FindsOldProjectWithoutVersionFile_ReportsNullVersion() {
        var project = CreateProject(Path.Combine(_root, "LegacyProj"), version: null);

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        var entry = Assert.Single(found);
        Assert.Equal(project, entry.ProjectPath);
        Assert.Null(entry.UnityVersion);
    }

    [Fact]
    public async Task SkipsPackageTemplateFolders() {
        // Unity 编辑器自带的工程模板（com.unity.template.*）结构上是工程，但根有 package.json
        var template = Path.Combine(_root, "com.unity.template.3d");
        CreateProject(template);
        File.WriteAllText(Path.Combine(template, "package.json"), """{ "name": "com.unity.template.3d" }""");

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        Assert.Empty(found);
    }

    [Fact]
    public async Task NonProjectFoldersAreNotReported() {
        Directory.CreateDirectory(Path.Combine(_root, "Docs"));
        Directory.CreateDirectory(Path.Combine(_root, "OnlyAssets"));
        Directory.CreateDirectory(Path.Combine(_root, "OnlyAssets", "Assets"));
        CreateProject(Path.Combine(_root, "RealProj"));

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        Assert.Equal([Path.Combine(_root, "RealProj")], found.Select(p => p.ProjectPath));
    }

    [Fact]
    public async Task RespectsDepthLimit() {
        // root(0) > level1(1) > level2(2) > Proj(3)：深度 2 够不到，深度 3 够得到
        var project = Path.Combine(_root, "level1", "level2", "Proj");
        CreateProject(project);

        var shallow = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions { Depth = 2 });
        var deep = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions { Depth = 3 });

        Assert.Empty(shallow);
        Assert.Equal([project], deep.Select(p => p.ProjectPath));
    }

    [Fact]
    public async Task PrunesSystemFoldersByName() {
        CreateProject(Path.Combine(_root, "Windows", "ProjW"));
        CreateProject(Path.Combine(_root, "Program Files", "ProjP"));
        CreateProject(Path.Combine(_root, "Games", "ProjG"));

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());

        Assert.Equal([Path.Combine(_root, "Games", "ProjG")], found.Select(p => p.ProjectPath));
    }

    [Fact]
    public async Task ExplicitRootIsNeverPruned() {
        var project = CreateProject(Path.Combine(_root, "ProgramData"));

        // 根自身叫 ProgramData（在剪枝清单里）也不剪：显式传入代表用户意图
        var found = await ProjectFinder.FindAsync([Path.Combine(_root, "ProgramData")], new ProjectDiscoveryOptions { Depth = 0 });

        Assert.Equal([project], found.Select(p => p.ProjectPath));
    }

    [Fact]
    public async Task MultiRoot_ScansBothWithoutDuplicates() {
        var projA = CreateProject(Path.Combine(_root, "A", "ProjA"));
        var projB = CreateProject(Path.Combine(_root, "B", "ProjB"));

        // 根互相包含（_root 与 _root\A）：去重后每个工程只报一次
        var found = await ProjectFinder.FindAsync([_root, Path.Combine(_root, "A")], new ProjectDiscoveryOptions());

        Assert.Equal([projA, projB], found.Select(p => p.ProjectPath).OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public async Task VersionControlFlags_WalkAncestors() {
        // SVN 1.7+ 只在工作副本根放 .svn：工程在子目录也要探出 svn 状态
        Directory.CreateDirectory(Path.Combine(_root, "WC"));
        Directory.CreateDirectory(Path.Combine(_root, "WC", ".git"));
        var project = CreateProject(Path.Combine(_root, "WC", "ProjInRepo"), withSvn: true);
        CreateProject(Path.Combine(_root, "Standalone"));

        var byPath = (await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions()))
            .ToDictionary(p => p.ProjectPath);

        Assert.True(byPath[project].HasSvn);
        Assert.True(byPath[project].HasGit);
        Assert.False(byPath[Path.Combine(_root, "Standalone")].HasSvn);
        Assert.False(byPath[Path.Combine(_root, "Standalone")].HasGit);
    }

    [Fact]
    public async Task IncludeLibrarySizes_ComputesSizeWhenAsked() {
        CreateProject(Path.Combine(_root, "Proj"), withLibrary: true);

        var withoutSizes = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions());
        var withSizes = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions { IncludeLibrarySizes = true });

        Assert.Null(Assert.Single(withoutSizes).LibrarySizeBytes);
        Assert.Equal(1000, Assert.Single(withSizes).LibrarySizeBytes);
    }

    [Fact]
    public async Task RootItselfBeingProject_IsDetected() {
        var project = CreateProject(_root, withLibrary: true);

        var found = await ProjectFinder.FindAsync([_root], new ProjectDiscoveryOptions { Depth = 0 });

        Assert.Equal([project], found.Select(p => p.ProjectPath));
    }

    [Fact]
    public async Task MissingRoot_Throws() {
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => ProjectFinder.FindAsync([Path.Combine(_root, "Nope")], new ProjectDiscoveryOptions()));
    }
}
