using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.Core.MetaScanning;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>重复 GUID 组内单个资源行：打开文件/目录与内容预览。</summary>
public partial class GuidAssetItemViewModel : ViewModelBase {
    // Avalonia/Skia 能解码的常用图片格式
    static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico",
    };
    // 文本类预览范围：资源序列化文件（.asset/.prefab/.unity 等）本质是 YAML 文本
    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".txt", ".cs", ".js", ".ts", ".json", ".xml", ".md", ".yaml", ".yml", ".shader",
        ".cginc", ".hlsl", ".glsl", ".asset", ".prefab", ".unity", ".mat", ".anim",
        ".controller", ".log", ".ini", ".cfg", ".html", ".css",
    };
    const int TextPreviewChars = 4096;

    [ObservableProperty]
    private bool _isPreviewOpen;

    [ObservableProperty]
    private IImage? _previewImage;

    [ObservableProperty]
    private string? _previewText;

    bool _previewLoaded;

    public string FilePath { get; }
    public bool Exists { get; }
    public bool IsFolder { get; }
    public bool CanOpenFile => Exists && !IsFolder;
    public bool IsPreviewable { get; }
    public string DisplayText { get; }

    public GuidAssetItemViewModel(GuidAssetInfo info) {
        FilePath = info.AssetPath;
        Exists = info.Exists;
        IsFolder = info.IsFolder;
        var extension = Path.GetExtension(FilePath);
        IsPreviewable = CanOpenFile &&
                        (ImageExtensions.Contains(extension) || TextExtensions.Contains(extension));
        DisplayText = Exists ? FilePath : $"{FilePath}（文件缺失）";
    }

    [RelayCommand]
    private void OpenFile() {
        if (File.Exists(FilePath))
            Process.Start(new ProcessStartInfo { FileName = FilePath, UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenFolder() {
        if (!OperatingSystem.IsWindows())
            return;
        // /select 在父目录中定位并选中文件，比单纯打开目录更便于区分多个重复项
        if (File.Exists(FilePath))
            Process.Start("explorer.exe", $" /select,\"{FilePath}\"");
        else if (Path.GetDirectoryName(FilePath) is { } dir && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    [RelayCommand]
    private void TogglePreview() {
        IsPreviewOpen = !IsPreviewOpen;
        if (IsPreviewOpen && !_previewLoaded) {
            _previewLoaded = true;
            LoadPreview();
        }
    }

    void LoadPreview() {
        var extension = Path.GetExtension(FilePath);
        try {
            if (ImageExtensions.Contains(extension)) {
                using var stream = File.OpenRead(FilePath);
                // 解码为 400px 宽缩略图，避免几 MB 的原图整张载入内存
                PreviewImage = Bitmap.DecodeToWidth(stream, 400);
            }
            else if (TextExtensions.Contains(extension)) {
                using var reader = new StreamReader(FilePath);
                var buffer = new char[TextPreviewChars];
                int read = reader.Read(buffer, 0, buffer.Length);
                PreviewText = read < TextPreviewChars
                    ? new string(buffer, 0, read)
                    : $"{new string(buffer)}\n…（文件过大，仅显示开头部分）";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            PreviewText = $"无法读取文件：{ex.Message}";
        }
        catch (Exception) {
            // 图片解码失败等格式问题
            PreviewText = "无法预览此文件。";
        }
    }
}
