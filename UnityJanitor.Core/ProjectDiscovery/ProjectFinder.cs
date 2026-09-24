using System.Diagnostics.CodeAnalysis;

namespace UnityJanitor.Core.ProjectDiscovery;

/// <summary>
/// 扫描一个或多个目录树，盘点其中的 Unity 工程（只读）。
/// 与 LibraryCleaner 的普查互补：无 Library 的从未打开过的工程同样上报，
/// 并附带编辑器版本（ProjectVersion.txt）、版本控制状态与 Assets 最近写入时间——
/// 这些是「先扫一下有哪些工程再决定干什么」要用的决策信息。
/// </summary>
public static class ProjectFinder {
    /// <summary>
    /// 整盘扫描的负担预检：按目录名整名跳过的系统/应用目录（大小写不敏感）。
    /// 这些目录里不会有 Unity 工程，但会拖慢扫描数个数量级；显式传入的根不受此表约束。
    /// </summary>
    static readonly HashSet<string> PrunedFolders = new(StringComparer.OrdinalIgnoreCase) {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData",
        "$RECYCLE.BIN", "System Volume Information", "Config.Msi", "Recovery", "PerfLogs",
    };

    public static async Task<IReadOnlyList<DiscoveredProject>> FindAsync(
        IReadOnlyList<string> roots,
        ProjectDiscoveryOptions options,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        foreach (var root in roots) {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException($"目录不存在: {root}");
        }
        return await Task.Run(() => Find(roots, options, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<DiscoveredProject> Find(
        IReadOnlyList<string> roots,
        ProjectDiscoveryOptions options,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        var results = new List<DiscoveredProject>();
        // 多根可能互相包含（D:\ 与 D:\Games），规范化后去重，保证工程只报一次
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Dir, int Depth)>();
        foreach (var root in roots)
            queue.Enqueue((root, 0));
        int visitedCount = 0;

        while (queue.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();
            if (!visited.Add(Canonicalize(dir)))
                continue;
            visitedCount++;
            if (visitedCount % 64 == 0)
                progress?.Report(new ScanProgress($"正在扫描 {dir}", results.Count));

            if (TryCreateEntry(dir, options.IncludeLibrarySizes, ct, out var project)) {
                results.Add(project);
                // 检测到工程后不再深入其子目录：嵌套 Unity 工程极罕见，跳过可避免遍历 Assets
                continue;
            }

            if (depth >= options.Depth)
                continue;
            try {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", Filesystem.TraverseOptions)) {
                    if (!PrunedFolders.Contains(Path.GetFileName(sub)))
                        queue.Enqueue((sub, depth + 1));
                }
            }
            catch (IOException) { /* 无权限或已移除，忽略 */ }
            catch (UnauthorizedAccessException) { }
        }

        return results;
    }

    static string Canonicalize(string dir) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));

    /// <summary>
    /// 判定并组装工程条目。ProjectSettings/ProjectVersion.txt 是最权威的工程标记；
    /// 老工程可能没有版本文件，退回目录标记（Assets + Packages|ProjectSettings）。
    /// 根下有 package.json 的不是工程——那是包或 Unity 编辑器自带的工程模板。
    /// </summary>
    static bool TryCreateEntry(string dir, bool includeLibrarySizes, CancellationToken ct, [NotNullWhen(true)] out DiscoveredProject? project) {
        project = null;
        var versionFile = Path.Combine(dir, "ProjectSettings", "ProjectVersion.txt");
        string? version = File.Exists(versionFile) ? ReadUnityVersion(versionFile) : null;
        if (version is null && !ProjectMarkers.IsUnityProject(dir))
            return false;
        if (File.Exists(Path.Combine(dir, "package.json")))
            return false;

        var libraryPath = Path.Combine(dir, "Library");
        long? librarySize = null;
        if (includeLibrarySizes && Directory.Exists(libraryPath))
            librarySize = Filesystem.GetDirectorySize(libraryPath, ct);

        project = new DiscoveredProject(
            dir,
            version,
            Directory.Exists(libraryPath),
            HasMetadataDir(dir, ".svn"),
            HasMetadataDir(dir, ".git"),
            librarySize,
            TryGetLastWrite(Path.Combine(dir, "Assets")));
        return true;
    }

    /// <summary>解析 ProjectVersion.txt 的 m_EditorVersion 行（2021.3.5f1 形态）；读不出返回 null。</summary>
    static string? ReadUnityVersion(string versionFile) {
        try {
            foreach (var line in File.ReadLines(versionFile)) {
                if (!line.StartsWith("m_EditorVersion:", StringComparison.Ordinal))
                    continue;
                var value = line["m_EditorVersion:".Length..].Trim();
                return value.Length > 0 ? value : null;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>
    /// 版本控制元数据探测：SVN 1.7+ 与 Git 都只在工作副本根放一个元数据目录，
    /// 工程本身常在子目录，故沿祖先链向上找（每层一次 Directory.Exists，代价可忽略）。
    /// </summary>
    static bool HasMetadataDir(string dir, string name) {
        var current = new DirectoryInfo(dir);
        while (current is not null) {
            if (Directory.Exists(Path.Combine(current.FullName, name)))
                return true;
            current = current.Parent!;
        }
        return false;
    }

    static DateTime TryGetLastWrite(string path) {
        try {
            return Directory.GetLastWriteTime(path);
        }
        catch {
            return DateTime.MinValue;
        }
    }
}
