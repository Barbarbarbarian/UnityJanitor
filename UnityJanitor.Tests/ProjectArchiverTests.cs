using System.IO.Compression;
using UnityJanitor.Core.Archiving;
using Xunit;

namespace UnityJanitor.Tests;

public class ProjectArchiverTests : IDisposable {
    readonly string _root;
    readonly string _output;

    public ProjectArchiverTests() {
        _root = Path.Combine(Path.GetTempPath(), "UnityJanitorArchTests_" + Guid.NewGuid().ToString("N"));
        _output = Path.Combine(_root, "out");
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try { Directory.Delete(_root, true); } catch { /* 忽略清理失败 */ }
    }

    static string CreateUnityProject(string parent, string name) {
        var proj = Path.Combine(parent, name);
        Directory.CreateDirectory(Path.Combine(proj, "Assets"));
        Directory.CreateDirectory(Path.Combine(proj, "Packages"));
        Directory.CreateDirectory(Path.Combine(proj, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(proj, "Library"));
        File.WriteAllText(Path.Combine(proj, "Assets", "main.cs"), "// hello");
        File.WriteAllText(Path.Combine(proj, "Library", "cache.bin"), new string('x', 1024));
        return proj;
    }

    static List<string> EntryNames(string zipPath) {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.Select(e => e.FullName).ToList();
    }

    [Fact]
    public async Task Scan_FindsUnityProjects() {
        CreateUnityProject(_root, "ProjA");
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        CreateUnityProject(Path.Combine(_root, "sub"), "ProjB");
        var projects = await ProjectArchiver.ScanProjectsAsync(_root, depth: 2);
        Assert.Equal(2, projects.Count);
    }

    [Fact]
    public async Task Archive_ExcludesListedNames() {
        var proj = CreateUnityProject(_root, "ProjE");
        File.WriteAllText(Path.Combine(proj, ".mcp.json"), "{}");

        var results = await ProjectArchiver.ArchiveAsync([proj], _root,
            new ArchiveOptions { OutputDirectory = _output });

        var entries = EntryNames(Assert.Single(results).ArchivePath);
        Assert.Contains("ProjE/Assets/main.cs", entries);
        Assert.DoesNotContain(entries, e => e.Contains("Library"));
        Assert.DoesNotContain(entries, e => e.Contains(".mcp.json"));
    }

    [Fact]
    public async Task Archive_EachProjectMode_ProducesOneZipPerProject() {
        CreateUnityProject(_root, "P1");
        CreateUnityProject(_root, "P2");

        var results = await ProjectArchiver.ArchiveAsync(
            [Path.Combine(_root, "P1"), Path.Combine(_root, "P2")], _root,
            new ArchiveOptions { OutputDirectory = _output });

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(File.Exists(r.ArchivePath)));
        Assert.Contains("P1_", Path.GetFileName(results[0].ArchivePath));
    }

    [Fact]
    public async Task Archive_SingleMode_KeepsMiscFiles() {
        CreateUnityProject(_root, "OnlyProj");
        File.WriteAllText(Path.Combine(_root, "readme.txt"), "杂项");

        var results = await ProjectArchiver.ArchiveAsync([Path.Combine(_root, "OnlyProj")], _root,
            new ArchiveOptions { OutputDirectory = _output, SingleArchive = true });

        var result = Assert.Single(results);
        var entries = EntryNames(result.ArchivePath);
        Assert.Contains("OnlyProj/Assets/main.cs", entries);
        Assert.Contains("readme.txt", entries);
        // 工程子树不重复出现（杂项遍历跳过工程）
        Assert.Equal(1, entries.Count(e => e.EndsWith("main.cs")));
    }

    [Fact]
    public async Task Archive_ReportsSkippedFilesWhenReadFails() {
        var proj = CreateUnityProject(_root, "ProjL");
        // 独占锁住一个文件：归档的 File.OpenRead 读取失败 → 跳过但必须上报
        var locked = Path.Combine(proj, "Assets", "locked.cs");
        File.WriteAllText(locked, "// occupied");
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var results = await ProjectArchiver.ArchiveAsync([proj], _root,
            new ArchiveOptions { OutputDirectory = _output });

        var result = Assert.Single(results);
        var entry = "ProjL/Assets/locked.cs";
        Assert.Contains(entry, result.SkippedFiles);
        Assert.DoesNotContain(EntryNames(result.ArchivePath), e => e == entry);
        Assert.Equal(1, result.FileCount); // main.cs 正常入包
    }

    [Fact]
    public async Task Archive_SkipCompressedAssets_StoresAlreadyCompressed() {
        var proj = CreateUnityProject(_root, "ProjS");
        var png = Path.Combine(proj, "Assets", "tex.png");
        var payload = new byte[4096];
        new Random(42).NextBytes(payload); // 高熵数据：deflate 压不动，Stored 判定稳定
        File.WriteAllBytes(png, payload);

        var results = await ProjectArchiver.ArchiveAsync([proj], _root,
            new ArchiveOptions { OutputDirectory = _output, SkipCompressedAssets = true });

        using var zip = ZipFile.OpenRead(Assert.Single(results).ArchivePath);
        var entry = zip.GetEntry("ProjS/Assets/tex.png");
        Assert.NotNull(entry);
        // NoCompression（Stored）下压缩后长度等于原始长度
        Assert.Equal(payload.Length, entry.CompressedLength);
    }

    [WindowsOnlyFact]
    public async Task Archive_MaterializesJunctionAndSurvivesLoops() {
        var proj = CreateUnityProject(_root, "ProjJ");
        // 共享包放在工程外，工程内用 junction 指进去
        var shared = Path.Combine(_root, "SharedPkg");
        Directory.CreateDirectory(Path.Combine(shared, "com.demo.pkg"));
        File.WriteAllText(Path.Combine(shared, "com.demo.pkg", "lib.js"), "shared-content");
        var junction = Path.Combine(proj, "Packages", "embedded");
        RunCmd($@"mklink /J ""{junction}"" ""{shared}""");
        // 循环链接：指回工程自身
        RunCmd($@"mklink /J ""{Path.Combine(proj, "Assets", "loop")}"" ""{proj}""");

        var results = await ProjectArchiver.ArchiveAsync([proj], _root,
            new ArchiveOptions { OutputDirectory = _output });

        var entries = EntryNames(Assert.Single(results).ArchivePath);
        // junction 物化：包内是真实文件而非链接
        Assert.Contains("ProjJ/Packages/embedded/com.demo.pkg/lib.js", entries);
        // 循环防护：指回自身的链接整体跳过（其内容本就会以原路径进包，物化反而重复）
        Assert.DoesNotContain(entries, e => e.Contains("Assets/loop/"));
    }

    static void RunCmd(string args) {
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + args) {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit(5000);
    }

    [Fact]
    public void ParseGitignore_OnlySimpleNames() {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in new[] {
                     "Library",        // 采纳
                     ".vscode/",       // 采纳（尾斜杠剥掉）
                     "*.pdb",          // 通配符，忽略
                     "Build/**",       // 路径，忽略
                     "# comment",      // 注释
                     "!KeepMe",        // 否定
                     "",               // 空
                     ".zcode",         // 采纳
                 })
            IgnoreRules.CollectSimpleLine(line, names);

        Assert.Equal(new[] { ".vscode", ".zcode", "Library" },
            names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());
    }
}

/// <summary>仅在 Windows 上运行（junction 依赖 mklink）。</summary>
public sealed class WindowsOnlyFactAttribute : FactAttribute {
    public WindowsOnlyFactAttribute() {
        if (!OperatingSystem.IsWindows())
            Skip = "仅 Windows";
    }
}
