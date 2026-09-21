using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.MetaScanning;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class GuidScanViewModel : ViewModelBase {
    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusText = "选择 Unity 工程根目录后点击「扫描」。";

    public ObservableCollection<GuidGroupItemViewModel> Entries { get; } = new();

    public GuidScanViewModel(UiSettings settings) {
        RootDirectory = settings.GuidRoot;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct) {
        if (IsScanning)
            return;
        if (string.IsNullOrWhiteSpace(RootDirectory) || !Directory.Exists(RootDirectory)) {
            StatusText = "根目录不存在，请重新选择。";
            return;
        }

        IsScanning = true;
        StatusText = "扫描中…";
        AppLog.Info($"GUID 重复扫描开始：{RootDirectory}");
        Entries.Clear();
        var itemsByGuid = new Dictionary<string, GuidGroupItemViewModel>();
        int arrived = 0;
        // 解析阶段的进度消息只在还没有结果出来时显示，避免覆盖实时计数
        var phaseProgress = new Progress<ScanProgress>(p => {
            if (arrived == 0)
                StatusText = p.Message;
        });
        // 每分类完成一组立即上列表，不等全部扫完；同 GUID 再次上报（更多成员加入）时替换旧条目
        var groupProgress = new Progress<DuplicateGuidGroup>(group => {
            if (itemsByGuid.TryGetValue(group.Guid, out var existing)) {
                Entries.Remove(existing);
            }
            else {
                arrived++;
            }
            var item = new GuidGroupItemViewModel(group);
            itemsByGuid[group.Guid] = item;
            InsertSorted(item);

            int different = 0, missing = 0, folders = 0, identical = 0;
            foreach (var entry in Entries) {
                switch (entry.Group.Status) {
                    case DuplicateGuidStatus.Different: different++; break;
                    case DuplicateGuidStatus.MissingFile: missing++; break;
                    case DuplicateGuidStatus.Folder: folders++; break;
                    default: identical++; break;
                }
            }
            StatusText =
                $"已发现 {arrived} 组重复：内容不一致 {different}、文件缺失 {missing}、重复文件夹 {folders}、内容一致 {identical}";
        });
        try {
            var groups = await GuidDuplicateScanner.ScanAsync(RootDirectory, phaseProgress, groupProgress, ct);

            int different = groups.Count(g => g.Status == DuplicateGuidStatus.Different);
            int missing = groups.Count(g => g.Status == DuplicateGuidStatus.MissingFile);
            int folders = groups.Count(g => g.Status == DuplicateGuidStatus.Folder);
            int identical = groups.Count(g => g.Status == DuplicateGuidStatus.Identical);
            StatusText = groups.Count == 0
                ? "未发现重复 GUID。"
                : $"发现 {groups.Count} 组重复 GUID：内容不一致 {different}、文件缺失 {missing}、重复文件夹 {folders}、内容一致 {identical}。";
        }
        catch (ArgumentException ex) {
            StatusText = ex.Message;
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("GUID 重复扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
        }
    }

    /// <summary>按状态严重度插入（改动/缺失在前），与引擎返回的排序一致；组间到达顺序不定，用插入排序维持列表有序。</summary>
    void InsertSorted(GuidGroupItemViewModel item) {
        int rank = RankOf(item.Group.Status);
        int lo = 0, hi = Entries.Count;
        while (lo < hi) {
            int mid = (lo + hi) / 2;
            if (RankOf(Entries[mid].Group.Status) <= rank)
                lo = mid + 1;
            else
                hi = mid;
        }
        Entries.Insert(lo, item);
    }

    static int RankOf(DuplicateGuidStatus status) => status switch {
        DuplicateGuidStatus.Different => 0,
        DuplicateGuidStatus.MissingFile => 1,
        DuplicateGuidStatus.Folder => 2,
        _ => 3,
    };
}
