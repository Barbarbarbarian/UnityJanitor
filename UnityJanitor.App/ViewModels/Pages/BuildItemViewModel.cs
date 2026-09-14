using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.Core;
using UnityJanitor.Core.BuildScanning;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class BuildItemViewModel : ViewModelBase {
    [ObservableProperty]
    private bool _isSelected;

    public UnityBuildEntry Entry { get; }
    public string ProductText { get; }
    public string SizeText { get; }
    public string DetailText { get; }

    public BuildItemViewModel(UnityBuildEntry entry) {
        Entry = entry;
        ProductText = entry.UnityVersion is { Length: > 0 } version
            ? $"{entry.ProductName}（Unity {version}）"
            : $"{entry.ProductName}（未知 Unity 版本）";
        SizeText = ByteFormat.Format(entry.SizeBytes);
        DetailText = $"{entry.BuildPath} · 最后修改 {entry.LastWriteTime:yyyy-MM-dd HH:mm}";
    }

    [RelayCommand]
    private void OpenBuild() {
        if (Directory.Exists(Entry.BuildPath))
            Process.Start(new ProcessStartInfo { FileName = Entry.BuildPath, UseShellExecute = true });
    }
}
