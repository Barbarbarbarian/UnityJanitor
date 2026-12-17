using Avalonia.Controls;
using Avalonia.Interactivity;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class PatchPage : UserControl {
    public PatchPage() => InitializeComponent();

    private async void OnBrowseOldClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not PatchViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择旧目录（基线）");
        if (path is not null)
            vm.OldRoot = path;
    }

    private async void OnBrowseNewClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not PatchViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择新目录（当前版本）");
        if (path is not null)
            vm.NewRoot = path;
    }

    private async void OnBrowseOutputClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not PatchViewModel vm)
            return;
        var path = await FolderPicker.BrowseAsync(this, "选择差分包的输出目录");
        if (path is not null)
            vm.OutputDirectory = path;
    }
}
