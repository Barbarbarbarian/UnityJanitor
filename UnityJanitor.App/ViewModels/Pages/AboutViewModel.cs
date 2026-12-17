using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UnityJanitor.App.ViewModels.Pages;

/// <summary>关于页：纯展示（版本、开源地址、许可），无参数无状态。</summary>
public partial class AboutViewModel : ViewModelBase {
    public string VersionText { get; }

    public AboutViewModel() {
        // Publish.ps1 发布时注入 -p:Version，本地开发时回落 Directory.Build.props 的 0.1.0
        VersionText = Assembly.GetEntryAssembly()?.GetName().Version is { } v
            ? $"版本 {v.Major}.{v.Minor}.{v.Build}"
            : "版本未知";
    }

    [RelayCommand]
    private void OpenRepository() =>
        Process.Start(new ProcessStartInfo { FileName = RepositoryUrl, UseShellExecute = true });

    public const string RepositoryUrl = "https://github.com/Barbarbarbarian/UnityJanitor";
}
