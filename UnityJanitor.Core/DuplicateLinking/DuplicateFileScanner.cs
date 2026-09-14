using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace UnityJanitor.Core.DuplicateLinking;

/// <summary>
/// 大小 → 哈希两阶段重复文件扫描：先按文件大小分组，只对大小相同的文件算 MD5，
/// 大小唯一的文件不哈希——这是性能差数量级的关键。
/// 取代旧工具 DupeToHardLink（其全量逐文件哈希无此优化）。
/// </summary>
public static class DuplicateFileScanner {
    public static async Task<DuplicateScanResult> ScanAsync(
        string root,
        DuplicateScanOptions? options = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"目录不存在: {root}");
        return await Task.Run(() => Scan(root, options ?? new DuplicateScanOptions(), progress, ct), ct)
            .ConfigureAwait(false);
    }

    static DuplicateScanResult Scan(
        string root,
        DuplicateScanOptions options,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        // ── 阶段一：只枚举路径与大小（元数据操作，不读内容）──
        var files = EnumerateFiles(root, options.ExcludedDirectories, progress, ct);

        // ── 阶段二：仅对大小相同的文件并行计算哈希 ──
        var toHash = files.GroupBy(f => f.Size)
            .Where(g => g.Count() > 1 && g.Key > 0) // 0 字节文件无可节省空间且链接无意义，不参与
            .SelectMany(g => g)
            .ToList();
        var hashByPath = new ConcurrentDictionary<string, string>();
        int done = 0;
        Parallel.ForEach(toHash, new ParallelOptions {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = ct,
        }, file => {
            hashByPath[file.Path] = ComputeMd5(file.Path);
            int doneNow = Interlocked.Increment(ref done);
            if (doneNow % 32 == 1 || doneNow == toHash.Count)
                progress?.Report(new ScanProgress($"正在计算哈希（{doneNow}/{toHash.Count}）", doneNow));
        });

        // 同尺寸桶内按哈希分组；键带 Size 防止理论上的跨尺寸 MD5 碰撞被混为一组
        var groups = files.GroupBy(f => f.Size)
            .Where(g => g.Count() > 1 && g.Key > 0)
            .SelectMany(g => g.GroupBy(f => hashByPath[f.Path], StringComparer.OrdinalIgnoreCase))
            .Where(g => g.Count() > 1)
            .Select(g =>
            {
                var members = g.ToList();
                return new DuplicateFileGroup(
                    g.Key,
                    members[0].Size,
                    members.Select(m => m.Path).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList());
            })
            .OrderByDescending(g => (long)(g.Paths.Count - 1) * g.FileSize)
            .ThenBy(g => g.Hash, StringComparer.OrdinalIgnoreCase)
            .ToList();

        long savable = groups.Sum(g => (long)(g.Paths.Count - 1) * g.FileSize);
        return new DuplicateScanResult(groups, files.Count, savable);
    }

    static List<(string Path, long Size)> EnumerateFiles(
        string root,
        IReadOnlyList<string> excludedDirectories,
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
                    files.Add((file.FullName, file.Length));
                }
                catch (IOException) { /* 枚举与取大小之间被删除/无权限，跳过 */ }
                catch (UnauthorizedAccessException) { }
            }
        }
        return files;
    }

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
