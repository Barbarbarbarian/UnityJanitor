using CommunityToolkit.Mvvm.ComponentModel;
using UnityJanitor.App.Services;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase {
    public IReadOnlyList<NavItem> NavItems { get; }

    [ObservableProperty]
    private NavItem? _currentNavItem;

    public ViewModelBase? CurrentPage => CurrentNavItem?.Page;

    public MainWindowViewModel() {
        var settings = SettingsStore.Load();
        NavItems = new List<NavItem> {
            new("Library 清理", new LibraryCleanerViewModel(settings)),
            new("打包目录扫描", new BuildScanViewModel(settings)),
            new("GUID 重复扫描", new GuidScanViewModel(settings)),
            new("工程对比", new ProjectDiffViewModel(settings)),
            new("重复文件 → 硬链接", new DuplicateLinkViewModel(settings)),
            new("归档压缩", new ArchiveViewModel(settings)),
        };
        CurrentNavItem = NavItems[0];
    }

    /// <summary>退出前收集各页面参数持久化。</summary>
    public UiSettings CollectSettings() {
        var library = NavItems.Select(i => i.Page).OfType<LibraryCleanerViewModel>().FirstOrDefault();
        var build = NavItems.Select(i => i.Page).OfType<BuildScanViewModel>().FirstOrDefault();
        var guid = NavItems.Select(i => i.Page).OfType<GuidScanViewModel>().FirstOrDefault();
        var diff = NavItems.Select(i => i.Page).OfType<ProjectDiffViewModel>().FirstOrDefault();
        var linker = NavItems.Select(i => i.Page).OfType<DuplicateLinkViewModel>().FirstOrDefault();
        var archive = NavItems.Select(i => i.Page).OfType<ArchiveViewModel>().FirstOrDefault();
        return new UiSettings {
            LibraryRoot = library?.RootDirectory ?? "",
            LibraryDepth = library?.Depth ?? 3,
            LibraryIncludeTemp = library?.IncludeTemp ?? true,
            LibraryIncludeLogs = library?.IncludeLogs ?? true,
            LibraryIncludeObj = library?.IncludeObj ?? true,
            LibraryIncludeUserSettings = library?.IncludeUserSettings ?? true,
            BuildRoot = build?.RootDirectory ?? "",
            BuildDepth = build?.Depth ?? 3,
            GuidRoot = guid?.RootDirectory ?? "",
            DiffRootA = diff?.RootA ?? "",
            DiffRootB = diff?.RootB ?? "",
            LinkerRoot = linker?.RootDirectory ?? "",
            ArchiveRoot = archive?.RootDirectory ?? "",
            ArchiveOutput = archive?.OutputDirectory ?? "",
            ArchiveDepth = archive?.Depth ?? 3,
            ArchiveSingle = archive?.SingleArchive ?? false,
            ArchiveFastest = archive?.FastestCompression ?? false,
            ArchiveSkipCompressed = archive?.SkipCompressedAssets ?? true,
            ArchiveExcludes = archive?.ExcludesText ?? "",
        };
    }

    partial void OnCurrentNavItemChanged(NavItem? value) => OnPropertyChanged(nameof(CurrentPage));
}
