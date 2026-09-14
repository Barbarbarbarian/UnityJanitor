using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class ProjectDiffViewModel : ViewModelBase {
    [ObservableProperty]
    private string _rootA = "";

    [ObservableProperty]
    private string _rootB = "";

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusText = "分别选择两个 Unity 工程根目录后点击「开始对比」。";

    public ObservableCollection<ProjectDiffEntryItemViewModel> Entries { get; } = new();

    public ProjectDiffViewModel(UiSettings settings) {
        RootA = settings.DiffRootA;
        RootB = settings.DiffRootB;
    }

    [RelayCommand]
    private void Swap() => (RootA, RootB) = (RootB, RootA);

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct) {
        if (IsScanning)
            return;
        if (!Directory.Exists(RootA) || !Directory.Exists(RootB)) {
            StatusText = !Directory.Exists(RootA) ? "工程 A 的根目录不存在，请重新选择。" : "工程 B 的根目录不存在，请重新选择。";
            return;
        }

        IsScanning = true;
        StatusText = "扫描中…";
        Entries.Clear();
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var result = await ProjectComparer.DiffAsync(RootA, RootB, progress, ct);
            foreach (var entry in result.Entries)
                Entries.Add(new ProjectDiffEntryItemViewModel(entry));

            int onlyA = result.Entries.Count(e => e.Status == ProjectDiffStatus.OnlyInA);
            int onlyB = result.Entries.Count(e => e.Status == ProjectDiffStatus.OnlyInB);
            int moved = result.Entries.Count(e => e.Status == ProjectDiffStatus.Moved);
            int changed = result.Entries.Count(e => e.Status == ProjectDiffStatus.Changed);
            StatusText = result.Entries.Count == 0
                ? $"两个工程的资源完全一致（共对比 {result.GuidsCompared} 个 GUID）。"
                : $"共对比 {result.GuidsCompared} 个 GUID：改动过 {changed}、移动过 {moved}、仅 A 有 {onlyA}、仅 B 有 {onlyB}；内容相同的 {result.IdenticalCount} 个未列出。";
        }
        catch (ArgumentException ex) {
            StatusText = ex.Message;
        }
        catch (OperationCanceledException) {
            StatusText = "已取消对比。";
        }
        catch (Exception ex) {
            StatusText = $"对比失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
        }
    }
}
