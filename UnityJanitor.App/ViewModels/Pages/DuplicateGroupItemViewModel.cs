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
    /// <summary>排除已是硬链接成员后的真实可节省字节（列表排序与勾选统计都用它）。</summary>
    public long SavableBytes => Group.SavableBytes;
    public IReadOnlyList<string> PathLines { get; }

    public DuplicateGroupItemViewModel(DuplicateFileGroup group) {
        Group = group;
        HashText = group.Hash.Length > 8 ? group.Hash[..8] + "…" : group.Hash;
        CountText = $"{group.Paths.Count} 个文件";
        SavableText = group.SavableBytes > 0
            ? $"可省 {ByteFormat.Format(group.SavableBytes)}"
            : "已是硬链接";
        PathLines = group.Paths
            .Select((path, index) => (index == 0 ? "保留：" : "替换：") + path)
            .ToList();
    }
}
