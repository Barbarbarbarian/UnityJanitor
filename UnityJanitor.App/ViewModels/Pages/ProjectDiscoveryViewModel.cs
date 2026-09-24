using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.Logging;
using UnityJanitor.Core.ProjectDiscovery;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>
/// 工程发现页：只读盘点一个目录树里的所有 Unity 工程（含从未打开过的），
/// 勾选后可交接给 Library 清理 / 归档压缩页继续操作——交接功能只存在于 GUI（2026-09-24 与用户敲定）。
/// </summary>
public partial class ProjectDiscoveryViewModel : ViewModelBase {
    public static readonly int[] DepthChoices = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };

    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    private int _depth = 4;

    // 交接目标与导航回调由 MainWindowViewModel 装配期注入：页面 VM 之间不直接引用，
    // 发现页也不知道兄弟页面如何构造，只依赖两个公开的交接入口
    LibraryCleanerViewModel? _libraryCleaner;
    ArchiveViewModel? _archive;
    Action<string>? _navigate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isScanning;

    public bool IsBusy => IsScanning;

    [ObservableProperty]
    private string _statusText = "选择要盘点的根目录后点击「扫描」，例如 D:\\ 或 D:\\Projects。";

    [ObservableProperty]
    private string _selectionSummary = "未勾选任何工程";

    public ObservableCollection<ProjectDiscoveryItemViewModel> Entries { get; } = new();

    public ProjectDiscoveryViewModel(UiSettings settings) {
        RootDirectory = settings.DiscoveryRoot;
        Depth = settings.DiscoveryDepth is >= 0 and <= 8 ? settings.DiscoveryDepth : Depth;
    }

    public void AttachHandoff(LibraryCleanerViewModel libraryCleaner, ArchiveViewModel archive, Action<string> navigate) {
        _libraryCleaner = libraryCleaner;
        _archive = archive;
        _navigate = navigate;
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
        StatusText = "正在扫描…";
        AppLog.Info($"工程发现扫描开始：{RootDirectory}（深度 {Depth}）");
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var projects = await ProjectFinder.FindAsync(
                [RootDirectory], new ProjectDiscoveryOptions { Depth = Depth }, progress, ct);
            foreach (var item in Entries)
                item.PropertyChanged -= OnItemPropertyChanged;
            Entries.Clear();
            foreach (var item in projects
                         .OrderBy(p => p.ProjectPath, StringComparer.Ordinal)
                         .Select(p => new ProjectDiscoveryItemViewModel(p))) {
                item.PropertyChanged += OnItemPropertyChanged;
                Entries.Add(item);
            }
            int withLibrary = projects.Count(p => p.HasLibrary);
            StatusText = projects.Count == 0
                ? "未发现 Unity 工程。"
                : $"发现 {projects.Count} 个工程（{withLibrary} 个有 Library，{projects.Count - withLibrary} 个从未打开）。勾选后可带入其他页面。";
            AppLog.Info($"工程发现扫描完成：{projects.Count} 个工程");
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("工程发现扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ProjectDiscoveryItemViewModel.IsSelected))
            UpdateSelectionSummary();
    }

    void UpdateSelectionSummary() {
        var selected = Entries.Count(i => i.IsSelected);
        SelectionSummary = selected == 0
            ? "未勾选任何工程"
            : $"已勾选 {selected}/{Entries.Count} 个工程";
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

    List<string> SelectedPaths() =>
        Entries.Where(i => i.IsSelected).Select(i => i.ProjectPath).ToList();

    [RelayCommand]
    private async Task SendToLibraryCleanAsync() {
        var selected = SelectedPaths();
        if (selected.Count == 0) {
            StatusText = "请先勾选要交接的工程。";
            return;
        }
        if (_libraryCleaner is null)
            return;
        // 交接返回 false 仅在目标页正忙：此时不跳转，用户在当前页看到的还是自己的勾选结果
        if (await _libraryCleaner.PrefillFromDiscoveryAsync(selected))
            _navigate?.Invoke("Library 清理");
        else
            StatusText = "Library 清理页正忙（扫描或删除中），请稍后再交接。";
    }

    [RelayCommand]
    private void SendToArchive() {
        var selected = SelectedPaths();
        if (selected.Count == 0) {
            StatusText = "请先勾选要交接的工程。";
            return;
        }
        if (_archive is null)
            return;
        if (_archive.PrefillFromDiscovery(selected))
            _navigate?.Invoke("归档压缩");
        else
            StatusText = "归档压缩页正忙（扫描或压缩中），请稍后再交接。";
    }
}
