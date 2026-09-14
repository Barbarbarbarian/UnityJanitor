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
        // 两工程扫描互不依赖，重叠执行（任务内部各自 Task.Run）
        var taskA = MetaScanner.ScanAsync(projectRootA, progress, ct);
        var taskB = MetaScanner.ScanAsync(projectRootB, progress, ct);
        await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
        return await Task.Run(() => Compare(projectRootA, taskA.Result, projectRootB, taskB.Result, progress, ct), ct)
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
        var entries = new ProjectDiffEntry?[allGuids.Count];
        int identical = 0;
        int done = 0;

        // 各 GUID 的对比互不依赖，按核数有界并行；哈希在桶比较内部按需进行
        Parallel.For(0, allGuids.Count, new ParallelOptions {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = ct,
        }, i => {
            var guid = allGuids[i];
            var listA = byGuidA.GetValueOrDefault(guid);
            var listB = byGuidB.GetValueOrDefault(guid);
            if (listB == null) {
                entries[i] = new ProjectDiffEntry(ProjectDiffStatus.OnlyInA, guid,
                    RelativePaths(rootA, listA!), [], null, TotalSize(listA!), 0);
            }
            else if (listA == null) {
                entries[i] = new ProjectDiffEntry(ProjectDiffStatus.OnlyInB, guid,
                    [], RelativePaths(rootB, listB), null, 0, TotalSize(listB));
            }
            else {
                var relA = RelativePaths(rootA, listA);
                var relB = RelativePaths(rootB, listB);
                bool samePaths = relA.SequenceEqual(relB, StringComparer.OrdinalIgnoreCase);
                bool contentEqual = ContentSetsEqual(listA, listB, ct);

                if (!samePaths) {
                    entries[i] = new ProjectDiffEntry(ProjectDiffStatus.Moved, guid, relA, relB,
                        contentEqual, TotalSize(listA), TotalSize(listB));
                }
                else if (!contentEqual) {
                    entries[i] = new ProjectDiffEntry(ProjectDiffStatus.Changed, guid, relA, relB,
                        false, TotalSize(listA), TotalSize(listB));
                }
                else {
                    Interlocked.Increment(ref identical);
                }
            }
            // done 只用于进度展示
            int doneNow = Interlocked.Increment(ref done);
            if (doneNow % 32 == 1 || doneNow == allGuids.Count)
                progress?.Report(new ScanProgress($"正在对比内容（{doneNow}/{allGuids.Count}）", doneNow));
        });
        ct.ThrowIfCancellationRequested();

        // 需要处理/关注的差异排前面
        var sorted = entries
            .OfType<ProjectDiffEntry>()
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
    /// 先按 (IsFolder, Exists, Size) 分桶：桶计数不同直接不等，免去整文件哈希；
    /// 只有大小相等、必须比内容的文件桶才逐个计算 MD5。
    /// </summary>
    static bool ContentSetsEqual(
        IReadOnlyList<MetaFileInfo> listA,
        IReadOnlyList<MetaFileInfo> listB,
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
            var hashesA = groupA.Select(f => ComputeMd5(f.Meta.AssetPath))
                .OrderBy(h => h, StringComparer.Ordinal).ToList();
            var hashesB = groupB.Select(f => ComputeMd5(f.Meta.AssetPath))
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

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
