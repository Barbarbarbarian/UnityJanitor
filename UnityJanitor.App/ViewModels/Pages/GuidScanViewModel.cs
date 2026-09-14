using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.MetaScanning;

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
        Entries.Clear();
        var progress = new Progress<ScanProgress>(p => StatusText = p.Message);
        try {
            var groups = await GuidDuplicateScanner.ScanAsync(RootDirectory, progress, ct);
            foreach (var group in groups)
                Entries.Add(new GuidGroupItemViewModel(group));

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
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
        }
    }
}
