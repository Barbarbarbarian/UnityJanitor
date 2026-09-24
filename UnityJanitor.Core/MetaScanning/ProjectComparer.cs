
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

/// <summary>diff 的执行阶段：枚举两个工程的 meta 后进入比对，最后对账「仅 A 有」。</summary>
public enum DiffPhase {
    EnumeratingA,
    EnumeratingB,
    Comparing,
    Finalizing,
}

/// <summary>
/// diff 的分阶段进度。枚举期 Total=0（树遍历总量未知，只给递增计数）；
/// 比对期 Total 为 B 侧 meta 总数——分母确定，观看者能算出还剩多久。
/// Differences 为当前已确认条数（含会被撤回的临时结论），以最终结果为准。
/// </summary>
public sealed record DiffProgress(DiffPhase Phase, int Done, int Total, int Differences);

/// <summary>
/// 按 GUID 对比两个 Unity 工程的资源差异。
/// 旧工具 UnityProjectDiff 的重写版：同工程内 GUID 重复不再抛异常（GroupBy 安全分组），而是作为多条路径参与对比。
/// 流程：枚举 A → 完整枚举 B（元数据快扫）→ 逐条比对（重活：内容哈希都在这阶段，分母已知）→ 对账仅 A 有。
/// 先枚举完 B 再比对是刻意的：拿不到 B 总量就没法给出比对百分比，而枚举远快于比对，代价可忽略；
/// 比对期每确认一条差异仍立即经 entryProgress 上报（GUI 增量显示不受影响）。
/// 上报的条目是临时结论（同 GUID 更多成员到来时会被更新），以最终返回值为准。
/// </summary>
public static class ProjectComparer {
    public static async Task<ProjectDiffResult> DiffAsync(
        string projectRootA,
        string projectRootB,
        IProgress<DiffProgress>? progress = null,
        IProgress<ProjectDiffEntry>? entryProgress = null,
        CancellationToken ct = default) {
        progress?.Report(new DiffProgress(DiffPhase.EnumeratingA, 0, 0, 0));
        var metasA = await MetaScanner.ScanAsync(projectRootA, Adapt(DiffPhase.EnumeratingA, progress), ct).ConfigureAwait(false);
        return await Task.Run(() => Compare(projectRootA, metasA, projectRootB, progress, entryProgress, ct), ct)
            .ConfigureAwait(false);
    }

    /// <summary>把共享的 meta 扫描计数适配成 diff 阶段进度（枚举期 Total 未知保持 0）。</summary>
    static IProgress<ScanProgress>? Adapt(DiffPhase phase, IProgress<DiffProgress>? progress) =>
        progress is null ? null : new PhaseAdapter(phase, progress);

    sealed class PhaseAdapter(DiffPhase phase, IProgress<DiffProgress> target) : IProgress<ScanProgress> {
        public void Report(ScanProgress value) =>
            target.Report(new DiffProgress(phase, value.ProjectsFound, value.Total, 0));
    }

    static ProjectDiffResult Compare(
        string rootA,
        IReadOnlyList<MetaFileInfo> metasA,
        string rootB,
        IProgress<DiffProgress>? progress,
        IProgress<ProjectDiffEntry>? entryProgress,
        CancellationToken ct) {
        var byGuidA = metasA.GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var byGuidB = new Dictionary<string, List<MetaFileInfo>>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, ProjectDiffEntry>(StringComparer.OrdinalIgnoreCase);
        // A 侧文件会被同一 GUID 的多次到达反复比对，缓存哈希避免重复读盘
        var hashCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Emit(string guid, ProjectDiffEntry entry) {
            entries[guid] = entry;
            entryProgress?.Report(entry);
        }

        progress?.Report(new DiffProgress(DiffPhase.EnumeratingB, 0, 0, 0));
        var metasB = MetaScanner.ScanCore(rootB, onMeta: null, Adapt(DiffPhase.EnumeratingB, progress), ct);
        progress?.Report(new DiffProgress(DiffPhase.Comparing, 0, metasB.Count, 0));

        int compared = 0;
        foreach (var metaB in metasB) {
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
            }
            else {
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
                else {
                    // 路径与内容都一致：撤回早先基于不完整 B 侧成员集上报的临时差异（如 Moved），
                    // 否则过期条目会留到最终结果里（流式结论必须以最后一次比对为准）
                    entries.Remove(metaB.Guid);
                }
            }

            compared++;
            if (compared % 256 == 0)
                progress?.Report(new DiffProgress(DiffPhase.Comparing, compared, metasB.Count, entries.Count));
        }
        progress?.Report(new DiffProgress(DiffPhase.Comparing, compared, metasB.Count, entries.Count));

        progress?.Report(new DiffProgress(DiffPhase.Finalizing, compared, metasB.Count, entries.Count));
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
            var hashesA = groupA.Select(f => HashOf(f.Meta.AssetPath, hashCache, ct))
                .OrderBy(h => h, StringComparer.Ordinal).ToList();
            var hashesB = groupB.Select(f => HashOf(f.Meta.AssetPath, hashCache, ct))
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

    static string HashOf(string path, Dictionary<string, string> hashCache, CancellationToken ct) {
        if (!hashCache.TryGetValue(path, out var hash)) {
            hash = Filesystem.ComputeMd5(path, ct);
            hashCache[path] = hash;
        }
        return hash;
    }
}
