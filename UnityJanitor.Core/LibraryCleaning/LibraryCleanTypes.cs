namespace UnityJanitor.Core.LibraryCleaning;

/// <summary>Unity 工程内除 Library 外可选纳入清理的缓存目录。</summary>
public enum ExtraFolderKind {
    Temp,
    Logs,
    Obj,
    UserSettings,
}

public sealed record ExtraFolderInfo(ExtraFolderKind Kind, string Path, long SizeBytes);

/// <summary>一个可清理的 Unity 工程条目（Library 及勾选的缓存目录）。</summary>
public sealed record ProjectCleanEntry(
    string ProjectPath,
    string LibraryPath,
    long LibrarySizeBytes,
    IReadOnlyList<ExtraFolderInfo> ExtraFolders,
    long TotalSizeBytes,
    DateTime LastWriteTime);

public sealed record ScanProgress(string Message, int ProjectsFound);

/// <summary>删除进度：ProjectsCompleted 为已完成的工程数，CurrentPath 为正在删除的工程。</summary>
public sealed record DeleteProgress(int ProjectsCompleted, int TotalProjects, string CurrentPath);

public sealed record EntryDeleteResult(string ProjectPath, bool Success, long FreedBytes, string? Error);

public sealed class LibraryCleanOptions {
    public int Depth { get; init; } = 3;
    public bool IncludeTemp { get; init; }
    public bool IncludeLogs { get; init; }
    public bool IncludeObj { get; init; }
    public bool IncludeUserSettings { get; init; }

    public IReadOnlyList<ExtraFolderKind> EnabledExtras {
        get {
            var list = new List<ExtraFolderKind>(4);
            if (IncludeTemp) list.Add(ExtraFolderKind.Temp);
            if (IncludeLogs) list.Add(ExtraFolderKind.Logs);
            if (IncludeObj) list.Add(ExtraFolderKind.Obj);
            if (IncludeUserSettings) list.Add(ExtraFolderKind.UserSettings);
            return list;
        }
    }

    public static string GetFolderName(ExtraFolderKind kind) => kind switch {
        ExtraFolderKind.Temp => "Temp",
        ExtraFolderKind.Logs => "Logs",
        ExtraFolderKind.Obj => "obj",
        ExtraFolderKind.UserSettings => "UserSettings",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
