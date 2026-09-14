namespace UnityJanitor.Core.LibraryCleaning;

/// <summary>
/// 扫描目录树中的 Unity 工程（Library 及可选缓存目录）并提供删除。
/// 取代原 Remove-UnityLibraries.ps1。
/// </summary>
public static class LibraryCleaner {
    // 跳过 ReparsePoint（junction/symlink）以避免遍历循环；显式替换默认值以包含隐藏/系统目录
    static readonly EnumerationOptions TraverseOptions = new() {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
    };
    static readonly EnumerationOptions SizeOptions = new() {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
    };

    public static async Task<IReadOnlyList<ProjectCleanEntry>> ScanAsync(
        string root,
        LibraryCleanOptions options,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"目录不存在: {root}");
        return await Task.Run(() => Scan(root, options, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<ProjectCleanEntry> Scan(
        string root,
        LibraryCleanOptions options,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        var results = new List<ProjectCleanEntry>();
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0) {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();
            visited++;
            if (visited % 64 == 0)
                progress?.Report(new ScanProgress($"正在扫描 {dir}", results.Count));

            var libraryPath = Path.Combine(dir, "Library");
            if (Directory.Exists(libraryPath) && IsUnityProject(dir)) {
                progress?.Report(new ScanProgress($"正在统计大小 {dir}", results.Count + 1));
                results.Add(Analyze(dir, libraryPath, options, ct));
                // 检测到工程后不再深入其子目录：嵌套 Unity 工程极罕见，跳过可避免遍历 Assets
                continue;
            }

            if (depth >= options.Depth)
                continue;
            try {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", TraverseOptions))
                    queue.Enqueue((sub, depth + 1));
            }
            catch (IOException) { /* 无权限或已移除，忽略 */ }
            catch (UnauthorizedAccessException) { }
        }

        return results;
    }

    internal static bool IsUnityProject(string dir) {
        if (!Directory.Exists(Path.Combine(dir, "Assets")))
            return false;
        return Directory.Exists(Path.Combine(dir, "Packages"))
            || Directory.Exists(Path.Combine(dir, "ProjectSettings"));
    }

    static ProjectCleanEntry Analyze(string projectPath, string libraryPath, LibraryCleanOptions options, CancellationToken ct) {
        long librarySize = GetDirectorySize(libraryPath);
        var extras = new List<ExtraFolderInfo>(4);
        foreach (var kind in options.EnabledExtras) {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(projectPath, LibraryCleanOptions.GetFolderName(kind));
            if (!Directory.Exists(path))
                continue;
            long size = GetDirectorySize(path);
            if (size <= 0)
                continue;
            extras.Add(new ExtraFolderInfo(kind, path, size));
        }

        long total = librarySize + extras.Sum(e => e.SizeBytes);
        DateTime lastWrite;
        try {
            lastWrite = Directory.GetLastWriteTime(projectPath);
        }
        catch {
            lastWrite = DateTime.MinValue;
        }
        return new ProjectCleanEntry(projectPath, libraryPath, librarySize, extras, total, lastWrite);
    }

    static long GetDirectorySize(string path) {
        long total = 0;
        var dirInfo = new DirectoryInfo(path);
        foreach (var file in dirInfo.EnumerateFiles("*", SizeOptions))
            total += file.Length;
        return total;
    }

    public static async Task<IReadOnlyList<EntryDeleteResult>> DeleteAsync(
        IReadOnlyList<ProjectCleanEntry> entries,
        bool sendToRecycleBin,
        IProgress<DeleteProgress>? progress = null,
        CancellationToken ct = default) {
        return await Task.Run(() => Delete(entries, sendToRecycleBin, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<EntryDeleteResult> Delete(
        IReadOnlyList<ProjectCleanEntry> entries,
        bool sendToRecycleBin,
        IProgress<DeleteProgress>? progress,
        CancellationToken ct) {
        var results = new List<EntryDeleteResult>(entries.Count);
        for (int index = 0; index < entries.Count; index++) {
            ct.ThrowIfCancellationRequested();
            var entry = entries[index];
            progress?.Report(new DeleteProgress(index, entries.Count, entry.ProjectPath));
            long freed = 0;
            try {
                var targets = new List<(string Path, long Size)> { (entry.LibraryPath, entry.LibrarySizeBytes) };
                targets.AddRange(entry.ExtraFolders.Select(f => (f.Path, f.SizeBytes)));
                foreach (var (path, size) in targets) {
                    if (!Directory.Exists(path))
                        continue;
                    DeleteDirectory(path, sendToRecycleBin);
                    freed += size;
                }
                results.Add(new EntryDeleteResult(entry.ProjectPath, true, freed, null));
            }
            catch (Exception ex) {
                results.Add(new EntryDeleteResult(entry.ProjectPath, false, freed, ex.Message));
            }
        }
        return results;
    }

    static void DeleteDirectory(string path, bool sendToRecycleBin) {
        if (sendToRecycleBin)
            RecycleDirectory(path);
        else
            Directory.Delete(path, recursive: true);
    }

    static void RecycleDirectory(string path) {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("移入回收站仅支持 Windows。");
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
    }
}
