using System.Security.Cryptography;

namespace UnityJanitor.Core.MetaScanning;

/// <summary>工程对比条目状态。</summary>
public enum ProjectDiffStatus {
    /// <summary>仅工程 A 有该 GUID。</summary>
    OnlyInA,
    /// <summary>仅工程 B 有该 GUID。</summary>
    OnlyInB,
    /// <summary>两边都有但相对路径不同（移动过）。</summary>
    Moved,
    /// <summary>相对路径相同但内容不同（改过）。</summary>
    Changed,
}

/// <summary>一个 GUID 的对比结果。ContentEqual：true/false 为内容比对结论，null 表示未比对（仅单侧存在或含文件夹）。</summary>
public sealed record ProjectDiffEntry(
    ProjectDiffStatus Status,
    string Guid,
    IReadOnlyList<string> RelativePathsA,
    IReadOnlyList<string> RelativePathsB,
    bool? ContentEqual,
    long SizeA,
    long SizeB);

public sealed record ProjectDiffResult(
    IReadOnlyList<ProjectDiffEntry> Entries,
    int GuidsCompared,
    int IdenticalCount);

/// <summary>
/// 按 GUID 对比两个 Unity 工程的资源差异。
/// 旧工具 UnityProjectDiff 的重写版：同工程内 GUID 重复不再抛异常（GroupBy 安全分组），而是作为多条路径参与对比。
/// </summary>
public static class ProjectComparer {
    public static async Task<ProjectDiffResult> DiffAsync(
        string projectRootA,
        string projectRootB,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        var metasA = await MetaScanner.ScanAsync(projectRootA, progress, ct).ConfigureAwait(false);
        var metasB = await MetaScanner.ScanAsync(projectRootB, progress, ct).ConfigureAwait(false);
        return await Task.Run(() => Compare(projectRootA, metasA, projectRootB, metasB, progress, ct), ct)
            .ConfigureAwait(false);
    }

    static ProjectDiffResult Compare(
        string rootA,
        IReadOnlyList<MetaFileInfo> metasA,
        string rootB,
        IReadOnlyList<MetaFileInfo> metasB,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        // 用 GroupBy 而非 Dictionary.Add：同工程 GUID 重复正是要安全处理的场景
        var byGuidA = metasA.GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var byGuidB = metasB.GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var allGuids = byGuidA.Keys.Union(byGuidB.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var entries = new List<ProjectDiffEntry>();
        int identical = 0;

        for (int index = 0; index < allGuids.Count; index++) {
            ct.ThrowIfCancellationRequested();
            var guid = allGuids[index];
            if (index % 16 == 0)
                progress?.Report(new ScanProgress($"正在对比内容（{index}/{allGuids.Count}）", entries.Count));

            var listA = byGuidA.GetValueOrDefault(guid);
            var listB = byGuidB.GetValueOrDefault(guid);
            if (listB == null) {
                entries.Add(new ProjectDiffEntry(ProjectDiffStatus.OnlyInA, guid,
                    RelativePaths(rootA, listA!), [], null, TotalSize(listA!), 0));
                continue;
            }
            if (listA == null) {
                entries.Add(new ProjectDiffEntry(ProjectDiffStatus.OnlyInB, guid,
                    [], RelativePaths(rootB, listB), null, 0, TotalSize(listB)));
                continue;
            }

            var relA = RelativePaths(rootA, listA);
            var relB = RelativePaths(rootB, listB);
            bool samePaths = relA.SequenceEqual(relB, StringComparer.OrdinalIgnoreCase);
            bool contentEqual = ContentSetsEqual(listA, listB, ct);

            if (!samePaths) {
                entries.Add(new ProjectDiffEntry(ProjectDiffStatus.Moved, guid, relA, relB,
                    contentEqual, TotalSize(listA), TotalSize(listB)));
            }
            else if (!contentEqual) {
                entries.Add(new ProjectDiffEntry(ProjectDiffStatus.Changed, guid, relA, relB,
                    false, TotalSize(listA), TotalSize(listB)));
            }
            else {
                identical++;
            }
        }

        // 需要处理/关注的差异排前面
        var sorted = entries
            .OrderBy(e => e.Status switch {
                ProjectDiffStatus.Changed => 0,
                ProjectDiffStatus.Moved => 1,
                ProjectDiffStatus.OnlyInA => 2,
                _ => 3,
            })
            .ThenBy(e => e.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ProjectDiffResult(sorted, allGuids.Count, identical);
    }

    static List<string> RelativePaths(string root, IReadOnlyList<MetaFileInfo> metas) =>
        metas.Select(m => Path.GetRelativePath(root, m.AssetPath))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

    static long TotalSize(IReadOnlyList<MetaFileInfo> metas) =>
        metas.Where(m => !m.IsFolder)
            .Sum(m => File.Exists(m.AssetPath) ? new FileInfo(m.AssetPath).Length : 0);

    /// <summary>
    /// 比较两边内容指纹的有序多重集。不按路径配对——路径不同（Moved）恰恰是要比对内容的场景，
    /// 同路径场景下多重集比较与逐对比较等价。文件夹视为无内容，缺失视为不等。
    /// </summary>
    static bool ContentSetsEqual(
        IReadOnlyList<MetaFileInfo> listA,
        IReadOnlyList<MetaFileInfo> listB,
        CancellationToken ct) {
        var fpsA = listA.Select(m => ContentFingerprint(m, ct))
            .OrderBy(f => f.Hash, StringComparer.Ordinal).ThenBy(f => f.Size).ToList();
        var fpsB = listB.Select(m => ContentFingerprint(m, ct))
            .OrderBy(f => f.Hash, StringComparer.Ordinal).ThenBy(f => f.Size).ToList();
        if (fpsA.Count != fpsB.Count)
            return false;
        for (int i = 0; i < fpsA.Count; i++) {
            var (folderA, existsA, sizeA, hashA) = fpsA[i];
            var (folderB, existsB, sizeB, hashB) = fpsB[i];
            if (folderA != folderB || existsA != existsB || sizeA != sizeB || hashA != hashB)
                return false;
        }
        return true;
    }

    static (bool IsFolder, bool Exists, long Size, string Hash) ContentFingerprint(MetaFileInfo meta, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (meta.IsFolder)
            return (true, Directory.Exists(meta.AssetPath), 0, "");
        if (!File.Exists(meta.AssetPath))
            return (false, false, 0, "");
        long size = new FileInfo(meta.AssetPath).Length;
        return (false, true, size, ComputeMd5(meta.AssetPath));
    }

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
