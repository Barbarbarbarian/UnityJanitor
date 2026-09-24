using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.MetaScanning;
using UnityJanitor.Core.Logging;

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
        StatusText = "扫描工程 A…";
        AppLog.Info($"工程对比开始：A={RootA} B={RootB}");
        Entries.Clear();
        var itemsByGuid = new Dictionary<string, ProjectDiffEntryItemViewModel>();
        int arrived = 0;
        // 阶段消息只在还没有结果出来时显示，避免覆盖实时计数
        var phaseProgress = new Progress<DiffProgress>(p => {
            if (arrived > 0)
                return;
            StatusText = p.Phase switch {
                DiffPhase.EnumeratingA => $"正在扫描工程 A：已解析 {p.Done} 个资源",
                DiffPhase.EnumeratingB => $"正在扫描工程 B：已解析 {p.Done} 个资源",
                DiffPhase.Comparing => p.Total > 0
                    ? $"正在比对：{p.Done}/{p.Total}（{(p.Done >= p.Total ? 100 : Math.Min(99, p.Done * 100 / p.Total))}%），已发现 {p.Differences} 条差异"
                    : $"正在比对：{p.Done} 项，已发现 {p.Differences} 条差异",
                _ => "正在汇总仅 A 侧有的差异…",
            };
        });
        // B 扫描过程中每确认一条差异立即上列表；"仅 A 有"要等 B 扫完才能判定，完成时对账补齐
        var entryProgress = new Progress<ProjectDiffEntry>(entry => {
            var item = new ProjectDiffEntryItemViewModel(entry);
            if (!itemsByGuid.TryAdd(entry.Guid, item))
                Entries.Remove(itemsByGuid[entry.Guid]);
            itemsByGuid[entry.Guid] = item;
            InsertSorted(item);
            arrived = Entries.Count;
            StatusText = $"已发现 {arrived} 条差异（改动 {Count(ProjectDiffStatus.Changed)}、移动 {Count(ProjectDiffStatus.Moved)}、仅 B 有 {Count(ProjectDiffStatus.OnlyInB)}）";
        });
        try {
            var result = await ProjectComparer.DiffAsync(RootA, RootB, phaseProgress, entryProgress, ct);

            // 对账：补齐"仅 A 有"等未流式上报的条目，刷新临时结论，移除最终判定为一致的条目
            var finalByGuid = result.Entries.ToDictionary(e => e.Guid, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in result.Entries) {
                var item = new ProjectDiffEntryItemViewModel(entry);
                if (itemsByGuid.TryGetValue(entry.Guid, out var existing))
                    Entries.Remove(existing);
                itemsByGuid[entry.Guid] = item;
                InsertSorted(item);
            }
            foreach (var (guid, item) in itemsByGuid) {
                if (!finalByGuid.ContainsKey(guid))
                    Entries.Remove(item);
            }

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
            AppLog.Error("工程对比失败", ex);
            StatusText = $"对比失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
        }
    }

    int Count(ProjectDiffStatus status) =>
        Entries.Count(e => e.Entry.Status == status);

    /// <summary>按状态严重度插入（改动/移动/仅A/仅B），与引擎返回的排序一致；到达顺序不定，用插入排序维持列表有序。</summary>
    void InsertSorted(ProjectDiffEntryItemViewModel item) {
        int rank = RankOf(item.Entry.Status);
        int lo = 0, hi = Entries.Count;
        while (lo < hi) {
            int mid = (lo + hi) / 2;
            if (RankOf(Entries[mid].Entry.Status) <= rank)
                lo = mid + 1;
            else
                hi = mid;
        }
        Entries.Insert(lo, item);
    }

    static int RankOf(ProjectDiffStatus status) => status switch {
        ProjectDiffStatus.Changed => 0,
        ProjectDiffStatus.Moved => 1,
        ProjectDiffStatus.OnlyInA => 2,
        _ => 3,
    };
}
