using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class ProjectDiffPage : UserControl {
    public ProjectDiffPage() => InitializeComponent();

    private async void OnBrowseAClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ProjectDiffViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择工程 A 的根目录（包含 Assets 的文件夹）");
        if (path is not null)
            vm.RootA = path;
    }

    private async void OnBrowseBClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ProjectDiffViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择工程 B 的根目录（包含 Assets 的文件夹）");
        if (path is not null)
            vm.RootB = path;
    }
}
