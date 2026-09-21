using Avalonia;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App;

internal static class Program {
    [STAThread]
    public static void Main(string[] args) {
        AppLog.Init();
        AppLog.Info($"启动 UnityJanitor v{typeof(Program).Assembly.GetName().Version}");
        // 非 UI 线程的硬异常：进程即将退出，崩溃报告是唯一遗物
        AppDomain.CurrentDomain.UnhandledException += (_, e)
            => AppLog.Crash("AppDomain 未处理异常", (Exception)e.ExceptionObject);
        // fire-and-forget 任务的静默异常：记录并标记已观察，进程继续运行
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => {
            AppLog.Error("后台任务未观察异常", e.Exception);
            e.SetObserved();
        };
        try {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex) {
            AppLog.Crash("主入口异常", ex);
            throw;
        }
        AppLog.Info("正常退出");
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
