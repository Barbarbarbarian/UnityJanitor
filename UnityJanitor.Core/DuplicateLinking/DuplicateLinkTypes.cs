namespace UnityJanitor.Core.DuplicateLinking;

/// <summary>一组内容完全相同的文件（MD5 一致、大小一致）。</summary>
public sealed record DuplicateFileGroup(string Hash, long FileSize, IReadOnlyList<string> Paths);

public sealed record DuplicateScanResult(
    IReadOnlyList<DuplicateFileGroup> Groups,
    int FilesScanned,
    long SavableBytes);

public sealed class DuplicateScanOptions {
    /// <summary>
    /// 默认排除的目录名。.svn 尤其重要：把版本库内文件硬链出去，
    /// SVN 更新一个副本会连带改掉所有链接副本。
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultExcludedDirectories =
        [".svn", ".git", "Library", "Temp", "obj", "bin", "Logs", "UserSettings"];

    public IReadOnlyList<string> ExcludedDirectories { get; init; } = DefaultExcludedDirectories;
}

/// <summary>单个文件的硬链接替换结果（保留文件不动，其余文件替换为指向保留文件的硬链接）。</summary>
public sealed record HardLinkResult(string FilePath, string KeeperPath, bool Success, long FreedBytes, string? Error);
