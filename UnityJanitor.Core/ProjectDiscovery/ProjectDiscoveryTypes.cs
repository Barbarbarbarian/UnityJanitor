namespace UnityJanitor.Core.ProjectDiscovery;

/// <summary>
/// 发现的一个 Unity 工程。LibrarySizeBytes 仅在 IncludeLibrarySizes 开启时统计（全目录遍历，较慢），
/// 未开启时为 null 与「没有 Library」的 HasLibrary=false 区分开。
/// </summary>
public sealed record DiscoveredProject(
    string ProjectPath,
    string? UnityVersion,
    bool HasLibrary,
    bool HasSvn,
    bool HasGit,
    long? LibrarySizeBytes,
    DateTime AssetsLastWriteTime);

/// <summary>工程发现选项。</summary>
public sealed class ProjectDiscoveryOptions {
    public int Depth { get; init; } = 4;
    public bool IncludeLibrarySizes { get; init; }
}
