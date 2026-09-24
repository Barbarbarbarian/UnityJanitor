using System.Collections.Concurrent;

namespace UnityJanitor.Core.DuplicateLinking;

/// <summary>
/// 大小 → 哈希两阶段重复文件扫描：先按文件大小分组，只对大小相同的文件算 MD5，
/// 大小唯一的文件不哈希——这是性能差数量级的关键。
/// 哈希阶段每确认一组（同一哈希集齐第二个文件）立即经 groupProgress 上报供 UI 增量显示，
/// 之后更多成员到来时整组更新再上报；最终以返回值为准。
/// 取代旧工具 DupeToHardLink（其全量逐文件哈希无此优化）。
/// </summary>
public static class DuplicateFileScanner {
    public static async Task<DuplicateScanResult> ScanAsync(
        string root,
        DuplicateScanOptions? options = null,
        IProgress<ScanProgress>? progress = null,
        IProgress<DuplicateFileGroup>? groupProgress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"目录不存在: {root}");
        return await Task.Run(() => Scan(root, options ?? new DuplicateScanOptions(), progress, groupProgress, ct), ct)
            .ConfigureAwait(false);
    }

    static DuplicateScanResult Scan(
        string root,
        DuplicateScanOptions options,
        IProgress<ScanProgress>? progress,
        IProgress<DuplicateFileGroup>? groupProgress,
        CancellationToken ct) {
        // ── 阶段一：只枚举路径与大小（元数据操作，不读内容）──
        var files = EnumerateFiles(root, options.ExcludedDirectories, options.MinSizeBytes, progress, ct);

        // ── 阶段二：仅对大小相同的文件并行计算哈希；桶按大小降序，最有价值的组最早发现 ──
        var buckets = files.GroupBy(f => f.Size)
            .Where(g => g.Count() > 1 && g.Key > 0) // 0 字节文件无可节省空间且链接无意义，不参与
            .OrderByDescending(g => g.Key)
            .ToList();
        var toHash = buckets.SelectMany(g => g).ToList();
        // 哈希是全流程最重的阶段，总量此刻已知——先报一次分母，观看者才能估计剩余时间
        if (toHash.Count > 0)
            progress?.Report(new ScanProgress($"待哈希 {toHash.Count} 个文件", 0, toHash.Count));
        var hashByPath = new ConcurrentDictionary<string, string>();
        var membersByHash = new ConcurrentDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        // FileId 查询结果按路径缓存：组更新会反复重算成员身份，避免对同一路径重复打开句柄
        var idCache = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        int done = 0;

        // 统一组身份：按 FileId 判定哪些成员已经与保留文件是同一份数据（非 NTFS 等场景 FileId 未知，按各自独立处理）
        DuplicateFileGroup Enrich(string hash, long size, List<string> members) {
            var sorted = members.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            var keeperId = idCache.GetOrAdd(sorted[0], Filesystem.TryGetFileId);
            int linked = 0;
            if (keeperId != null) {
                foreach (var path in sorted.Skip(1)) {
                    if (keeperId.Equals(idCache.GetOrAdd(path, Filesystem.TryGetFileId), StringComparison.Ordinal))
                        linked++;
                }
            }
            return new DuplicateFileGroup(hash, size, sorted, linked);
        }

        foreach (var bucket in buckets) {
            Parallel.ForEach(bucket, new ParallelOptions {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = ct,
            }, file => {
                var hash = Filesystem.ComputeMd5(file.Path, ct);
                hashByPath[file.Path] = hash;
                var members = membersByHash.GetOrAdd(hash, _ => new List<string>());
                List<string> current;
                lock (members) {
                    members.Add(file.Path);
                    current = members.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                }
                // 同一哈希集齐第二个文件即成组上报；后续成员到来整组更新再上报
                if (current.Count >= 2)
                    groupProgress?.Report(Enrich(hash, bucket.Key, current));
                int doneNow = Interlocked.Increment(ref done);
                if (doneNow % 32 == 1 || doneNow == toHash.Count)
                    progress?.Report(new ScanProgress($"正在计算哈希（{doneNow}/{toHash.Count}）", doneNow, toHash.Count));
            });
        }

        // 最终结果（成员集合与上报一致，统一按真实可节省字节排序：已是硬链接的成员不计入）
        var groups = buckets
            .SelectMany(g => g.GroupBy(f => hashByPath[f.Path], StringComparer.OrdinalIgnoreCase))
            .Where(g => g.Count() > 1)
            .Select(g => Enrich(g.Key, g.First().Size, g.Select(m => m.Path).ToList()))
            .OrderByDescending(g => g.SavableBytes)
            .ThenBy(g => g.Hash, StringComparer.OrdinalIgnoreCase)
            .ToList();

        long savable = groups.Sum(g => g.SavableBytes);
        int alreadyLinked = groups.Sum(g => g.AlreadyLinkedCount);
        return new DuplicateScanResult(groups, files.Count, savable, alreadyLinked);
    }

    static List<(string Path, long Size)> EnumerateFiles(
        string root,
        IReadOnlyList<string> excludedDirectories,
        long minSizeBytes,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        var excluded = new HashSet<string>(excludedDirectories, StringComparer.OrdinalIgnoreCase);
        var files = new List<(string Path, long Size)>();
        var stack = new Stack<string>();
        stack.Push(root);
        int visited = 0;

        while (stack.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            visited++;
            if (visited % 32 == 0)
                progress?.Report(new ScanProgress($"已枚举 {files.Count} 个文件，当前：{dir}", files.Count));

            foreach (var sub in Directory.EnumerateDirectories(dir, "*", Filesystem.TraverseOptions)) {
                // 目录名匹配即整棵剪枝（任意深度）
                if (!excluded.Contains(Path.GetFileName(sub)))
                    stack.Push(sub);
            }
            // 必须用非递归枚举：目录排除靠栈手动剪枝，递归枚举会绕过排除并造成文件重复计数
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", Filesystem.TraverseOptions)) {
                try {
                    if (file.Length < minSizeBytes)
                        continue;
                    files.Add((file.FullName, file.Length));
                }
                catch (IOException) { /* 枚举与取大小之间被删除/无权限，跳过 */ }
                catch (UnauthorizedAccessException) { }
            }
        }
        return files;
    }
}
