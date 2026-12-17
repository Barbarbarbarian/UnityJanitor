using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class DuplicateLinkPage : UserControl {
    public DuplicateLinkPage() => InitializeComponent();

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not DuplicateLinkViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择要扫描重复文件的根目录");
        if (path is not null)
            vm.RootDirectory = path;
    }
}
