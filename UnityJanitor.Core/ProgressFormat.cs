namespace UnityJanitor.Core;

/// <summary>
/// 进度百分比口径（CLI 与 GUI 共用）：封顶 99——整除进位成 100% 而活还没干完，比没有百分比更误导；
/// 干完则如实 100。单点维护防止两端口径漂移。
/// </summary>
public static class ProgressFormat {
    public static int Percent(int done, int total) =>
        total <= 0 ? 0 : done >= total ? 100 : Math.Min(99, done * 100 / total);
}
