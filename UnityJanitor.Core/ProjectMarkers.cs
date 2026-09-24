namespace UnityJanitor.Core;

/// <summary>
/// Unity 工程根目录判定的单一事实源：Assets + (Packages | ProjectSettings)。
/// 与 Library 是否存在无关——从未打开过的工程同样成立。
/// LibraryCleaner 与 ProjectFinder 共用，勿再各写一份。
/// </summary>
internal static class ProjectMarkers {
    public static bool IsUnityProject(string dir) {
        if (!Directory.Exists(Path.Combine(dir, "Assets")))
            return false;
        return Directory.Exists(Path.Combine(dir, "Packages"))
            || Directory.Exists(Path.Combine(dir, "ProjectSettings"));
    }
}
