namespace UnityJanitor.Core.MetaScanning;

/// <summary>一个 .meta 文件的解析结果。</summary>
public sealed record MetaFileInfo(string MetaPath, string AssetPath, string Guid, bool IsFolder);

/// <summary>
/// 共享的 .meta 扫描器：遍历 Unity 工程的 Assets 与 Packages 目录，
/// 解析每个 .meta 的 GUID 与 folderAsset 标记。GUID 重复扫描与工程对比都从这里取数据。
/// </summary>
public static class MetaScanner {
    public static async Task<IReadOnlyList<MetaFileInfo>> ScanAsync(
        string projectRoot,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(projectRoot))
            throw new DirectoryNotFoundException($"目录不存在: {projectRoot}");
        var assets = Path.Combine(projectRoot, "Assets");
        if (!Directory.Exists(assets))
            throw new ArgumentException($"不是 Unity 工程（缺少 Assets 目录）: {projectRoot}");
        return await Task.Run(() => ScanCore(projectRoot, onMeta: null, progress, ct), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 流式扫描：每个解析成功的 meta 立即经 onMeta 回调交付（此时返回值不聚合，避免双份内存）。
    /// GUID 重复扫描靠它实现"扫到第二个同 GUID 立即出组"；工程对比仍走 ScanAsync 拿全量列表。
    /// </summary>
    internal static List<MetaFileInfo> ScanCore(
        string projectRoot,
        Action<MetaFileInfo>? onMeta,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        var assets = Path.Combine(projectRoot, "Assets");
        if (!Directory.Exists(assets))
            throw new ArgumentException($"不是 Unity 工程（缺少 Assets 目录）: {projectRoot}");
        var results = new List<MetaFileInfo>();
        bool collect = onMeta == null;
        var roots = new List<string> { Path.Combine(projectRoot, "Assets") };
        var packages = Path.Combine(projectRoot, "Packages");
        if (Directory.Exists(packages))
            roots.Add(packages);

        int visited = 0;
        int parsed = 0;
        foreach (var root in roots) {
            var dirInfo = new DirectoryInfo(root);
            if (!dirInfo.Exists)
                continue;
            foreach (var metaPath in dirInfo.EnumerateFiles("*.meta", Filesystem.SizeOptions)) {
                ct.ThrowIfCancellationRequested();
                visited++;
                var info = ParseMetaFile(metaPath.FullName);
                if (info != null) {
                    parsed++;
                    if (collect)
                        results.Add(info);
                    onMeta?.Invoke(info);
                }
                // 计数用「已解析」而非 results.Count：流式模式（onMeta 回调）下 results 恒空，
                // 曾经导致流式消费者的进度恒为 0（CLI 的 guid/diff 进度归零事故）
                if (visited % 128 == 0)
                    progress?.Report(new ScanProgress($"已解析 {parsed} 个 meta，当前：{metaPath.FullName}", parsed));
            }
        }
        return results;
    }

    /// <summary>
    /// 解析单个 .meta；GUID 缺失或格式非法时返回 null（安全跳过，不抛异常）。
    /// 流式逐行 + 找齐即停：Unity 把 guid/folderAsset 写在文件头部，通常读两三行就能结束，
    /// 但字段顺序无格式承诺，找不到就自然读到底，行为与全文扫描一致，不会漏报。
    /// </summary>
    internal static MetaFileInfo? ParseMetaFile(string metaPath) {
        try {
            using var stream = new FileStream(metaPath, new FileStreamOptions {
                Options = FileOptions.SequentialScan,
            });
            using var reader = new StreamReader(stream);
            string? guid = null;
            bool isFolder = false;
            int linesSinceGuid = -1;
            while (reader.ReadLine() is { } line) {
                var span = line.AsSpan().TrimStart();
                if (guid is null) {
                    if (span.StartsWith("guid:", StringComparison.Ordinal)) {
                        var value = span["guid:".Length..].Trim();
                        // 合法 GUID 是 32 位十六进制；首个 guid 行非法则整个文件按无 GUID 跳过
                        if (IsValidGuid(value))
                            guid = value.ToString();
                        else
                            return null;
                        linesSinceGuid = 0;
                    }
                    else if (span.StartsWith("folderAsset:", StringComparison.Ordinal)) {
                        isFolder = span.EndsWith("yes", StringComparison.Ordinal);
                    }
                }
                else {
                    // guid 之后的小窗口内找 folderAsset（文件夹 meta 中它紧跟 guid 行）
                    linesSinceGuid++;
                    if (span.StartsWith("folderAsset:", StringComparison.Ordinal)) {
                        isFolder = span.EndsWith("yes", StringComparison.Ordinal);
                        break;
                    }
                    if (linesSinceGuid >= 16)
                        break;
                }
            }
            if (guid is null)
                return null;
            // 资源路径 = .meta 去掉扩展名
            var assetPath = metaPath.Substring(0, metaPath.Length - ".meta".Length);
            return new MetaFileInfo(metaPath, assetPath, guid, isFolder);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static bool IsValidGuid(ReadOnlySpan<char> value) {
        if (value.Length != 32)
            return false;
        foreach (var c in value)
            if (!Uri.IsHexDigit(c))
                return false;
        return true;
    }
}
