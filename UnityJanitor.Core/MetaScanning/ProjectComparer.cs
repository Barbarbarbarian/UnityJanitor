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
/// 流程：先扫完 A，随后流式扫描 B——B 的每个 meta 一解析到就与 A 比对，确认的差异立即经 entryProgress 上报，
/// 不必等全工程扫完；"仅 A 有"依赖 B 的完整结果，在 B 扫描结束后一次性产出并包含在返回值中。
/// 上报的条目是临时结论（同 GUID 更多成员到来时会被更新），以最终返回值为准。
/// </summary>
public static class ProjectComparer {
    public static async Task<ProjectDiffResult> DiffAsync(
        string projectRootA,
        string projectRootB,
        IProgress<ScanProgress>? progress = null,
        IProgress<ProjectDiffEntry>? entryProgress = null,
        CancellationToken ct = default) {
        var metasA = await MetaScanner.ScanAsync(projectRootA, progress, ct).ConfigureAwait(false);
        return await Task.Run(() => CompareStreaming(projectRootA, metasA, projectRootB, progress, entryProgress, ct), ct)
            .ConfigureAwait(false);
    }

    static ProjectDiffResult CompareStreaming(
        string rootA,
        IReadOnlyList<MetaFileInfo> metasA,
        string rootB,
        IProgress<ScanProgress>? progress,
        IProgress<ProjectDiffEntry>? entryProgress,
        CancellationToken ct) {
        var byGuidA = metasA.GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var byGuidB = new Dictionary<string, List<MetaFileInfo>>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, ProjectDiffEntry>(StringComparer.OrdinalIgnoreCase);
        // A 侧文件会被同一 GUID 的多次到达反复比对，缓存哈希避免重复读盘
        var hashCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int reported = 0;

        void Emit(string guid, ProjectDiffEntry entry) {
            entries[guid] = entry;
            entryProgress?.Report(entry);
            reported++;
            if (reported % 16 == 1)
                progress?.Report(new ScanProgress($"已发现 {reported} 条差异", reported));
        }

        MetaScanner.ScanCore(rootB, metaB => {
            ct.ThrowIfCancellationRequested();
            if (!byGuidB.TryGetValue(metaB.Guid, out var listB))
                byGuidB[metaB.Guid] = listB = [metaB];
            else
                listB.Add(metaB);

            var listA = byGuidA.GetValueOrDefault(metaB.Guid);
            if (listA == null) {
                // 仅 B 有：B 侧同 GUID 更多成员到来时整组更新再上报
                Emit(metaB.Guid, new ProjectDiffEntry(ProjectDiffStatus.OnlyInB, metaB.Guid,
                    [], RelativePaths(rootB, listB), null, 0, TotalSize(listB)));
                return;
            }

            var relA = RelativePaths(rootA, listA);
            var relB = RelativePaths(rootB, listB);
            bool samePaths = relA.SequenceEqual(relB, StringComparer.OrdinalIgnoreCase);
            if (!samePaths) {
                Emit(metaB.Guid, new ProjectDiffEntry(ProjectDiffStatus.Moved, metaB.Guid, relA, relB,
                    ContentSetsEqual(listA, listB, hashCache, ct), TotalSize(listA), TotalSize(listB)));
            }
            else if (!ContentSetsEqual(listA, listB, hashCache, ct)) {
                Emit(metaB.Guid, new ProjectDiffEntry(ProjectDiffStatus.Changed, metaB.Guid, relA, relB,
                    false, TotalSize(listA), TotalSize(listB)));
            }
            // 路径与内容都一致：不产出差异条目（理论边缘：早期成员不一致后来变一致，由完成时的对账移除）
        }, progress, ct);

        // 仅 A 有：B 扫描结束后才能确定
        foreach (var (guid, listA) in byGuidA) {
            if (!byGuidB.ContainsKey(guid))
                entries[guid] = new ProjectDiffEntry(ProjectDiffStatus.OnlyInA, guid,
                    RelativePaths(rootA, listA), [], null, TotalSize(listA), 0);
        }

        int sharedCount = byGuidB.Keys.Count(byGuidA.ContainsKey);
        int identical = sharedCount - entries.Values.Count(e =>
            e.Status is ProjectDiffStatus.Moved or ProjectDiffStatus.Changed);

        // 需要处理/关注的差异排前面
        var sorted = entries.Values
            .OrderBy(e => e.Status switch {
                ProjectDiffStatus.Changed => 0,
                ProjectDiffStatus.Moved => 1,
                ProjectDiffStatus.OnlyInA => 2,
                _ => 3,
            })
            .ThenBy(e => e.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ProjectDiffResult(sorted, byGuidA.Count + byGuidB.Count - sharedCount, identical);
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
    /// 先按 (IsFolder, Exists, Size) 分桶：桶计数不同直接不等，免去整文件哈希；
    /// 只有大小相等、必须比内容的文件桶才计算 MD5（经 hashCache 去重，A 侧文件不重复读盘）。
    /// </summary>
    static bool ContentSetsEqual(
        IReadOnlyList<MetaFileInfo> listA,
        IReadOnlyList<MetaFileInfo> listB,
        Dictionary<string, string> hashCache,
        CancellationToken ct) {
        var bucketsA = listA.Select(CreateFingerprint).ToLookup(f => f.Key);
        var bucketsB = listB.Select(CreateFingerprint).ToLookup(f => f.Key);
        var keys = bucketsA.Select(g => g.Key)
            .Union(bucketsB.Select(g => g.Key))
            .ToList();
        foreach (var key in keys) {
            ct.ThrowIfCancellationRequested();
            var groupA = bucketsA[key].ToList();
            var groupB = bucketsB[key].ToList();
            if (groupA.Count != groupB.Count)
                return false;
            if (key.IsFolder || !key.Exists)
                continue;
            // 大小相同的文件桶：MD5 多重集比较
            var hashesA = groupA.Select(f => HashOf(f.Meta.AssetPath, hashCache))
                .OrderBy(h => h, StringComparer.Ordinal).ToList();
            var hashesB = groupB.Select(f => HashOf(f.Meta.AssetPath, hashCache))
                .OrderBy(h => h, StringComparer.Ordinal).ToList();
            if (!hashesA.SequenceEqual(hashesB))
                return false;
        }
        return true;
    }

    readonly record struct Fingerprint(bool IsFolder, bool Exists, long Size, MetaFileInfo Meta) {
        public (bool IsFolder, bool Exists, long Size) Key => (IsFolder, Exists, Size);
    }

    static Fingerprint CreateFingerprint(MetaFileInfo meta) {
        if (meta.IsFolder)
            return new Fingerprint(true, Directory.Exists(meta.AssetPath), 0, meta);
        if (!File.Exists(meta.AssetPath))
            return new Fingerprint(false, false, 0, meta);
        return new Fingerprint(false, true, new FileInfo(meta.AssetPath).Length, meta);
    }

    static string HashOf(string path, Dictionary<string, string> hashCache) {
        if (!hashCache.TryGetValue(path, out var hash)) {
            hash = ComputeMd5(path);
            hashCache[path] = hash;
        }
        return hash;
    }

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
