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
        return await Task.Run(() => Scan(projectRoot, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<MetaFileInfo> Scan(string projectRoot, IProgress<ScanProgress>? progress, CancellationToken ct) {
        var results = new List<MetaFileInfo>();
        var roots = new List<string> { Path.Combine(projectRoot, "Assets") };
        var packages = Path.Combine(projectRoot, "Packages");
        if (Directory.Exists(packages))
            roots.Add(packages);

        int visited = 0;
        foreach (var root in roots) {
            var dirInfo = new DirectoryInfo(root);
            if (!dirInfo.Exists)
                continue;
            foreach (var metaPath in dirInfo.EnumerateFiles("*.meta", Filesystem.SizeOptions)) {
                ct.ThrowIfCancellationRequested();
                visited++;
                if (visited % 128 == 0)
                    progress?.Report(new ScanProgress($"正在解析 {metaPath.FullName}", results.Count));

                var info = ParseMetaFile(metaPath.FullName);
                if (info != null)
                    results.Add(info);
            }
        }
        return results;
    }

    /// <summary>解析单个 .meta；GUID 缺失或格式非法时返回 null（安全跳过，不抛异常）。</summary>
    internal static MetaFileInfo? ParseMetaFile(string metaPath) {
        string[] lines;
        try {
            lines = File.ReadAllLines(metaPath);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        var guid = ExtractGuid(lines);
        if (guid == null)
            return null;

        // 资源路径 = .meta 去掉扩展名
        var assetPath = metaPath.Substring(0, metaPath.Length - ".meta".Length);
        return new MetaFileInfo(metaPath, assetPath, guid, IsFolderMeta(lines));
    }

    internal static string? ExtractGuid(string[] lines) {
        foreach (var line in lines) {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("guid:", StringComparison.Ordinal))
                continue;
            var value = trimmed["guid:".Length..].Trim();
            // 合法 GUID 是 32 位十六进制；解析失败安全返回 null 而不是把脏值带进结果
            if (value.Length == 32 && value.All(c => Uri.IsHexDigit(c)))
                return value;
            return null;
        }
        return null;
    }

    internal static bool IsFolderMeta(string[] lines) {
        foreach (var line in lines) {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("folderAsset:", StringComparison.Ordinal))
                return trimmed.EndsWith("yes", StringComparison.Ordinal);
        }
        return false;
    }
}
