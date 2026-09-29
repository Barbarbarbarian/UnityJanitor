using System.Diagnostics;
using UnityJanitor.Core;
using UnityJanitor.Core.Archiving;
using UnityJanitor.Core.MetaScanning;
using UnityJanitor.Core.PatchPackaging;

namespace UnityJanitor.Cli;

/// <summary>
/// 一次命令调用的输出环境。三线分离：数据走 Out（stdout），进度与人话走 Err（stderr），成败由退出码承载。
/// 进度默认仅在 stderr 未被重定向（真人终端）时输出，--progress 强制开启——agent 捕获输出时不产生噪音。
/// 进度行 = 阶段 + 计数（总量已知则给 done/total 与百分比）+ 累计耗时：心跳之上要有进度。
/// </summary>
public sealed record CliContext(
    TextWriter Out,
    TextWriter Err,
    bool Json,
    string? OutFile,
    bool Progress,
    CancellationToken Ct) {

    readonly Stopwatch _clock = Stopwatch.StartNew();

    public static CliContext CreateConsole(bool json, string? outFilePath, bool forceProgress, CancellationToken ct) =>
        new(Console.Out, Console.Error, json, outFilePath, forceProgress || !Console.IsErrorRedirected, ct);

    /// <summary>同步直调的 IProgress 包装：控制台无同步上下文，无需 Progress&lt;T&gt; 的线程池编组，且可被单元测试同步断言。</summary>
    sealed class SyncProgress<T>(Action<T> report) : IProgress<T> {
        public void Report(T value) => report(value);
    }

    /// <summary>通用扫描心跳：引擎的 ScanProgress.Message 是给 GUI 的中文文案，CLI 只取结构化字段拼英文行。</summary>
    public IProgress<ScanProgress>? CreateScanProgress(string label, string noun) =>
        Progress ? new SyncProgress<ScanProgress>(p => {
            var head = p.Total > 0
                ? $"{p.ProjectsFound}/{p.Total} {noun} ({Percent(p.ProjectsFound, p.Total)}%)"
                : $"{p.ProjectsFound} {noun}";
            Err.WriteLine($"[{label}] {head}, {FormatElapsed(_clock.Elapsed)} elapsed");
        }) : null;

    /// <summary>diff 的分阶段进度：枚举期只有计数，比对期给 done/total 百分比与已确认差异数。</summary>
    public IProgress<DiffProgress>? CreateDiffProgress() =>
        Progress ? new SyncProgress<DiffProgress>(p =>
            Err.WriteLine($"[diff] {RenderDiff(p)}, {FormatElapsed(_clock.Elapsed)} elapsed")) : null;

    static string RenderDiff(DiffProgress p) => p.Phase switch {
        DiffPhase.EnumeratingA => $"enumerating A: {p.Done} assets",
        DiffPhase.EnumeratingB => $"enumerating B: {p.Done} assets",
        DiffPhase.Comparing => p.Total > 0
            ? $"comparing {p.Done}/{p.Total} ({Percent(p.Done, p.Total)}%), {p.Differences} differences"
            : $"comparing {p.Done} items, {p.Differences} differences",
        _ => $"finalizing ({p.Differences} differences so far)",
    };

    /// <summary>删除/替换进度：DeleteProgress 的计数与当前路径已是完整结构化信息。</summary>
    public IProgress<DeleteProgress>? CreateDeleteProgress(string label) =>
        Progress
            ? new SyncProgress<DeleteProgress>(p =>
                Err.WriteLine(
                    $"[{label}] {Math.Min(p.ProjectsCompleted + 1, p.TotalProjects)}/{p.TotalProjects} {p.CurrentPath}, {FormatElapsed(_clock.Elapsed)} elapsed"))
            : null;

    public IProgress<ArchiveProgress>? CreateArchiveProgress() =>
        Progress
            ? new SyncProgress<ArchiveProgress>(p =>
                Err.WriteLine(
                    $"[archive] {p.FilesDone}/{p.FilesTotal} files ({ByteFormat.Format(p.BytesDone)}/{ByteFormat.Format(p.BytesTotal)}), {FormatElapsed(_clock.Elapsed)} elapsed"))
            : null;

    /// <summary>patch 的分阶段进度：枚举期只计数，比对期给 done/total 与差异数，打包期给文件数与字节数。</summary>
    public IProgress<PatchProgress>? CreatePatchProgress() =>
        Progress
            ? new SyncProgress<PatchProgress>(p =>
                Err.WriteLine($"[patch] {RenderPatch(p)}, {FormatElapsed(_clock.Elapsed)} elapsed"))
            : null;

    static string RenderPatch(PatchProgress p) => p.Phase switch {
        PatchPhase.EnumeratingNew => $"enumerating new: {p.Done} files",
        PatchPhase.EnumeratingOld => $"enumerating old: {p.Done} files",
        PatchPhase.Comparing => p.Total > 0
            ? $"comparing {p.Done}/{p.Total} ({Percent(p.Done, p.Total)}%), {p.Differences} differences"
            : $"comparing {p.Done} files, {p.Differences} differences",
        _ => p.Total > 0
            ? $"packing {p.Done}/{p.Total} files ({ByteFormat.Format(p.BytesDone)}/{ByteFormat.Format(p.BytesTotal)})"
            : $"packing {p.Done} files",
    };

    // 百分比封顶 99：整除进位成 100% 而活还没干完，比没有百分比更误导；干完则如实 100
    static int Percent(int done, int total) =>
        total <= 0 ? 0 : done >= total ? 100 : Math.Min(99, done * 100 / total);

    static string FormatElapsed(TimeSpan elapsed) => elapsed.TotalHours >= 1
        ? $"{(int)elapsed.TotalHours}h{elapsed.Minutes:00}m"
        : elapsed.TotalMinutes >= 1 ? $"{(int)elapsed.TotalMinutes}m{elapsed.Seconds:00}s"
        : $"{(int)elapsed.TotalSeconds}s";
}
