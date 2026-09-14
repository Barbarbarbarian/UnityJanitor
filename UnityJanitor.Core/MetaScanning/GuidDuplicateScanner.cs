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

/// <summary>重复组内单个资源的信息。ContentHash 仅在做过内容校验时填充（大小不一致即判 Different，无需哈希）。</summary>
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
/// 分类内联在扫描过程中：某 GUID 的第二个 meta 一解析到就建组上报（第 3 个及更多成员到来时整组更新再上报），
/// 不必等全工程扫完——这才是对 UI 真正的增量。
/// </summary>
public static class GuidDuplicateScanner {
    public static async Task<IReadOnlyList<DuplicateGuidGroup>> ScanAsync(
        string projectRoot,
        IProgress<ScanProgress>? progress = null,
        IProgress<DuplicateGuidGroup>? groupProgress = null,
        CancellationToken ct = default) {
        if (!Directory.Exists(projectRoot))
            throw new DirectoryNotFoundException($"目录不存在: {projectRoot}");
        return await Task.Run(() => ScanStreaming(projectRoot, progress, groupProgress, ct), ct).ConfigureAwait(false);
    }

    static IReadOnlyList<DuplicateGuidGroup> ScanStreaming(
        string projectRoot,
        IProgress<ScanProgress>? progress,
        IProgress<DuplicateGuidGroup>? groupProgress,
        CancellationToken ct) {
        var byGuid = new Dictionary<string, List<MetaFileInfo>>(StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, DuplicateGuidGroup>(StringComparer.OrdinalIgnoreCase);

        MetaScanner.ScanCore(projectRoot, meta => {
            if (!byGuid.TryGetValue(meta.Guid, out var list)) {
                byGuid[meta.Guid] = [meta];
                return;
            }
            list.Add(meta);
            // 第二个成员到来即建组；之后每多一个成员整组重算再上报
            var group = BuildGroup(meta.Guid, list, ct);
            groups[meta.Guid] = group;
            groupProgress?.Report(group);
        }, progress, ct);

        // 危险/异常的组排前面，方便优先处理
        return groups.Values
            .OrderBy(r => r.Status switch {
                DuplicateGuidStatus.Different => 0,
                DuplicateGuidStatus.MissingFile => 1,
                DuplicateGuidStatus.Folder => 2,
                _ => 3,
            })
            .ThenBy(r => r.Guid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static DuplicateGuidGroup BuildGroup(string guid, List<MetaFileInfo> metas, CancellationToken ct) {
        var assets = metas
            .Select(BuildAssetInfo)
            .OrderBy(a => a.AssetPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new DuplicateGuidGroup(guid, ClassifyGroup(assets, ct), assets);
    }

    static GuidAssetInfo BuildAssetInfo(MetaFileInfo meta) {
        // meta 声明为文件但磁盘上是目录，按缺失处理（对应文件并不存在）
        bool exists = !meta.IsFolder ? File.Exists(meta.AssetPath) : Directory.Exists(meta.AssetPath);
        long size = exists && !meta.IsFolder ? new FileInfo(meta.AssetPath).Length : 0;
        return new GuidAssetInfo(meta.AssetPath, meta.MetaPath, meta.IsFolder, exists, size, null);
    }

    static DuplicateGuidStatus ClassifyGroup(List<GuidAssetInfo> assets, CancellationToken ct) {
        if (assets.All(a => a.IsFolder))
            return DuplicateGuidStatus.Folder;
        if (assets.Any(a => !a.Exists))
            return DuplicateGuidStatus.MissingFile;

        // 大小不全相等必然内容不同，免去整组哈希
        long size = assets[0].SizeBytes;
        if (assets.Any(a => a.SizeBytes != size))
            return DuplicateGuidStatus.Different;

        // 大小全部相等才逐个哈希确认
        for (int i = 0; i < assets.Count; i++) {
            ct.ThrowIfCancellationRequested();
            assets[i] = assets[i] with { ContentHash = ComputeMd5(assets[i].AssetPath) };
        }
        var first = assets[0].ContentHash;
        return assets.All(a => a.ContentHash == first)
            ? DuplicateGuidStatus.Identical
            : DuplicateGuidStatus.Different;
    }

    static string ComputeMd5(string path) {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream));
    }
}
