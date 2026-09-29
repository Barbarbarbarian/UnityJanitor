using System.Text.Json;

namespace UnityJanitor.App.Services;

/// <summary>跨会话记住的界面参数（各页根目录、深度、勾选项），存于 %APPDATA%\UnityJanitor。</summary>
public sealed record UiSettings(
    string DiscoveryRoot = "",
    int DiscoveryDepth = 4,
    string LibraryRoot = "",
    int LibraryDepth = 3,
    bool LibraryIncludeTemp = true,
    bool LibraryIncludeLogs = true,
    bool LibraryIncludeObj = true,
    bool LibraryIncludeUserSettings = true,
    string BuildRoot = "",
    int BuildDepth = 3,
    string GuidRoot = "",
    string DiffRootA = "",
    string DiffRootB = "",
    string LinkerRoot = "",
    string ArchiveRoot = "",
    string ArchiveOutput = "",
    int ArchiveDepth = 3,
    bool ArchiveSingle = false,
    bool ArchiveFastest = false,
    bool ArchiveSkipCompressed = true,
    string ArchiveExcludes = "",
    string PatchOld = "",
    string PatchNew = "",
    string PatchOutput = "",
    bool PatchSkipCompressed = true,
    bool PatchFastest = false);

public static class SettingsStore {
    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "UnityJanitor",
        "settings.json");

    public static UiSettings Load() {
        try {
            if (!File.Exists(FilePath))
                return new UiSettings();
            return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(FilePath)) ?? new UiSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // 设置文件损坏/不可读时回退默认值，不阻塞启动
            return new UiSettings();
        }
    }

    public static void Save(UiSettings settings) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch {
            // 设置非关键数据，写入失败不打扰用户
        }
    }
}
