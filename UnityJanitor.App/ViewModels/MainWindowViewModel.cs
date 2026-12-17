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
        var discovery = new ProjectDiscoveryViewModel(settings);
        var library = new LibraryCleanerViewModel(settings);
        var build = new BuildScanViewModel(settings);
        var guid = new GuidScanViewModel(settings);
        var diff = new ProjectDiffViewModel(settings);
        var linker = new DuplicateLinkViewModel(settings);
        var archive = new ArchiveViewModel(settings);
        var patch = new PatchViewModel(settings);
        var about = new AboutViewModel();
        NavItems = new List<NavItem> {
            new("工程发现", discovery),
            new("Library 清理", library),
            new("打包目录扫描", build),
            new("GUID 重复扫描", guid),
            new("工程对比", diff),
            new("重复文件 → 硬链接", linker),
            new("归档压缩", archive),
            new("差分包", patch),
            new("关于", about),
        };
        // 工程发现是「先扫一下再决定」的入口：交接目标与导航回调在此装配，页面 VM 互不感知
        discovery.AttachHandoff(
            library, archive,
            title => CurrentNavItem = NavItems.FirstOrDefault(n => n.Title == title));
        CurrentNavItem = NavItems[0];
    }

    /// <summary>退出前收集各页面参数持久化。</summary>
    public UiSettings CollectSettings() {
        var discovery = NavItems.Select(i => i.Page).OfType<ProjectDiscoveryViewModel>().FirstOrDefault();
        var library = NavItems.Select(i => i.Page).OfType<LibraryCleanerViewModel>().FirstOrDefault();
        var build = NavItems.Select(i => i.Page).OfType<BuildScanViewModel>().FirstOrDefault();
        var guid = NavItems.Select(i => i.Page).OfType<GuidScanViewModel>().FirstOrDefault();
        var diff = NavItems.Select(i => i.Page).OfType<ProjectDiffViewModel>().FirstOrDefault();
        var linker = NavItems.Select(i => i.Page).OfType<DuplicateLinkViewModel>().FirstOrDefault();
        var archive = NavItems.Select(i => i.Page).OfType<ArchiveViewModel>().FirstOrDefault();
        var patch = NavItems.Select(i => i.Page).OfType<PatchViewModel>().FirstOrDefault();
        return new UiSettings {
            DiscoveryRoot = discovery?.RootDirectory ?? "",
            DiscoveryDepth = discovery?.Depth ?? 4,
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
            PatchOld = patch?.OldRoot ?? "",
            PatchNew = patch?.NewRoot ?? "",
            PatchOutput = patch?.OutputDirectory ?? "",
            PatchSkipCompressed = patch?.SkipCompressedAssets ?? true,
            PatchFastest = patch?.FastestCompression ?? false,
        };
    }

    partial void OnCurrentNavItemChanged(NavItem? value) => OnPropertyChanged(nameof(CurrentPage));
}
