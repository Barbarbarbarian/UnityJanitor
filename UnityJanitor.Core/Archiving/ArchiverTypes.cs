namespace UnityJanitor.Core.Archiving;

/// <summary>归档参数。排除清单为目录名/文件名混合（不含路径与通配符），对工程内外统一生效。</summary>
public sealed class ArchiveOptions {
    public static readonly IReadOnlyList<string> DefaultExcludes =
        ["Library", "UserSettings", "Temp", "Logs", "obj", "bin",
            ".vs", ".idea", ".vscode", ".git", ".svn", ".zcode", ".mcp.json", ".unityuse"];

    public IReadOnlyList<string> Excludes { get; init; } = DefaultExcludes;

    /// <summary>true 时勾选的全部工程与杂项打进一个 zip；false 时每工程一个 zip（杂项不动）。</summary>
    public bool SingleArchive { get; init; }

    /// <summary>输出目录（调用方保证非空；不存在时引擎创建）。</summary>
    public string OutputDirectory { get; init; } = "";

    /// <summary>true 用 Fastest（快、压缩比低），false 用 Optimal（默认平衡）。</summary>
    public bool FastestCompression { get; init; }

    /// <summary>对已压缩格式（png/mp4/zip…）跳过 deflate 直接存储，换取速度。</summary>
    public bool SkipCompressedAssets { get; init; }
}

public sealed record ArchiveProgress(int FilesDone, int FilesTotal, long BytesDone, long BytesTotal, string CurrentPath);

/// <param name="SkippedFiles">读取失败未入包的文件（zip 内相对路径）。归档不可重跑复原损坏，跳过必须可见。</param>
public sealed record ArchiveResult(
    string ArchivePath,
    int FileCount,
    long OriginalBytes,
    long ArchiveBytes,
    TimeSpan Elapsed,
    IReadOnlyList<string> SkippedFiles);
