using System.Diagnostics;
using System.IO.Compression;

namespace UnityJanitor.Core.PatchPackaging;

/// <summary>
/// 打差分包：以旧目录为基线遍历新目录，「新增 + 内容有变」的文件按原相对路径压成 zip，
/// 解压覆盖到旧目录即完成增量更新。只读两个源目录，不删不改任何源文件。
/// 比无脑全量哈希快三级：大小不同直接判变（不读盘）；同大小先比 FileId（硬链接秒判），
/// 再双流首异即停。目录枚举跳过 junction/符号链接（与全工具口径一致，防循环）；
/// 枚举中途的 IO 错误不吞——错把该进包的文件判成一致，等于交付一个坏包。
/// </summary>
public static class PatchPacker {
    public static async Task<PatchAnalysis> AnalyzeAsync(
        string oldRoot,
        string newRoot,
        IProgress<PatchProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(oldRoot))
            throw new DirectoryNotFoundException($"目录不存在: {oldRoot}");
        if (!Directory.Exists(newRoot))
            throw new DirectoryNotFoundException($"目录不存在: {newRoot}");
        return await Task.Run(() => Analyze(oldRoot, newRoot, progress, ct), ct).ConfigureAwait(false);
    }

    public static async Task<PatchResult> PackAsync(
        PatchAnalysis analysis,
        PatchOptions options,
        IProgress<PatchProgress>? progress = null,
        CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(options.OutputZipPath) && string.IsNullOrWhiteSpace(options.OutputDirectory))
            throw new ArgumentException("必须指定 OutputZipPath 或 OutputDirectory 之一。");
        return await Task.Run(() => Pack(analysis, options, progress, ct), ct).ConfigureAwait(false);
    }

    /// <summary>分析 + 打包一步到位（CLI 用；GUI 走两段式，先给用户看清单再打包）。</summary>
    public static async Task<PatchResult> CreateAsync(
        string oldRoot,
        string newRoot,
        PatchOptions options,
        IProgress<PatchProgress>? progress = null,
        CancellationToken ct = default) {
        var analysis = await AnalyzeAsync(oldRoot, newRoot, progress, ct).ConfigureAwait(false);
        return await PackAsync(analysis, options, progress, ct).ConfigureAwait(false);
    }

    static PatchAnalysis Analyze(
        string oldRoot,
        string newRoot,
        IProgress<PatchProgress>? progress,
        CancellationToken ct) {
        var oldRootFull = Path.GetFullPath(oldRoot);
        var newRootFull = Path.GetFullPath(newRoot);

        var newFiles = EnumerateFiles(newRootFull, PatchPhase.EnumeratingNew, progress, ct);
        var oldSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, _, size) in EnumerateFiles(oldRootFull, PatchPhase.EnumeratingOld, progress, ct))
            oldSizes.TryAdd(rel, size); // 同名不同大小写理论上不该出现；出现了取首个，另一个按 Added/Changed 处理

        // 两棵树都枚举完才有分母；done 对每个新文件递增（identical 也算处理过），差异数单独给（踩坑 17）
        var newRels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = new List<PatchFileEntry>();
        int identical = 0;
        int done = 0;
        foreach (var (rel, abs, size) in newFiles) {
            ct.ThrowIfCancellationRequested();
            newRels.Add(rel);
            done++;
            if (!oldSizes.TryGetValue(rel, out var oldSize)) {
                changed.Add(new PatchFileEntry(rel, size, PatchFileStatus.Added));
            } else if (oldSize != size) {
                changed.Add(new PatchFileEntry(rel, size, PatchFileStatus.Changed)); // 大小不同必不同，免读盘
            } else if (SameContent(oldRootFull, rel, abs)) {
                identical++;
            } else {
                changed.Add(new PatchFileEntry(rel, size, PatchFileStatus.Changed));
            }
            if (done % 32 == 0 || done == newFiles.Count)
                progress?.Report(new PatchProgress(PatchPhase.Comparing, done, newFiles.Count, changed.Count));
        }

        var removed = oldSizes.Keys
            .Where(rel => !newRels.Contains(rel))
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToList();

        return new PatchAnalysis(
            oldRootFull, newRootFull,
            changed.OrderBy(c => c.RelativePath, StringComparer.Ordinal).ToList(),
            removed,
            newFiles.Count, identical);
    }

    /// <summary>同大小文件的判等：FileId 相同（互为硬链接）直接判同；否则双流比对（读失败按不同处理，宁可多进包）。</summary>
    static bool SameContent(string oldRootFull, string rel, string newAbsPath) {
        var oldAbsPath = Path.Combine(oldRootFull, rel);
        var idNew = Filesystem.TryGetFileId(newAbsPath);
        var idOld = Filesystem.TryGetFileId(oldAbsPath);
        if (idNew is not null && idNew == idOld)
            return true;
        try {
            return Filesystem.ContentsEqual(oldAbsPath, newAbsPath, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    /// <summary>收集目录树全部文件（相对路径 '/' 分隔 + 绝对路径 + 大小）。</summary>
    static List<(string Rel, string Abs, long Size)> EnumerateFiles(
        string root,
        PatchPhase phase,
        IProgress<PatchProgress>? progress,
        CancellationToken ct) {
        var files = new List<(string, string, long)>();
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Filesystem.SizeOptions)) {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            files.Add((rel, file.FullName, file.Length));
            if (files.Count % 512 == 0)
                progress?.Report(new PatchProgress(phase, files.Count, 0, 0));
        }
        progress?.Report(new PatchProgress(phase, files.Count, 0, 0));
        return files;
    }

    static PatchResult Pack(
        PatchAnalysis analysis,
        PatchOptions options,
        IProgress<PatchProgress>? progress,
        CancellationToken ct) {
        var stopwatch = Stopwatch.StartNew();
        if (analysis.Changed.Count == 0) {
            // 无差异是正常结果：不建包（与旧 PS1 行为一致），ArchivePath 留空
            return new PatchResult(analysis.OldRoot, analysis.NewRoot, null, [], analysis.RemovedFiles, [],
                analysis.NewFilesScanned, analysis.IdenticalCount, 0, 0, stopwatch.Elapsed);
        }

        var zipPath = ResolveOutputPath(options, analysis.NewRoot);
        var tmpPath = zipPath + ".tmp";
        // 先写 .tmp 再原子换名：覆盖模式下取消/失败不毁掉既有包，其余模式不留半成品 zip
        File.Delete(tmpPath);

        var packaged = new List<PatchFileEntry>(analysis.Changed.Count);
        var failures = new List<PatchFailure>();
        long totalBytes = analysis.Changed.Sum(c => c.SizeBytes);
        int filesDone = 0;
        long bytesDone = 0;
        try {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create)) {
                foreach (var entry in analysis.Changed) {
                    ct.ThrowIfCancellationRequested();
                    var absPath = Path.Combine(analysis.NewRoot, entry.RelativePath);
                    var zipEntry = zip.CreateEntry(
                        entry.RelativePath,
                        ZipHeuristics.ResolveLevel(absPath, options.SkipCompressedAssets, options.FastestCompression));
                    try {
                        using var source = File.OpenRead(absPath);
                        using var target = zipEntry.Open();
                        CopyStream(source, target, ct);
                        packaged.Add(entry);
                        bytesDone += entry.SizeBytes;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                        failures.Add(new PatchFailure(entry.RelativePath, ex.Message));
                        continue; // 单条失败不中断整批
                    }
                    filesDone++;
                    if (filesDone % 16 == 0 || filesDone == analysis.Changed.Count)
                        progress?.Report(new PatchProgress(
                            PatchPhase.Packing, filesDone, analysis.Changed.Count, filesDone, bytesDone, totalBytes, absPath));
                }
            }
            File.Move(tmpPath, zipPath, overwrite: true);
        }
        catch {
            TryDelete(tmpPath);
            throw;
        }

        stopwatch.Stop();
        return new PatchResult(
            analysis.OldRoot, analysis.NewRoot, zipPath, packaged, analysis.RemovedFiles, failures,
            analysis.NewFilesScanned, analysis.IdenticalCount,
            bytesDone, new FileInfo(zipPath).Length, stopwatch.Elapsed);
    }

    static string ResolveOutputPath(PatchOptions options, string newRoot) {
        if (!string.IsNullOrWhiteSpace(options.OutputZipPath)) {
            if (File.Exists(options.OutputZipPath) && !options.Overwrite)
                throw new InvalidOperationException($"输出文件已存在: {options.OutputZipPath}（开启 Overwrite 覆盖，或另选名称）。");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.OutputZipPath))!);
            return options.OutputZipPath;
        }
        Directory.CreateDirectory(options.OutputDirectory);
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(newRoot)));
        var baseName = $"{name}_patch_{DateTime.Now:yyyyMMdd_HHmm}";
        var path = Path.Combine(options.OutputDirectory, baseName + ".zip");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(options.OutputDirectory, $"{baseName}_{i}.zip");
        return path;
    }

    static void CopyStream(Stream source, Stream target, CancellationToken ct) {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0) {
            ct.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
        }
    }

    static void TryDelete(string path) {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
