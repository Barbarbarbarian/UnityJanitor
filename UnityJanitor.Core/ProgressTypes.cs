namespace UnityJanitor.Core;

/// <summary>扫描进度：ProjectsFound 为目前已发现的目标数量。</summary>
public sealed record ScanProgress(string Message, int ProjectsFound);

/// <summary>删除进度：ProjectsCompleted 为已完成的条目数，CurrentPath 为正在删除的条目。</summary>
public sealed record DeleteProgress(int ProjectsCompleted, int TotalProjects, string CurrentPath);
