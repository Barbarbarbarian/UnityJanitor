using CommunityToolkit.Mvvm.ComponentModel;
using UnityJanitor.Core;
using UnityJanitor.Core.LibraryCleaning;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class LibraryItemViewModel : ViewModelBase {
    [ObservableProperty]
    private bool _isSelected;

    public ProjectCleanEntry Entry { get; }
    public string ProjectPath => Entry.ProjectPath;
    public long TotalSizeBytes => Entry.TotalSizeBytes;
    public string SizeText { get; }
    public string DetailText { get; }

    public LibraryItemViewModel(ProjectCleanEntry entry) {
        Entry = entry;
        var parts = new List<string> { $"Library {ByteFormat.Format(entry.LibrarySizeBytes)}" };
        foreach (var extra in entry.ExtraFolders)
            parts.Add($"{LibraryCleanOptions.GetFolderName(extra.Kind)} {ByteFormat.Format(extra.SizeBytes)}");
        parts.Add($"最后修改 {entry.LastWriteTime:yyyy-MM-dd HH:mm}");
        SizeText = ByteFormat.Format(entry.TotalSizeBytes);
        DetailText = string.Join(" · ", parts);
    }
}
