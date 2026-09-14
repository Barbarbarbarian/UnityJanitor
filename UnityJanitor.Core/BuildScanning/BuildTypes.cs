namespace UnityJanitor.Core.BuildScanning;

/// <summary>一个识别出的 Unity 打包目录（完整文件夹，含 exe 与数据）。</summary>
public sealed record UnityBuildEntry(
    string BuildPath,
    string ExePath,
    string ProductName,
    string? UnityVersion,
    long SizeBytes,
    DateTime LastWriteTime);

public sealed record BuildDeleteResult(string BuildPath, bool Success, long FreedBytes, string? Error);
