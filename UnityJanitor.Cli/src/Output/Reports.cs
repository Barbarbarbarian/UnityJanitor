using UnityJanitor.Core.Archiving;
using UnityJanitor.Core.BuildScanning;
using UnityJanitor.Core.DuplicateLinking;
using UnityJanitor.Core.LibraryCleaning;
using UnityJanitor.Core.PatchPackaging;
using UnityJanitor.Core.ProjectDiscovery;

namespace UnityJanitor.Cli.Output;

/// <summary>--json 失败包络：stdout 始终保持单个 JSON 文档，成败由退出码承载。</summary>
public sealed record JsonError(string Message, string? Hint);

/// <summary>--out 模式下 stdout 的指针文档（文本模式则打一行人话）。</summary>
public sealed record FilePointer(string ResultFile);

// 以下 DTO 直接包裹 Core record：JSON 契约即引擎数据形状（camelCase），只做 additive 扩展
public sealed record LibScanReport(string Root, int Depth, IReadOnlyList<ProjectCleanEntry> Projects);

public sealed record LibCleanReport(
    bool Executed,
    bool RecycleBin,
    IReadOnlyList<ProjectCleanEntry>? Preview,
    IReadOnlyList<EntryDeleteResult>? Results);

public sealed record BuildScanReport(string Root, int Depth, IReadOnlyList<UnityBuildEntry> Builds);

public sealed record FindReport(IReadOnlyList<string> Roots, int Depth, bool LibrarySizes, IReadOnlyList<DiscoveredProject> Projects);

public sealed record DupLinkReport(DuplicateScanResult Scan, IReadOnlyList<HardLinkResult>? Results);

public sealed record ArchiveReport(bool SingleArchive, IReadOnlyList<ArchiveResult> Archives);

public sealed record PatchReport(bool Preview, PatchAnalysis? Analysis, PatchResult? Result);
