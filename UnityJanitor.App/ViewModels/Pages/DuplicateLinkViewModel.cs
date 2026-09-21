using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.DuplicateLinking;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class DuplicateLinkViewModel : ViewModelBase {
    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isLinking;

    /// <summary>扫描或链接进行中，期间锁定页面的全部交互。</summary>
    public bool IsBusy => IsScanning || IsLinking;

    [ObservableProperty]
    private bool _isConfirmingLink;

    [ObservableProperty]
    private string _statusText = "选择根目录后点击「扫描」。";

    [ObservableProperty]
    private string _selectionSummary = "未勾选任何重复组";

    public ObservableCollection<DuplicateGroupItemViewModel> Entries { get; } = new();

    public DuplicateLinkViewModel(UiSettings settings) {
        RootDirectory = settings.LinkerRoot;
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
        AppLog.Info($"重复文件扫描开始：{RootDirectory}");
        Entries.Clear();
        UpdateSelectionSummary(); // 清空列表后立即刷新，避免上一轮的勾选统计残留整个扫描期
        var itemsByHash = new Dictionary<string, DuplicateGroupItemViewModel>(StringComparer.OrdinalIgnoreCase);
        // 扫描阶段的消息只在还没有结果出来时显示，避免覆盖实时计数
        var phaseProgress = new Progress<ScanProgress>(p => {
            if (itemsByHash.Count == 0)
                StatusText = p.Message;
        });
        // 哈希阶段每确认一组立即上列表；同哈希更多成员到来时整组更新再上报
        var groupProgress = new Progress<DuplicateFileGroup>(group => {
            var item = new DuplicateGroupItemViewModel(group);
            if (itemsByHash.TryGetValue(group.Hash, out var existing)) {
                Entries.Remove(existing);
                existing.PropertyChanged -= OnItemPropertyChanged;
            }
            item.PropertyChanged += OnItemPropertyChanged;
            itemsByHash[group.Hash] = item;
            InsertSorted(item);
            StatusText = $"已发现 {itemsByHash.Count} 组重复，可省约 {ByteFormat.Format(TotalSavable())}";
        });
        try {
            var result = await DuplicateFileScanner.ScanAsync(RootDirectory, new DuplicateScanOptions(), phaseProgress, groupProgress, ct);

            // 对账：按最终结果重建顺序（可省降序），保留用户在扫描过程中的勾选
            var selectedHashes = Entries.Where(i => i.IsSelected)
                .Select(i => i.Group.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Entries)
                entry.PropertyChanged -= OnItemPropertyChanged;
            Entries.Clear();
            itemsByHash.Clear();
            foreach (var group in result.Groups) {
                var item = new DuplicateGroupItemViewModel(group) { IsSelected = selectedHashes.Contains(group.Hash) };
                item.PropertyChanged += OnItemPropertyChanged;
                itemsByHash[group.Hash] = item;
                Entries.Add(item);
            }

            StatusText = result.Groups.Count == 0
                ? $"未发现重复文件（共扫描 {result.FilesScanned} 个文件）。"
                : $"发现 {result.Groups.Count} 组重复文件，可节省约 {ByteFormat.Format(result.SavableBytes)}"
                  + (result.AlreadyLinkedFiles > 0
                      ? $"（另有 {result.AlreadyLinkedFiles} 个文件已是硬链接，无需处理）"
                      : "")
                  + "。勾选后点击「链接已勾选…」。";
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("重复文件扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
    }

    void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(DuplicateGroupItemViewModel.IsSelected))
            UpdateSelectionSummary();
    }

    void UpdateSelectionSummary() {
        var selected = Entries.Where(i => i.IsSelected).ToList();
        SelectionSummary = selected.Count == 0
            ? "未勾选任何重复组"
            : $"已勾选 {selected.Count} 组，可省约 {ByteFormat.Format(selected.Sum(i => i.SavableBytes))}";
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

    long TotalSavable() => Entries.Sum(i => i.SavableBytes);

    /// <summary>按真实可节省字节降序插入，与引擎返回的排序一致；组到达顺序不定，用插入排序维持列表有序。</summary>
    void InsertSorted(DuplicateGroupItemViewModel item) {
        long rank = item.SavableBytes;
        int lo = 0, hi = Entries.Count;
        while (lo < hi) {
            int mid = (lo + hi) / 2;
            if (Entries[mid].SavableBytes >= rank)
                lo = mid + 1;
            else
                hi = mid;
        }
        Entries.Insert(lo, item);
    }

    [RelayCommand]
    private void RequestLink() {
        if (IsBusy)
            return;
        if (!Entries.Any(i => i.IsSelected)) {
            StatusText = "请先勾选要链接的重复组。";
            return;
        }
        IsConfirmingLink = true;
    }

    [RelayCommand]
    private void CancelLink() => IsConfirmingLink = false;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ConfirmLinkAsync(CancellationToken ct) {
        var targets = Entries.Where(i => i.IsSelected).Select(i => i.Group).ToList();
        IsConfirmingLink = false;
        IsLinking = true;
        StatusText = "正在建立硬链接…";
        var progress = new Progress<DeleteProgress>(p =>
            StatusText = $"正在链接（第 {p.ProjectsCompleted + 1}/{p.TotalProjects} 个文件）：{p.CurrentPath}");
        try {
            var results = await HardLinker.LinkAsync(targets, progress, ct);
            var success = results.Where(r => r.Success).ToList();
            var failed = results.Where(r => !r.Success).ToList();
            int noops = success.Count(r => r.AlreadyLinked);
            int linked = success.Count - noops;

            // 整组全部链接成功才从列表移除；部分失败的组保留供重试
            foreach (var group in targets.ToList()) {
                bool allHandled = group.Paths.Skip(1)
                    .All(path => success.Any(r => r.FilePath == path));
                if (allHandled) {
                    var item = Entries.FirstOrDefault(i => ReferenceEquals(i.Group, group));
                    if (item != null) {
                        item.PropertyChanged -= OnItemPropertyChanged;
                        Entries.Remove(item);
                    }
                }
            }

            var summary = linked > 0
                ? $"已链接 {linked} 个文件，释放约 {ByteFormat.Format(success.Sum(r => r.FreedBytes))}。"
                : "勾选的文件全部已是硬链接，无需处理。";
            if (noops > 0 && linked > 0)
                summary += $" 另有 {noops} 个文件已是硬链接，已跳过。";
            if (failed.Count > 0)
                summary += $" 失败 {failed.Count} 个：{string.Join("；", failed.Select(f => $"{f.FilePath} ({f.Error})"))}";
            StatusText = summary;
            AppLog.Info($"硬链接完成：{summary}");
        }
        catch (OperationCanceledException) {
            // 链接中途取消：已完成的链接无法简单回退，提示重新扫描刷新列表
            StatusText = "已取消链接。部分文件可能已完成链接，重新扫描可刷新列表。";
        }
        catch (Exception ex) {
            AppLog.Error("硬链接失败", ex);
            StatusText = $"链接失败：{ex.Message}";
        }
        finally {
            IsLinking = false;
            UpdateSelectionSummary();
        }
    }
}
