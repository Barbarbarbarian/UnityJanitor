using System.Text;
using System.Text.RegularExpressions;

namespace UnityJanitor.Core.BuildScanning;

/// <summary>
/// 扫描目录树中的 Unity 打包产物目录（exe + 同名 _Data），读取 Unity 版本并提供整目录删除。
/// </summary>
public static partial class BuildScanner {
    // _Data 内任一特征文件存在即视为 Unity 构建数据（不同版本/配置打包产物结构有差异）
    static readonly string[] DataMarkers = { "globalgamemanagers", "data.unity3d", "level0", "sharedassets0.assets" };

    // Unity 版本号出现在 globalgamemanagers 文件头部，如 2022.3.41f1 / 6000.0.23f1
    [GeneratedRegex(@"\d{4}\.\d+\.\d+[abfp]\d+")]
    private static partial Regex UnityVersionRegex();

    public static async Task<IReadOnlyList<UnityBuildEntry>> ScanAsync(
        string root,
        int depth,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"目录不存在: {root}");
        return await Task.Run(() => Scan(root, depth, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<UnityBuildEntry> Scan(
        string root,
        int depth,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        var results = new List<UnityBuildEntry>();
        var queue = new Queue<(string Dir, int CurDepth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var (dir, curDepth) = queue.Dequeue();
            visited++;
            if (visited % 64 == 0)
                progress?.Report(new ScanProgress($"正在扫描 {dir}", results.Count));

            if (TryFindBuild(dir, out var entry)) {
                progress?.Report(new ScanProgress($"正在统计大小 {dir}", results.Count + 1));
                entry = entry with {
                    SizeBytes = Filesystem.GetDirectorySize(dir, ct),
                    LastWriteTime = File.GetLastWriteTime(entry.ExePath),
                };
                results.Add(entry);
                // 打包目录不再深入：体积巨大且内部不会有嵌套构建
                continue;
            }

            if (curDepth >= depth)
                continue;
            try {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", Filesystem.TraverseOptions))
                    queue.Enqueue((sub, curDepth + 1));
            }
            catch (IOException) { /* 无权限或已移除，忽略 */ }
            catch (UnauthorizedAccessException) { }
        }

        return results;
    }

    static bool TryFindBuild(string dir, out UnityBuildEntry entry) {
        entry = null!;
        try {
            foreach (var exe in Directory.EnumerateFiles(dir, "*.exe", Filesystem.TraverseOptions)) {
                var stem = Path.GetFileNameWithoutExtension(exe);
                var dataDir = Path.Combine(dir, stem + "_Data");
                if (!Directory.Exists(dataDir) || !HasUnityMarker(dataDir, dir))
                    continue;
                entry = new UnityBuildEntry(dir, exe, stem, ReadUnityVersion(dataDir), 0, DateTime.MinValue);
                return true;
            }
        }
        catch (IOException) { /* 无权限或已移除，忽略 */ }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    static bool HasUnityMarker(string dataDir, string buildDir) {
        foreach (var marker in DataMarkers)
            if (File.Exists(Path.Combine(dataDir, marker)))
                return true;
        return File.Exists(Path.Combine(buildDir, "UnityPlayer.dll"));
    }

    static string? ReadUnityVersion(string dataDir) {
        var ggm = Path.Combine(dataDir, "globalgamemanagers");
        if (!File.Exists(ggm))
            return null;
        try {
            using var stream = File.OpenRead(ggm);
            var buffer = new byte[64];
            int read = stream.Read(buffer, 0, buffer.Length);
            return UnityVersionRegex().Match(Encoding.ASCII.GetString(buffer, 0, read)) is { Success: true } m
                ? m.Value
                : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static async Task<IReadOnlyList<BuildDeleteResult>> DeleteAsync(
        IReadOnlyList<UnityBuildEntry> entries,
        bool sendToRecycleBin,
        IProgress<DeleteProgress>? progress = null,
        CancellationToken ct = default) {
        return await Task.Run(() => Delete(entries, sendToRecycleBin, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<BuildDeleteResult> Delete(
        IReadOnlyList<UnityBuildEntry> entries,
        bool sendToRecycleBin,
        IProgress<DeleteProgress>? progress,
        CancellationToken ct) {
        var results = new List<BuildDeleteResult>(entries.Count);
        for (int index = 0; index < entries.Count; index++) {
            ct.ThrowIfCancellationRequested();
            var entry = entries[index];
            progress?.Report(new DeleteProgress(index, entries.Count, entry.BuildPath));
            try {
                // 已不存在的目录视为成功（扫描与删除之间可能被外部清理）
                long freed = 0;
                if (Directory.Exists(entry.BuildPath)) {
                    RecycleBin.DeleteDirectory(entry.BuildPath, sendToRecycleBin);
                    freed = entry.SizeBytes;
                }
                results.Add(new BuildDeleteResult(entry.BuildPath, true, freed, null));
            }
            catch (Exception ex) {
                results.Add(new BuildDeleteResult(entry.BuildPath, false, 0, ex.Message));
            }
        }
        return results;
    }
}
