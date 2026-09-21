using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.BuildScanning;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class BuildScanViewModel : ViewModelBase {
    public static readonly int[] DepthChoices = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };

    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    private int _depth = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isDeleting;

    /// <summary>扫描或删除进行中，期间锁定页面的全部交互。</summary>
    public bool IsBusy => IsScanning || IsDeleting;

    [ObservableProperty]
    private bool _useRecycleBin;

    [ObservableProperty]
    private bool _isConfirmingDelete;

    [ObservableProperty]
    private string _statusText = "选择打包产物所在目录后点击「扫描」。";

    [ObservableProperty]
    private string _selectionSummary = "未勾选任何打包目录";

    public ObservableCollection<BuildItemViewModel> Entries { get; } = new();

    public BuildScanViewModel(UiSettings settings) {
        RootDirectory = settings.BuildRoot;
        Depth = settings.BuildDepth is >= 0 and <= 8 ? settings.BuildDepth : Depth;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct) {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(RootDirectory) || !Directory.Exists(RootDirectory)) {
            StatusText = "根目录不存在，请重新选择。";
            return;
        }

        IsScanning = true;
        StatusText = "扫描中…";
        AppLog.Info($"打包目录扫描开始：{RootDirectory}（深度 {Depth}）");
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var entries = await BuildScanner.ScanAsync(RootDirectory, Depth, progress, ct);
            foreach (var item in Entries)
                item.PropertyChanged -= OnItemPropertyChanged;
            Entries.Clear();
            foreach (var item in entries
                         .OrderByDescending(e => e.SizeBytes)
                         .Select(e => new BuildItemViewModel(e))) {
                item.PropertyChanged += OnItemPropertyChanged;
                Entries.Add(item);
            }
            StatusText = entries.Count == 0
                ? "未发现 Unity 打包目录。"
                : $"发现 {entries.Count} 个打包目录，合计 {ByteFormat.Format(entries.Sum(e => e.SizeBytes))}。勾选后点击「删除已勾选…」。";
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("打包目录扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(BuildItemViewModel.IsSelected))
            UpdateSelectionSummary();
    }

    void UpdateSelectionSummary() {
        var selected = Entries.Where(i => i.IsSelected).ToList();
        SelectionSummary = selected.Count == 0
            ? "未勾选任何打包目录"
            : $"已勾选 {selected.Count} 个打包目录，共 {ByteFormat.Format(selected.Sum(i => i.Entry.SizeBytes))}";
    }

    [RelayCommand]
    private void SelectAll() {
        foreach (var item in Entries)
            item.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection() {
        foreach (var item in Entries)
            item.IsSelected = false;
    }

    [RelayCommand]
    private void RequestDelete() {
        if (IsBusy)
            return;
        if (!Entries.Any(i => i.IsSelected)) {
            StatusText = "请先勾选要删除的打包目录。";
            return;
        }
        IsConfirmingDelete = true;
    }

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ConfirmDeleteAsync(CancellationToken ct) {
        var targets = Entries.Where(i => i.IsSelected).Select(i => i.Entry).ToList();
        IsConfirmingDelete = false;
        IsDeleting = true;
        StatusText = UseRecycleBin ? "正在移入回收站…" : "正在删除…";
        var progress = new Progress<DeleteProgress>(p =>
            StatusText = $"正在删除（第 {p.ProjectsCompleted + 1}/{p.TotalProjects} 个）：{p.CurrentPath}");
        try {
            var results = await BuildScanner.DeleteAsync(targets, UseRecycleBin, progress, ct);
            var success = results.Where(r => r.Success).ToList();
            var failed = results.Where(r => !r.Success).ToList();

            foreach (var result in success) {
                var item = Entries.FirstOrDefault(i => i.Entry.BuildPath == result.BuildPath);
                if (item != null) {
                    item.PropertyChanged -= OnItemPropertyChanged;
                    Entries.Remove(item);
                }
            }

            var summary = $"已删除 {success.Count} 个打包目录，释放 {ByteFormat.Format(success.Sum(r => r.FreedBytes))}。";
            if (failed.Count > 0)
                summary += $" 失败 {failed.Count} 个：{string.Join("；", failed.Select(f => $"{f.BuildPath} ({f.Error})"))}";
            StatusText = summary;
            AppLog.Info($"打包目录删除完成：{summary}");
        }
        catch (OperationCanceledException) {
            // 取消时引擎已删完的目录没有结果回传，以目录是否仍存在为准从列表移除
            for (int i = Entries.Count - 1; i >= 0; i--) {
                var item = Entries[i];
                if (!Directory.Exists(item.Entry.BuildPath)) {
                    item.PropertyChanged -= OnItemPropertyChanged;
                    Entries.RemoveAt(i);
                }
            }
            StatusText = "已取消删除，进行中的目录会先删完。已删除的打包目录已从列表移除。";
        }
        catch (Exception ex) {
            AppLog.Error("打包目录删除失败", ex);
            StatusText = $"删除失败：{ex.Message}";
        }
        finally {
            IsDeleting = false;
            UpdateSelectionSummary();
        }
    }
}
