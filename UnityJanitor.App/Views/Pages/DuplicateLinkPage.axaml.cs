using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.Views.Pages;

public partial class DuplicateLinkPage : UserControl {
    public DuplicateLinkPage() => InitializeComponent();

    private async void OnBrowseClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not DuplicateLinkViewModel vm)
            return;
        var picker = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (picker is null)
            return;
        var folders = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions {
            Title = "选择要扫描重复文件的根目录",
            AllowMultiple = false,
        });
        // Windows 上取消对话框会返回一个相对 URI 的假条目，需排除
        if (folders.Count > 0 && folders[0].Path.IsAbsoluteUri)
            vm.RootDirectory = folders[0].Path.LocalPath;
    }
}
