using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UnityJanitor.App.Services;
using UnityJanitor.Core;
using UnityJanitor.Core.Archiving;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App.ViewModels.Pages;

public partial class ArchiveViewModel : ViewModelBase {
    public static readonly int[] DepthChoices = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };

    [ObservableProperty]
    private string _rootDirectory = "";

    [ObservableProperty]
    private int _depth = 3;

    [ObservableProperty]
    private string _outputDirectory = "";

    /// <summary>true 全部打成一个包（杂项保留）；false 每工程一个包（杂项不动）。</summary>
    [ObservableProperty]
    private bool _singleArchive;

    [ObservableProperty]
    private bool _fastestCompression;

    [ObservableProperty]
    private bool _skipCompressedAssets = true;

    /// <summary>排除清单（每行一条：目录名或文件名）。扫描时从工程的版本控制忽略规则自动补充，可手改。</summary>
    [ObservableProperty]
    private string _excludesText = string.Join("\n", ArchiveOptions.DefaultExcludes);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isArchiving;

    public bool IsBusy => IsScanning || IsArchiving;

    [ObservableProperty]
    private string _statusText = "选择要归档的根目录与输出目录后，先「扫描」再「压缩已勾选…」。";

    [ObservableProperty]
    private string _selectionSummary = "未发现工程";

    public ObservableCollection<ArchiveProjectItemViewModel> Entries { get; } = new();

    public ArchiveViewModel(UiSettings settings) {
        RootDirectory = settings.ArchiveRoot;
        OutputDirectory = settings.ArchiveOutput;
        Depth = settings.ArchiveDepth is >= 0 and <= 8 ? settings.ArchiveDepth : Depth;
        SingleArchive = settings.ArchiveSingle;
        FastestCompression = settings.ArchiveFastest;
        SkipCompressedAssets = settings.ArchiveSkipCompressed;
        if (!string.IsNullOrWhiteSpace(settings.ArchiveExcludes))
            ExcludesText = settings.ArchiveExcludes;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct) {
        if (IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(RootDirectory) || !Directory.Exists(RootDirectory)) {
            StatusText = "根目录不存在，请重新选择。";
            return;
        }

        IsScanning = true;
        StatusText = "扫描中…";
        AppLog.Info($"归档工程扫描开始：{RootDirectory}（深度 {Depth}）");
        EntryList.Clear(Entries, OnItemPropertyChanged);
        UpdateSelectionSummary();
        var progress = new Progress<ScanProgress>(p => { if (Entries.Count == 0) StatusText = p.Message; });
        try {
            var projects = await ProjectArchiver.ScanProjectsAsync(RootDirectory, Depth, progress, ct);
            foreach (var project in projects) {
                var item = new ArchiveProjectItemViewModel(project);
                item.PropertyChanged += OnItemPropertyChanged;
                Entries.Add(item);
            }

            // 排除清单：内置默认 + 各工程版本控制忽略规则中的整名规则合并（可手改）
            var merged = new HashSet<string>(ArchiveOptions.DefaultExcludes, StringComparer.OrdinalIgnoreCase);
            foreach (var project in projects.Take(8)) {
                foreach (var name in await IgnoreRules.CollectAsync(project, ct))
                    merged.Add(name);
            }
            ExcludesText = string.Join("\n", merged);

            StatusText = projects.Count == 0
                ? "未发现 Unity 工程。"
                : $"发现 {projects.Count} 个工程；排除清单已按各工程的版本控制忽略规则自动补充，可手动调整。";
        }
        catch (OperationCanceledException) {
            StatusText = "已取消扫描。";
        }
        catch (Exception ex) {
            AppLog.Error("归档工程扫描失败", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally {
            IsScanning = false;
            UpdateSelectionSummary();
        }
    }

    [RelayCommand]
    private void SelectAll() {
        foreach (var item in Entries)
            item.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection() {
        foreach (var item in Entries)
            item.IsSelected = false;
    }

    void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ArchiveProjectItemViewModel.IsSelected))
            UpdateSelectionSummary();
    }

    /// <summary>
    /// 工程发现页的交接入口：把选中的工程直接填入列表（不重扫，压缩时才遍历文件）。
    /// 返回 false 仅表示本页正忙（扫描/压缩中），交接未发生。
    /// </summary>
    public bool PrefillFromDiscovery(IReadOnlyList<string> projectPaths) {
        if (IsBusy)
            return false;
        AppLog.Info($"工程发现交接：{projectPaths.Count} 个工程进入归档列表");
        EntryList.Clear(Entries, OnItemPropertyChanged);
        foreach (var path in projectPaths) {
            var item = new ArchiveProjectItemViewModel(path);
            item.PropertyChanged += OnItemPropertyChanged;
            Entries.Add(item);
        }
        StatusText = $"已带入 {projectPaths.Count} 个工程（来自工程发现页），确认输出目录后点击「压缩已勾选…」。";
        UpdateSelectionSummary();
        return true;
    }

    void UpdateSelectionSummary() {
        var selected = Entries.Where(i => i.IsSelected).ToList();
        SelectionSummary = Entries.Count == 0
            ? "未发现工程"
            : selected.Count == 0
                ? "未勾选任何工程"
                : $"已勾选 {selected.Count}/{Entries.Count} 个工程";
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ArchiveAsync(CancellationToken ct) {
        if (IsBusy)
            return;
        var selected = Entries.Where(i => i.IsSelected).Select(i => i.Path).ToList();
        if (selected.Count == 0) {
            StatusText = "请先勾选要归档的工程。";
            return;
        }
        if (string.IsNullOrWhiteSpace(OutputDirectory)) {
            StatusText = "请先填写输出目录（显式指定，不提供默认位置）。";
            return;
        }

        IsArchiving = true;
        StatusText = "正在压缩…";
        var options = new ArchiveOptions {
            Excludes = ExcludesText.Split('\n').Select(s => s.Trim())
                .Where(s => s.Length > 0).ToList(),
            SingleArchive = SingleArchive,
            OutputDirectory = OutputDirectory,
            FastestCompression = FastestCompression,
            SkipCompressedAssets = SkipCompressedAssets,
        };
        var progress = new Progress<ArchiveProgress>(p =>
            StatusText = $"正在压缩（{p.FilesDone}/{p.FilesTotal} 个文件，{ByteFormat.Format(p.BytesDone)}/{ByteFormat.Format(p.BytesTotal)}）：{p.CurrentPath}");
        try {
            var results = await ProjectArchiver.ArchiveAsync(selected, RootDirectory, options, progress, ct);
            long original = results.Sum(r => r.OriginalBytes);
            long archived = results.Sum(r => r.ArchiveBytes);
            var ratio = original > 0 ? (double)archived / original : 0;
            var summary = results.Count == 1
                ? $"已生成 {results[0].ArchivePath}"
                : $"已生成 {results.Count} 个归档（输出目录内）";
            StatusText = $"{summary}：{results.Sum(r => r.FileCount)} 个文件，" +
                         $"{ByteFormat.Format(original)} → {ByteFormat.Format(archived)}（压缩比 {ratio:P0}），" +
                         $"耗时 {results.Max(r => r.Elapsed).TotalSeconds:F1}s。";
            // 读取失败被跳过的文件不再无声消失：归档不可复原损坏，缺口必须可见
            if (results.Any(r => r.SkippedFiles.Count > 0)) {
                var first = results.First(r => r.SkippedFiles.Count > 0).SkippedFiles[0];
                StatusText += $" 注意：{results.Sum(r => r.SkippedFiles.Count)} 个文件读取失败未入包（首个：{first}）。";
            }
            // 超 4GB 的 zip 必为 Zip64，资源管理器不支持——提前说明，避免"生成的包打不开"误会
            if (results.Any(r => r.ArchiveBytes > 4L * 1024 * 1024 * 1024))
                StatusText += " 注意：归档超过 4GB（Zip64），资源管理器无法直接打开，请用 7-Zip 等工具解压。";
        }
        catch (OperationCanceledException) {
            StatusText = "已取消压缩；已生成的 zip 保留（时间戳不冲突可重新执行）。";
        }
        catch (Exception ex) {
            AppLog.Error("归档压缩失败", ex);
            StatusText = $"压缩失败：{ex.Message}";
        }
        finally {
            IsArchiving = false;
        }
    }
}
