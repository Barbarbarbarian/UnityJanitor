using CommunityToolkit.Mvvm.ComponentModel;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class ArchiveProjectItemViewModel : ViewModelBase {
    [ObservableProperty]
    private bool _isSelected = true;

    public string Name { get; }
    public string Path { get; }

    public ArchiveProjectItemViewModel(string projectPath) {
        Path = projectPath;
        Name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(projectPath));
    }
}
