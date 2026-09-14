using CommunityToolkit.Mvvm.ComponentModel;
using UnityJanitor.App.ViewModels.Pages;

namespace UnityJanitor.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase {
    public IReadOnlyList<NavItem> NavItems { get; }

    [ObservableProperty]
    private NavItem? _currentNavItem;

    public ViewModelBase? CurrentPage => CurrentNavItem?.Page;

    public MainWindowViewModel() {
        NavItems = new List<NavItem> {
            new("Library 清理", new LibraryCleanerViewModel()),
            new("GUID 重复扫描", new PlaceholderPageViewModel(
                "GUID 重复扫描",
                "此功能将在阶段二提供：扫描 Assets 下 .meta 文件的 GUID 冲突，并判断重复资源的内容是否一致。")),
            new("工程对比", new PlaceholderPageViewModel(
                "工程对比",
                "此功能将在阶段二提供：按 GUID 对比两个 Unity 工程的资源差异（仅一方有 / 路径改变 / 内容改变）。")),
            new("重复文件 → 硬链接", new PlaceholderPageViewModel(
                "重复文件 → 硬链接",
                "此功能将在阶段三提供：查找内容重复的文件并转换为 NTFS 硬链接以释放磁盘空间。")),
        };
        CurrentNavItem = NavItems[0];
    }

    partial void OnCurrentNavItemChanged(NavItem? value) => OnPropertyChanged(nameof(CurrentPage));
}
