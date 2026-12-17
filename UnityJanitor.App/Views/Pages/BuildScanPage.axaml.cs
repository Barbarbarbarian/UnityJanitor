using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class BuildScanPage : UserControl {
    public BuildScanPage() => InitializeComponent();

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not BuildScanViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择打包产物所在的目录");
        if (path is not null)
            vm.RootDirectory = path;
    }
}
