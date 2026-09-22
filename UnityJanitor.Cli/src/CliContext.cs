using UnityJanitor.Core;
using UnityJanitor.Core.Archiving;

namespace UnityJanitor.Cli;

/// <summary>
/// 一次命令调用的输出环境。三线分离：数据走 Out（stdout），进度与人话走 Err（stderr），成败由退出码承载。
/// 进度默认仅在 stderr 未被重定向（真人终端）时输出，--progress 强制开启——agent 捕获输出时不产生噪音。
/// </summary>
public sealed record CliContext(
    TextWriter Out,
    TextWriter Err,
    bool Json,
    string? OutFile,
    bool Progress,
    CancellationToken Ct) {

    public static CliContext CreateConsole(bool json, string? outFilePath, bool forceProgress, CancellationToken ct) =>
        new(Console.Out, Console.Error, json, outFilePath, forceProgress || !Console.IsErrorRedirected, ct);

    /// <summary>扫描心跳：引擎的 ScanProgress.Message 是给 GUI 的中文文案，CLI 只取结构化字段拼英文行。</summary>
    public IProgress<ScanProgress>? CreateScanProgress(string label, string noun) =>
        Progress ? new Progress<ScanProgress>(p => Err.WriteLine($"[{label}] {p.ProjectsFound} {noun}")) : null;

    /// <summary>删除/替换进度：DeleteProgress 的计数与当前路径已是完整结构化信息。</summary>
    public IProgress<DeleteProgress>? CreateDeleteProgress(string label) =>
        Progress
            ? new Progress<DeleteProgress>(p =>
                Err.WriteLine($"[{label}] {Math.Min(p.ProjectsCompleted + 1, p.TotalProjects)}/{p.TotalProjects} {p.CurrentPath}"))
            : null;

    public IProgress<ArchiveProgress>? CreateArchiveProgress() =>
        Progress
            ? new Progress<ArchiveProgress>(p =>
                Err.WriteLine($"[archive] {p.FilesDone}/{p.FilesTotal} files ({ByteFormat.Format(p.BytesDone)}/{ByteFormat.Format(p.BytesTotal)})"))
            : null;
}
