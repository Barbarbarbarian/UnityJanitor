using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class ArchivePage : UserControl {
    public ArchivePage() => InitializeComponent();

    private void OnBrowseRootClick(object? sender, RoutedEventArgs e) =>
        Browse("选择要扫描 Unity 工程的根目录", (vm, path) => vm.RootDirectory = path);

    private void OnBrowseOutputClick(object? sender, RoutedEventArgs e) =>
        Browse("选择归档 zip 的输出目录", (vm, path) => vm.OutputDirectory = path);

    private async void Browse(string title, Action<ArchiveViewModel, string> apply) {
        if (DataContext is not ArchiveViewModel vm)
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
