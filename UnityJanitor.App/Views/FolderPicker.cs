using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace UnityJanitor.App.Views;

/// <summary>
/// 目录选择对话框的统一封装，全部页面的「浏览…」共用。
/// Windows 上取消对话框会返回一个相对 URI 的假条目——这个坑的排除逻辑只写在这一处，不再逐页复制。
/// </summary>
public static class FolderPicker {
    /// <summary>打开目录选择对话框；返回所选绝对路径，取消或无 StorageProvider 时返回 null。</summary>
    public static async Task<string?> BrowseAsync(Control owner, string title) {
        var picker = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (picker is null)
            return null;
        var folders = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions {
            Title = title,
            AllowMultiple = false,
        });
        return folders.Count > 0 && folders[0].Path.IsAbsoluteUri
            ? folders[0].Path.LocalPath
            : null;
    }
}
