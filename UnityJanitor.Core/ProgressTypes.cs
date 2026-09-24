namespace UnityJanitor.Core;

/// <summary>
/// 扫描进度：ProjectsFound 为目前已发现/已完成的数量；Total 为总量（已知时&gt;0，未知为 0——
/// 树遍历类阶段在结束前拿不到分母，宁可不给也不给会被过度解读的假进度）。
/// </summary>
public sealed record ScanProgress(string Message, int ProjectsFound, int Total = 0);

/// <summary>删除进度：ProjectsCompleted 为已完成的条目数，CurrentPath 为正在删除的条目。</summary>
public sealed record DeleteProgress(int ProjectsCompleted, int TotalProjects, string CurrentPath);
