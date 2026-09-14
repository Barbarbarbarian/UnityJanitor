using CommunityToolkit.Mvvm.ComponentModel;
using UnityJanitor.Core;
using UnityJanitor.Core.DuplicateLinking;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>重复文件组的展示条目：勾选以组为单位，链接时每组保留路径最靠前的一个。</summary>
public partial class DuplicateGroupItemViewModel : ViewModelBase {
    [ObservableProperty]
    private bool _isSelected;

    public DuplicateFileGroup Group { get; }
    public string HashText { get; }
    public string CountText { get; }
    public string SavableText { get; }
    public IReadOnlyList<string> PathLines { get; }

    public DuplicateGroupItemViewModel(DuplicateFileGroup group) {
        Group = group;
        HashText = group.Hash.Length > 8 ? group.Hash[..8] + "…" : group.Hash;
        CountText = $"{group.Paths.Count} 个文件";
        SavableText = $"可省 {ByteFormat.Format((group.Paths.Count - 1) * group.FileSize)}";
        PathLines = group.Paths
            .Select((path, index) => (index == 0 ? "保留：" : "替换：") + path)
            .ToList();
    }
}
