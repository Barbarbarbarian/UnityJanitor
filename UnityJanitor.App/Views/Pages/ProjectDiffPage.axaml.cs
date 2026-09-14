using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class ProjectDiffPage : UserControl {
    public ProjectDiffPage() => InitializeComponent();

    private void OnBrowseAClick(object? sender, RoutedEventArgs e) =>
        Browse("选择工程 A 的根目录（包含 Assets 的文件夹）", (vm, path) => vm.RootA = path);

    private void OnBrowseBClick(object? sender, RoutedEventArgs e) =>
        Browse("选择工程 B 的根目录（包含 Assets 的文件夹）", (vm, path) => vm.RootB = path);

    private async void Browse(string title, Action<ProjectDiffViewModel, string> apply) {
        if (DataContext is not ProjectDiffViewModel vm)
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
