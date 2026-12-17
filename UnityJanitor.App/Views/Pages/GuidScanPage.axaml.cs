using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class GuidScanPage : UserControl {
    public GuidScanPage() => InitializeComponent();

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not GuidScanViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择 Unity 工程根目录（包含 Assets 的文件夹）");
        if (path is not null)
            vm.RootDirectory = path;
    }
}
