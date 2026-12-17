using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class ArchivePage : UserControl {
    public ArchivePage() => InitializeComponent();

    private async void OnBrowseRootClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ArchiveViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择要扫描 Unity 工程的根目录");
        if (path is not null)
            vm.RootDirectory = path;
    }

    private async void OnBrowseOutputClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ArchiveViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择归档 zip 的输出目录");
        if (path is not null)
            vm.OutputDirectory = path;
    }
}
