using System.IO.Compression;

namespace UnityJanitor.Core.Archiving;

/// <summary>
/// Unity 工程归档压缩：扫描目录树中的工程（复用 Library 清理的工程判定），
/// 按排除清单过滤后压成 zip。归档只读源不删源；junction/符号链接在包内物化为真实内容
/// （遍历用跟随模式并做循环防护），满足"拷给别人能直接用"的迁移语义。
/// </summary>
public static class ProjectArchiver {
    // 跟随 reparse point 的枚举选项（归档专用；其余模块一律跳过链接）
    static readonly EnumerationOptions FollowOptions = new() {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
    };

    public static async Task<IReadOnlyList<string>> ScanProjectsAsync(
        string root,
        int depth,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"目录不存在: {root}");
        return await Task.Run(() => ScanProjects(root, depth, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<string> ScanProjects(string root, int depth, IProgress<ScanProgress>? progress, CancellationToken ct) {
        var results = new List<string>();
        var queue = new Queue<(string Dir, int CurDepth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var (dir, curDepth) = queue.Dequeue();
            visited++;
            if (visited % 64 == 0)
                progress?.Report(new ScanProgress($"正在扫描 {dir}", results.Count));

            if (Directory.Exists(Path.Combine(dir, "Library")) && ProjectMarkers.IsUnityProject(dir)) {
                results.Add(dir);
                continue; // 工程子树不再深入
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

    public static async Task<IReadOnlyList<ArchiveResult>> ArchiveAsync(
        IReadOnlyList<string> projectRoots,
        string scanRoot,
        ArchiveOptions options,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(options.OutputDirectory))
            throw new ArgumentException("输出目录不能为空。");
        if (projectRoots.Count == 0)
            return [];
        return await Task.Run(() => options.SingleArchive
            ? ArchiveSingle(projectRoots, scanRoot, options, progress, ct)
            : ArchiveEach(projectRoots, options, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<ArchiveResult> ArchiveEach(
        IReadOnlyList<string> projectRoots,
        ArchiveOptions options,
        IProgress<ArchiveProgress>? progress,
        CancellationToken ct) {
        var results = new List<ArchiveResult>(projectRoots.Count);
        foreach (var project in projectRoots) {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project));
            var zipPath = NewArchivePath(options.OutputDirectory, name);
            var files = CollectFiles(project, options, ct)
                .Select(f => (Entry: $"{name}/{f.Rel}", f.Abs))
                .ToList();
            results.Add(WriteArchive(zipPath, files, options, progress, ct));
        }
        return results;
    }

    static IReadOnlyList<ArchiveResult> ArchiveSingle(
        IReadOnlyList<string> projectRoots,
        string scanRoot,
        ArchiveOptions options,
        IProgress<ArchiveProgress>? progress,
        CancellationToken ct) {
        var entries = new List<(string Entry, string Abs)>();
        foreach (var project in projectRoots) {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project));
            foreach (var f in CollectFiles(project, options, ct))
                entries.Add(($"{name}/{f.Rel}", f.Abs));
        }
        // 单包模式：不属于任何工程的杂项按原相对路径保留（排除清单同样生效）
        entries.AddRange(CollectMiscFiles(scanRoot, projectRoots, options, ct));

        var zipName = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(scanRoot)));
        var zipPath = NewArchivePath(options.OutputDirectory, zipName);
        return [WriteArchive(zipPath, entries, options, progress, ct)];
    }

    static ArchiveResult WriteArchive(
        string zipPath,
        IReadOnlyList<(string Entry, string Abs)> files,
        ArchiveOptions options,
        IProgress<ArchiveProgress>? progress,
        CancellationToken ct) {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Directory.CreateDirectory(options.OutputDirectory);
        long totalBytes = 0;
        foreach (var (_, path) in files) {
            try { totalBytes += new FileInfo(path).Length; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        int filesDone = 0;
        long bytesDone = 0;
        var skipped = new List<string>();
        using (var fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create)) {
            foreach (var (entryName, path) in files) {
                ct.ThrowIfCancellationRequested();
                // 先开源流再建 zip 条目：打不开的文件直接进 SkippedFiles，不留空条目
                // （ZipArchive Create 模式删不掉已建条目，先建后开会把空壳留在包里冒充文件）
                FileStream source;
                try {
                    // OpenRead 对符号链接自动解析到目标内容——链接就此物化进包
                    source = File.OpenRead(path);
                }
                catch (IOException) { skipped.Add(entryName); continue; }
                catch (UnauthorizedAccessException) { skipped.Add(entryName); continue; }

                var entry = zip.CreateEntry(entryName.Replace('\\', '/'), ResolveLevel(path, options));
                try {
                    using (source)
                    using (var target = entry.Open()) {
                        Filesystem.CopyStream(source, target, ct);
                    }
                }
                catch (IOException) { skipped.Add(entryName); continue; } // 拷贝中途失败：条目残缺但已上报
                catch (UnauthorizedAccessException) { skipped.Add(entryName); continue; }
                filesDone++;
                try { bytesDone += new FileInfo(path).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (filesDone % 16 == 0 || filesDone == files.Count)
                    progress?.Report(new ArchiveProgress(filesDone, files.Count, bytesDone, totalBytes, path));
            }
        }
        stopwatch.Stop();
        return new ArchiveResult(zipPath, filesDone, totalBytes, new FileInfo(zipPath).Length, stopwatch.Elapsed, skipped);
    }

    static CompressionLevel ResolveLevel(string path, ArchiveOptions options) =>
        ZipHeuristics.ResolveLevel(path, options.SkipCompressedAssets, options.FastestCompression);

    /// <summary>
    /// 收集一个根下的全部归档文件（zip 内相对路径 + 绝对路径）。跟随 reparse point（物化链接），
    /// 以「解析链接后的真实路径」做已访问去重——链接指回祖先时第二轮命中即跳过，杜绝循环遍历。
    /// </summary>
    static List<(string Rel, string Abs)> CollectFiles(
        string root,
        ArchiveOptions options,
        CancellationToken ct) {
        var excludes = new HashSet<string>(options.Excludes, StringComparer.OrdinalIgnoreCase);
        var files = new List<(string Rel, string Abs)>();
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<(string Dir, string Prefix)>();
        stack.Push((root, ""));

        while (stack.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var (dir, prefix) = stack.Pop();
            var actual = ResolveActualPath(dir);
            if (!seenDirs.Add(actual))
                continue;

            try {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", FollowOptions)) {
                    var name = Path.GetFileName(sub);
                    if (excludes.Contains(name))
                        continue; // 目录名命中排除清单：整棵剪枝
                    stack.Push((sub, prefix.Length == 0 ? name : $"{prefix}/{name}"));
                }
                foreach (var file in Directory.EnumerateFiles(dir, "*", FollowOptions)) {
                    if (excludes.Contains(Path.GetFileName(file)))
                        continue;
                    var fileName = Path.GetFileName(file);
                    files.Add((prefix.Length == 0 ? fileName : $"{prefix}/{fileName}", file));
                }
            }
            catch (IOException) { /* 无权限或已移除，忽略 */ }
            catch (UnauthorizedAccessException) { }
        }
        return files;
    }

    /// <summary>收集不属于任何工程的杂项文件（单包模式），返回 (zip 内相对前缀, 文件绝对路径)。</summary>
    static List<(string Rel, string Path)> CollectMiscFiles(
        string scanRoot,
        IReadOnlyList<string> projectRoots,
        ArchiveOptions options,
        CancellationToken ct) {
        var excludes = new HashSet<string>(options.Excludes, StringComparer.OrdinalIgnoreCase);
        var projectSet = projectRoots
            .Select(p => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scanRootFull = Path.GetFullPath(scanRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var results = new List<(string, string)>();
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(scanRoot);

        while (stack.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            var actual = ResolveActualPath(dir);
            if (!seenDirs.Add(actual))
                continue;

            try {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", FollowOptions)) {
                    var full = Path.GetFullPath(sub);
                    if (projectSet.Contains(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
                        || projectSet.Any(full.TrimEnd(Path.DirectorySeparatorChar).StartsWith))
                        continue; // 工程子树由工程自己的归档负责
                    if (excludes.Contains(Path.GetFileName(sub)))
                        continue;
                    stack.Push(sub);
                }
                foreach (var file in Directory.EnumerateFiles(dir, "*", FollowOptions)) {
                    if (excludes.Contains(Path.GetFileName(file)))
                        continue;
                    var fileName = Path.GetFileName(file);
                    var relDir = Path.GetRelativePath(scanRootFull, file)[..^fileName.Length]
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Replace('\\', '/');
                    results.Add((relDir.Length == 0 ? fileName : $"{relDir}/{fileName}", file));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return results;
    }

    static string ResolveActualPath(string dir) {
        try {
            // 解析 junction/symlink 的最终目标；普通目录返回自身
            var target = Directory.ResolveLinkTarget(dir, returnFinalTarget: true);
            return Path.GetFullPath(target?.FullName ?? dir);
        }
        catch (IOException) { return Path.GetFullPath(dir); }
        catch (UnauthorizedAccessException) { return Path.GetFullPath(dir); }
    }

    /// <summary>输出文件名带时间戳避免覆盖；同分钟内重复时追加序号。</summary>
    static string NewArchivePath(string outputDirectory, string name) {
        Directory.CreateDirectory(outputDirectory);
        var baseName = $"{name}_{DateTime.Now:yyyyMMdd_HHmm}";
        var path = Path.Combine(outputDirectory, baseName + ".zip");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(outputDirectory, $"{baseName}_{i}.zip");
        return path;
    }
}
