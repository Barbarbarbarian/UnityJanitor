using System.Security.Cryptography;

namespace UnityJanitor.Core.MetaScanning;

/// <summary>重复 GUID 组的整体状态。</summary>
public enum DuplicateGuidStatus {
    /// <summary>资源文件内容完全一致。</summary>
    Identical,
    /// <summary>资源文件内容存在差异。</summary>
    Different,
    /// <summary>有资源文件在磁盘上缺失（meta 残留）。</summary>
    MissingFile,
    /// <summary>重复的是文件夹。</summary>
    Folder,
}

/// <summary>重复组内单个资源的信息。</summary>
public sealed record GuidAssetInfo(
    string AssetPath,
    string MetaPath,
    bool IsFolder,
    bool Exists,
    long SizeBytes,
    string? ContentHash);

/// <summary>一组共享同一 GUID 的资源。</summary>
public sealed record DuplicateGuidGroup(
    string Guid,
    DuplicateGuidStatus Status,
    IReadOnlyList<GuidAssetInfo> Assets);

/// <summary>
/// 扫描 Unity 工程内被多个资源共享的 GUID 并按组分类。
/// 旧工具 MetaDuplicateGuidScanner 的重写版：同路径/解析失败等情况安全处理，不再抛异常中断。
/// </summary>
public static class GuidDuplicateScanner {
    public static async Task<IReadOnlyList<DuplicateGuidGroup>> ScanAsync(
        string projectRoot,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default) {
        var metas = await MetaScanner.ScanAsync(projectRoot, progress, ct).ConfigureAwait(false);
        return await Task.Run(() => Classify(metas, progress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<DuplicateGuidGroup> Classify(
        IReadOnlyList<MetaFileInfo> metas,
        IProgress<ScanProgress>? progress,
        CancellationToken ct) {
        // 按 GUID 分组用 GroupBy 而非 Dictionary.Add：GUID 重复正是要检测的对象，不能抛异常
        var duplicates = metas
            .GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);

        var results = new List<DuplicateGuidGroup>();
        int done = 0;
        foreach (var group in duplicates) {
            ct.ThrowIfCancellationRequested();
            done++;
            var assets = group
                .Select(m => BuildAssetInfo(m, ct))
                .OrderBy(a => a.AssetPath, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var status = ClassifyGroup(assets);
            progress?.Report(new ScanProgress($"正在校验内容（第 {done} 组）{group.Key}", results.Count));
            results.Add(new DuplicateGuidGroup(group.Key, status, assets));
        }

        // 危险/异常的组排前面，方便优先处理
        return results
            .OrderBy(r => r.Status switch {
                DuplicateGuidStatus.Different => 0,
                DuplicateGuidStatus.MissingFile => 1,
                DuplicateGuidStatus.Folder => 2,
                _ => 3,
            })
            .ThenBy(r => r.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static GuidAssetInfo BuildAssetInfo(MetaFileInfo meta, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        // meta 声明为文件但磁盘上是目录，按缺失处理（对应文件并不存在）
        bool exists = !meta.IsFolder ? File.Exists(meta.AssetPath) : Directory.Exists(meta.AssetPath);
        if (!exists || meta.IsFolder)
            return new GuidAssetInfo(meta.AssetPath, meta.MetaPath, meta.IsFolder, exists, 0, null);

        var file = new FileInfo(meta.AssetPath);
        return new GuidAssetInfo(meta.AssetPath, meta.MetaPath, false, true, file.Length, ComputeMd5(meta.AssetPath));
    }

    static DuplicateGuidStatus ClassifyGroup(IReadOnlyList<GuidAssetInfo> assets) {
        if (assets.All(a => a.IsFolder))
            return DuplicateGuidStatus.Folder;
        if (assets.Any(a => !a.Exists))
            return DuplicateGuidStatus.MissingFile;

        var first = assets[0];
        bool identical = assets.All(a =>
            a.SizeBytes == first.SizeBytes && a.ContentHash == first.ContentHash);
        return identical ? DuplicateGuidStatus.Identical : DuplicateGuidStatus.Different;
    }

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
