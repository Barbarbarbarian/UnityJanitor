using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class PatchPage : UserControl {
    public PatchPage() => InitializeComponent();

    private void OnBrowseOldClick(object? sender, RoutedEventArgs e) =>
        Browse("选择旧目录（基线）", (vm, path) => vm.OldRoot = path);

    private void OnBrowseNewClick(object? sender, RoutedEventArgs e) =>
        Browse("选择新目录（当前版本）", (vm, path) => vm.NewRoot = path);

    private void OnBrowseOutputClick(object? sender, RoutedEventArgs e) =>
        Browse("选择差分包的输出目录", (vm, path) => vm.OutputDirectory = path);

    private async void Browse(string title, Action<PatchViewModel, string> apply) {
        if (DataContext is not PatchViewModel vm)
            return;
        var picker = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (picker is null)
            return;
        var folders = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions {
            Title = title,
            AllowMultiple = false,
        });
        // Windows 上取消对话框会返回一个相对 URI 的假条目，需排除
        if (folders.Count > 0 && folders[0].Path.IsAbsoluteUri)
            apply(vm, folders[0].Path.LocalPath);
    }
}
