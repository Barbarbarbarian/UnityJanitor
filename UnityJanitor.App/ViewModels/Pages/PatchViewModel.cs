using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.Logging;
using UnityJanitor.Core.PatchPackaging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class PatchViewModel : ViewModelBase {
    [ObservableProperty]
    private string _oldRoot = "";

    [ObservableProperty]
    private string _newRoot = "";

    [ObservableProperty]
    private string _outputDirectory = "";

    [ObservableProperty]
    private bool _fastestCompression;

    [ObservableProperty]
    private bool _skipCompressedAssets = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanPack))]
    private bool _isAnalyzing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanPack))]
    private bool _isPacking;

    public bool IsBusy => IsAnalyzing || IsPacking;

    /// <summary>分析结果在手且有差异才允许打包；分析期间同样禁止。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPack))]
    private PatchAnalysis? _analysis;

    public bool CanPack => !IsBusy && Analysis is { Changed.Count: > 0 };

    [ObservableProperty]
    private string _statusText = "分别选择旧目录（基线）与新目录（当前版本）后，先「分析差异」再「生成差分包」。";

    public ObservableCollection<PatchItemViewModel> Entries { get; } = new();

    public PatchViewModel(UiSettings settings) {
        OldRoot = settings.PatchOld;
        NewRoot = settings.PatchNew;
        OutputDirectory = settings.PatchOutput;
        FastestCompression = settings.PatchFastest;
        SkipCompressedAssets = settings.PatchSkipCompressed;
    }

    [RelayCommand]
    private void Swap() => (OldRoot, NewRoot) = (NewRoot, OldRoot);

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeAsync(CancellationToken ct) {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(OldRoot) || !Directory.Exists(OldRoot)) {
            StatusText = "旧目录不存在，请重新选择。";
            return;
        }
        if (string.IsNullOrWhiteSpace(NewRoot) || !Directory.Exists(NewRoot)) {
            StatusText = "新目录不存在，请重新选择。";
            return;
        }

        IsAnalyzing = true;
        StatusText = "分析差异中…";
        AppLog.Info($"差分包分析开始：old={OldRoot} new={NewRoot}");
        Entries.Clear();
        Analysis = null;
        var progress = new Progress<PatchProgress>(p => {
            StatusText = p.Phase switch {
                PatchPhase.EnumeratingNew => $"正在扫描新目录：已发现 {p.Done} 个文件",
                PatchPhase.EnumeratingOld => $"正在扫描旧目录：已发现 {p.Done} 个文件",
                PatchPhase.Comparing => p.Total > 0
                    ? $"正在比对：{p.Done}/{p.Total}（{Percent(p.Done, p.Total)}%），已发现 {p.Differences} 个差异"
                    : $"正在比对：已处理 {p.Done} 项",
                _ => $"正在打包：{p.Done}/{p.Total} 个文件",
            };
        });
        try {
            var analysis = await PatchPacker.AnalyzeAsync(OldRoot, NewRoot, progress, ct);
            Analysis = analysis;
            foreach (var entry in analysis.Changed)
                Entries.Add(new PatchItemViewModel(entry));
            foreach (var removed in analysis.RemovedFiles)
                Entries.Add(new PatchItemViewModel(removed));
            int added = analysis.Changed.Count(c => c.Status == PatchFileStatus.Added);
            int changed = analysis.Changed.Count - added;
            StatusText = analysis.Changed.Count == 0
                ? $"两个目录内容一致（新目录 {analysis.NewFilesScanned} 个文件，{analysis.IdenticalCount} 个相同），无需打差分包。"
                : $"分析完成：新增 {added}、修改 {changed}、相同 {analysis.IdenticalCount}、仅旧目录有 {analysis.RemovedFiles.Count}。确认输出目录后点击「生成差分包」。";
        }
        catch (OperationCanceledException) {
            StatusText = "已取消分析。";
        }
        catch (Exception ex) {
            AppLog.Error("差分包分析失败", ex);
            StatusText = $"分析失败：{ex.Message}";
        }
        finally {
            IsAnalyzing = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task PackAsync(CancellationToken ct) {
        if (IsBusy || Analysis is not { } analysis || analysis.Changed.Count == 0)
            return;
        if (string.IsNullOrWhiteSpace(OutputDirectory)) {
            StatusText = "请先填写输出目录（差分包 zip 的保存位置）。";
            return;
        }

        IsPacking = true;
        StatusText = "正在生成差分包…";
        AppLog.Info($"差分包打包开始：{analysis.Changed.Count} 个文件 → {OutputDirectory}");
        var options = new PatchOptions {
            OutputDirectory = OutputDirectory,
            FastestCompression = FastestCompression,
            SkipCompressedAssets = SkipCompressedAssets,
        };
        var progress = new Progress<PatchProgress>(p => {
            if (p.Phase == PatchPhase.Packing && p.Total > 0)
                StatusText = $"正在打包：{p.Done}/{p.Total} 个文件（{ByteFormat.Format(p.BytesDone)}/{ByteFormat.Format(p.BytesTotal)}）";
        });
        try {
            var result = await PatchPacker.PackAsync(analysis, options, progress, ct);
            if (result.ArchivePath is null) {
                StatusText = "分析结果已过期（无差异），未生成压缩包。";
            } else {
                StatusText = $"已生成 {result.ArchivePath}：{result.Packaged.Count} 个文件，" +
                             $"{ByteFormat.Format(result.PatchBytes)} → {ByteFormat.Format(result.ArchiveBytes)}，" +
                             $"耗时 {result.Elapsed.TotalSeconds:F1}s。{PackWarnings(result)}";
            }
        }
        catch (OperationCanceledException) {
            StatusText = "已取消打包；未生成压缩包。";
        }
        catch (Exception ex) {
            AppLog.Error("差分包打包失败", ex);
            StatusText = $"打包失败：{ex.Message}";
        }
        finally {
            IsPacking = false;
        }
    }

    static string PackWarnings(PatchResult result) {
        var warnings = new List<string>();
        if (result.FailedFiles.Count > 0)
            warnings.Add($"{result.FailedFiles.Count} 个文件读取失败未进包（包不完整，请检查后重打）");
        if (result.RemovedFiles.Count > 0)
            warnings.Add($"{result.RemovedFiles.Count} 个文件仅旧目录有，解压覆盖不会删除它们");
        if (result.ArchiveBytes > 4L * 1024 * 1024 * 1024)
            warnings.Add("压缩包超过 4GB（Zip64），资源管理器无法直接打开，请用 7-Zip 等工具解压");
        return warnings.Count > 0 ? "注意：" + string.Join("；", warnings) + "。" : "";
    }

    static int Percent(int done, int total) =>
        total <= 0 ? 0 : done >= total ? 100 : Math.Min(99, done * 100 / total);
}
