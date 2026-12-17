using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class ProjectDiscoveryPage : UserControl {
    public ProjectDiscoveryPage() => InitializeComponent();

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ProjectDiscoveryViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择要盘点的根目录");
        if (path is not null)
            vm.RootDirectory = path;
    }
}
