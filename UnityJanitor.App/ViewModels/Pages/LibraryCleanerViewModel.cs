using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.LibraryCleaning;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class LibraryCleanerViewModel : ViewModelBase {
    public static readonly int[] DepthChoices = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };

    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    private int _depth = 3;

    [ObservableProperty]
    private bool _includeTemp = true;

    [ObservableProperty]
    private bool _includeLogs = true;

    [ObservableProperty]
    private bool _includeObj = true;

    [ObservableProperty]
    private bool _includeUserSettings = true;

    public LibraryCleanerViewModel(UiSettings settings) {
        RootDirectory = settings.LibraryRoot;
        Depth = settings.LibraryDepth is >= 0 and <= 8 ? settings.LibraryDepth : Depth;
        IncludeTemp = settings.LibraryIncludeTemp;
        IncludeLogs = settings.LibraryIncludeLogs;
        IncludeObj = settings.LibraryIncludeObj;
        IncludeUserSettings = settings.LibraryIncludeUserSettings;
    }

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
    private string _statusText = "选择根目录后点击「扫描」。";

    [ObservableProperty]
    private string _selectionSummary = "未勾选任何工程";

    public ObservableCollection<LibraryItemViewModel> Entries { get; } = new();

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
        AppLog.Info($"Library 扫描开始：{RootDirectory}（深度 {Depth}，回收站={UseRecycleBin}）");
        var options = new LibraryCleanOptions {
            Depth = Depth,
            IncludeTemp = IncludeTemp,
            IncludeLogs = IncludeLogs,
            IncludeObj = IncludeObj,
            IncludeUserSettings = IncludeUserSettings,
        };
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var entries = await LibraryCleaner.ScanAsync(RootDirectory, options, progress, ct);
            foreach (var item in Entries)
                item.PropertyChanged -= OnItemPropertyChanged;
            Entries.Clear();
            foreach (var item in entries
                         .OrderByDescending(e => e.TotalSizeBytes)
                         .Select(e => new LibraryItemViewModel(e))) {
                item.PropertyChanged += OnItemPropertyChanged;
                Entries.Add(item);
            }
            StatusText = entries.Count == 0
                ? "未发现 Unity 工程。"
                : $"发现 {entries.Count} 个工程，合计 {ByteFormat.Format(entries.Sum(e => e.TotalSizeBytes))} 可释放。勾选后点击「删除已勾选…」。";
            AppLog.Info($"Library 扫描完成：{entries.Count} 个工程");
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("Library 扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(LibraryItemViewModel.IsSelected))
            UpdateSelectionSummary();
    }

    /// <summary>
    /// 工程发现页的交接入口：把选中的工程按本页当前选项统计并填入列表。
    /// Depth 0 只判定传入的工程根本身；没有 Library 的工程（从未打开）统计不到，计数后向用户说明。
    /// 返回 false 仅表示本页正忙（扫描/删除中），交接未发生；统计失败也会返回 true 并把错误显示在本页状态栏。
    /// </summary>
    public async Task<bool> PrefillFromDiscoveryAsync(IReadOnlyList<string> projectPaths) {
        if (IsBusy)
            return false;
        IsScanning = true;
        StatusText = "正在统计交接来的工程…";
        AppLog.Info($"工程发现交接：{projectPaths.Count} 个工程进入 Library 清理统计");
        var options = new LibraryCleanOptions {
            Depth = 0,
            IncludeTemp = IncludeTemp,
            IncludeLogs = IncludeLogs,
            IncludeObj = IncludeObj,
            IncludeUserSettings = IncludeUserSettings,
        };
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var found = new List<ProjectCleanEntry>();
            int withoutLibrary = 0;
            foreach (var path in projectPaths) {
                var entries = await LibraryCleaner.ScanAsync(path, options, progress, CancellationToken.None);
                if (entries.Count == 0)
                    withoutLibrary++;
                found.AddRange(entries);
            }
            foreach (var item in Entries)
                item.PropertyChanged -= OnItemPropertyChanged;
            Entries.Clear();
            foreach (var item in found
                         .OrderByDescending(e => e.TotalSizeBytes)
                         .Select(e => new LibraryItemViewModel(e))) {
                item.PropertyChanged += OnItemPropertyChanged;
                Entries.Add(item);
            }
            StatusText = withoutLibrary == 0
                ? $"已带入 {found.Count} 个工程（来自工程发现页），勾选后点击「删除已勾选…」。"
                : $"已带入 {found.Count} 个工程，另有 {withoutLibrary} 个没有 Library（无需清理，未列入）。";
            AppLog.Info($"工程发现交接完成：{found.Count} 个工程，{withoutLibrary} 个无 Library");
        }
        catch (Exception ex) {
            AppLog.Error("工程发现交接统计失败", ex);
            StatusText = $"交接统计失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
        return true;
    }

    void UpdateSelectionSummary() {
        var selected = Entries.Where(i => i.IsSelected).ToList();
        SelectionSummary = selected.Count == 0
            ? "未勾选任何工程"
            : $"已勾选 {selected.Count} 个工程，共 {ByteFormat.Format(selected.Sum(i => i.TotalSizeBytes))}";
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
            StatusText = "请先勾选要删除的工程。";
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
            StatusText = $"正在删除（第 {p.ProjectsCompleted + 1}/{p.TotalProjects} 个工程）：{p.CurrentPath}");
        try {
            var results = await LibraryCleaner.DeleteAsync(targets, UseRecycleBin, progress, ct);
            var success = results.Where(r => r.Success).ToList();
            var failed = results.Where(r => !r.Success).ToList();

            foreach (var result in success) {
                var item = Entries.FirstOrDefault(i => i.Entry.ProjectPath == result.ProjectPath);
                if (item != null) {
                    item.PropertyChanged -= OnItemPropertyChanged;
                    Entries.Remove(item);
                }
            }

            var summary = $"已删除 {success.Count} 个工程，释放 {ByteFormat.Format(success.Sum(r => r.FreedBytes))}。";
            if (failed.Count > 0)
                summary += $" 失败 {failed.Count} 个：{string.Join("；", failed.Select(f => $"{f.ProjectPath} ({f.Error})"))}";
            StatusText = summary;
            AppLog.Info($"Library 删除完成：{summary}");
        }
        catch (OperationCanceledException) {
            // 取消时引擎已删完的工程没有结果回传，以 Library 目录是否仍存在为准从列表移除
            for (int i = Entries.Count - 1; i >= 0; i--) {
                var item = Entries[i];
                if (!Directory.Exists(item.Entry.LibraryPath)) {
                    item.PropertyChanged -= OnItemPropertyChanged;
                    Entries.RemoveAt(i);
                }
            }
            StatusText = "已取消删除，进行中的工程会先删完。已删除的工程已从列表移除。";
        }
        catch (Exception ex) {
            AppLog.Error("Library 删除失败", ex);
            StatusText = $"删除失败：{ex.Message}";
        }
        finally {
            IsDeleting = false;
            UpdateSelectionSummary();
        }
    }
}
