using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.Core;
using UnityJanitor.Core.ProjectDiscovery;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class ProjectDiscoveryItemViewModel : ViewModelBase {
    [ObservableProperty]
    private bool _isSelected;

    public DiscoveredProject Project { get; }
    public string ProjectPath => Project.ProjectPath;
    public string VersionText { get; }
    public string LibraryText { get; }
    public string VcsText { get; }
    public string DetailText { get; }

    public ProjectDiscoveryItemViewModel(DiscoveredProject project) {
        Project = project;
        VersionText = project.UnityVersion is { } version ? $"Unity {version}" : "Unity 版本未知";
        LibraryText = project.LibrarySizeBytes is { } size
            ? $"Library {ByteFormat.Format(size)}"
            : project.HasLibrary ? "有 Library" : "无 Library（从未打开）";
        var vcs = new List<string>(2);
        if (project.HasSvn) vcs.Add("SVN");
        if (project.HasGit) vcs.Add("Git");
        VcsText = vcs.Count > 0 ? string.Join("+", vcs) : "无版本控制";
        var lastWrite = project.AssetsLastWriteTime == DateTime.MinValue
            ? "未知"
            : project.AssetsLastWriteTime.ToString("yyyy-MM-dd HH:mm");
        // 版本号已缀在路径后面（第一行），详情行不再重复
        DetailText = $"{LibraryText} · {VcsText} · Assets 最后写入 {lastWrite}";
    }

    [RelayCommand]
    private void OpenProject() {
        if (Directory.Exists(Project.ProjectPath))
            Process.Start(new ProcessStartInfo { FileName = Project.ProjectPath, UseShellExecute = true });
    }
}
