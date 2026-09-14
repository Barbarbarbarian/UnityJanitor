using Avalonia.Media;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>重复 GUID 组的展示条目（分析型模块，无勾选/删除）。</summary>
public class GuidGroupItemViewModel {
    public DuplicateGuidGroup Group { get; }
    public string GuidText => Group.Guid;
    public string StatusText { get; }
    public IBrush StatusBrush { get; }
    public string CountText { get; }
    public IReadOnlyList<string> AssetLines { get; }

    static readonly IBrush DangerBrush = new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38));
    static readonly IBrush WarnBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0x6D, 0x00));
    static readonly IBrush NeutralBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));

    public GuidGroupItemViewModel(DuplicateGuidGroup group) {
        Group = group;
        (StatusText, StatusBrush) = group.Status switch {
            DuplicateGuidStatus.Different => ("内容不一致", DangerBrush),
            DuplicateGuidStatus.MissingFile => ("对应文件缺失", WarnBrush),
            DuplicateGuidStatus.Folder => ("是文件夹", NeutralBrush),
            _ => ("内容一致", NeutralBrush),
        };
        CountText = $"{group.Assets.Count} 个资源";
        AssetLines = group.Assets
            .Select(a => a.Exists ? a.AssetPath : $"{a.AssetPath}（文件缺失）")
            .ToList();
    }
}
