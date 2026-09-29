using Avalonia.Media;
using UnityJanitor.Core;
using UnityJanitor.Core.PatchPackaging;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>差分包分析条目：新增/修改会进包；「仅旧目录有」是提示项（解压覆盖删不掉，不进包）。</summary>
public class PatchItemViewModel {
    public string RelativePath { get; }
    public string StatusText { get; }
    public IBrush StatusBrush { get; }
    public string SizeText { get; }

    static readonly IBrush DangerBrush = new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38));
    static readonly IBrush AddBrush = new SolidColorBrush(Color.FromRgb(0x2D, 0x7D, 0x32));
    static readonly IBrush NeutralBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));

    public PatchItemViewModel(PatchFileEntry entry) {
        RelativePath = entry.RelativePath;
        SizeText = ByteFormat.Format(entry.SizeBytes);
        (StatusText, StatusBrush) = entry.Status switch {
            PatchFileStatus.Added => ("新增", AddBrush),
            _ => ("修改", DangerBrush),
        };
    }

    public PatchItemViewModel(string removedPath) {
        RelativePath = removedPath;
        StatusText = "仅旧目录有";
        StatusBrush = NeutralBrush;
        SizeText = "";
    }
}
