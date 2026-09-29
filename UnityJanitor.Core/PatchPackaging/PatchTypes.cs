namespace UnityJanitor.Core.PatchPackaging;

/// <summary>
/// 差分包参数。输出二选一：OutputZipPath 为精确文件（已存在且未开 Overwrite 时报错）；
/// 为空时用 OutputDirectory 内自动命名（带时间戳，从不覆盖）。
/// </summary>
public sealed class PatchOptions {
    public string OutputZipPath { get; init; } = "";

    public string OutputDirectory { get; init; } = "";

    public bool Overwrite { get; init; }

    public bool FastestCompression { get; init; }

    /// <summary>对已压缩格式（png/mp4/zip…）跳过 deflate 直接存储。打包目录多为已压缩资源，默认开。</summary>
    public bool SkipCompressedAssets { get; init; } = true;
}

/// <summary>
/// 一条进度通道多阶段复用，阶段标签必读（踩坑 17：无标签的计数语义漂移会被当成崩溃）。
/// 枚举期为只增计数（Total=0）；比对/打包期 Total 为分母。Differences 仅比对期有意义，
/// Bytes* 仅打包期有意义。
/// </summary>
public enum PatchPhase {
    EnumeratingNew,
    EnumeratingOld,
    Comparing,
    Packing,
}

public sealed record PatchProgress(
    PatchPhase Phase,
    int Done,
    int Total,
    int Differences,
    long BytesDone = 0,
    long BytesTotal = 0,
    string? CurrentPath = null);

public enum PatchFileStatus {
    Added,
    Changed,
}

/// <summary>进包文件条目。RelativePath 为新目录内的相对路径（'/' 分隔），即 zip 内条目名。</summary>
public sealed record PatchFileEntry(string RelativePath, long SizeBytes, PatchFileStatus Status);

/// <summary>
/// 差异分析结果。RemovedFiles 为「仅旧目录有」的文件——zip 覆盖解压删不掉它们，
/// 增量更新后它们会残留在目标目录里，这是调用方需要知道并另行处理的。
/// </summary>
public sealed record PatchAnalysis(
    string OldRoot,
    string NewRoot,
    IReadOnlyList<PatchFileEntry> Changed,
    IReadOnlyList<string> RemovedFiles,
    int NewFilesScanned,
    int IdenticalCount);

/// <summary>打包时读失败被跳过的文件（单条失败不中断整批，逐条给原因）。</summary>
public sealed record PatchFailure(string RelativePath, string Error);

public sealed record PatchResult(
    string OldRoot,
    string NewRoot,
    string? ArchivePath,
    IReadOnlyList<PatchFileEntry> Packaged,
    IReadOnlyList<string> RemovedFiles,
    IReadOnlyList<PatchFailure> FailedFiles,
    int NewFilesScanned,
    int IdenticalCount,
    long PatchBytes,
    long ArchiveBytes,
    TimeSpan Elapsed);
