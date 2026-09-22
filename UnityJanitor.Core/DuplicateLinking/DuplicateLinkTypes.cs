namespace UnityJanitor.Core.DuplicateLinking;

/// <summary>
/// 一组内容完全相同的文件（MD5 一致、大小一致）。
/// AlreadyLinkedCount 为除保留文件外、经 FileId 判定已经与保留文件同数据的成员数——它们无需再链接，
/// 组内真正可节省的字节 = (路径数 − AlreadyLinkedCount − 1) × 文件大小。
/// </summary>
public sealed record DuplicateFileGroup(string Hash, long FileSize, IReadOnlyList<string> Paths, int AlreadyLinkedCount = 0) {
    /// <summary>排除已是硬链接成员后的真实可节省字节。</summary>
    public long SavableBytes => ((long)Paths.Count - AlreadyLinkedCount - 1) * FileSize;
}

public sealed record DuplicateScanResult(
    IReadOnlyList<DuplicateFileGroup> Groups,
    int FilesScanned,
    long SavableBytes,
    int AlreadyLinkedFiles = 0);

public sealed class DuplicateScanOptions {
    /// <summary>
    /// 默认排除的目录名。.svn 尤其重要：把版本库内文件硬链出去，
    /// SVN 更新一个副本会连带改掉所有链接副本。
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultExcludedDirectories =
        [".svn", ".git", "Library", "Temp", "obj", "bin", "Logs", "UserSettings"];

    public IReadOnlyList<string> ExcludedDirectories { get; init; } = DefaultExcludedDirectories;

    /// <summary>小于该字节数的文件不参与扫描（默认 0 = 不过滤）。整盘扫描时用它做负担闸门，跳过海量小文件。</summary>
    public long MinSizeBytes { get; init; }
}

/// <summary>单个文件的硬链接替换结果。AlreadyLinked 为 true 表示执行前已互为硬链接（零释放的空操作）。</summary>
public sealed record HardLinkResult(string FilePath, string KeeperPath, bool Success, long FreedBytes, string? Error, bool AlreadyLinked = false);
