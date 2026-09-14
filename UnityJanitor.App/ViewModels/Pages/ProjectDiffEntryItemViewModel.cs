using Avalonia.Media;
using UnityJanitor.Core;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>工程对比结果的展示条目（分析型模块，无勾选/删除）。</summary>
public class ProjectDiffEntryItemViewModel {
    public ProjectDiffEntry Entry { get; }
    public string GuidText => Entry.Guid;
    public string StatusText { get; }
    public IBrush StatusBrush { get; }
    public string ContentEqualText { get; }
    public IBrush? ContentEqualBrush { get; }
    public bool HasContentEqualNote => ContentEqualText.Length > 0;
    public string LineA { get; }
    public string LineB { get; }

    static readonly IBrush DangerBrush = new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38));
    static readonly IBrush WarnBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0x6D, 0x00));
    static readonly IBrush NeutralBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));

    public ProjectDiffEntryItemViewModel(ProjectDiffEntry entry) {
        Entry = entry;
        (StatusText, StatusBrush) = entry.Status switch {
            ProjectDiffStatus.Changed => ("改动过", DangerBrush),
            ProjectDiffStatus.Moved => ("移动过", WarnBrush),
            ProjectDiffStatus.OnlyInA => ("仅 A 有", NeutralBrush),
            _ => ("仅 B 有", NeutralBrush),
        };
        switch (entry.ContentEqual) {
            case true:
                ContentEqualText = "内容相同";
                ContentEqualBrush = NeutralBrush;
                break;
            case false:
                ContentEqualText = "内容不同";
                ContentEqualBrush = DangerBrush;
                break;
            default:
                ContentEqualText = "";
                ContentEqualBrush = null;
                break;
        }
        LineA = entry.RelativePathsA.Count == 0
            ? "A：（不存在）"
            : $"A：{string.Join("；", entry.RelativePathsA)}（{ByteFormat.Format(entry.SizeA)}）";
        LineB = entry.RelativePathsB.Count == 0
            ? "B：（不存在）"
            : $"B：{string.Join("；", entry.RelativePathsB)}（{ByteFormat.Format(entry.SizeB)}）";
    }
}
