using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using UnityJanitor.App.ViewModels;
using UnityJanitor.App.Views;
using UnityJanitor.Core.Logging;

namespace UnityJanitor.App;

public partial class App : Application {
    public override void Initialize() {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted() {
        // UI 线程未处理异常（含 async void 事件处理器的续体）：留崩溃报告后继续运行。
        // UI 异常多数不致命，整个工具崩掉换不来任何好处。
        Dispatcher.UIThread.UnhandledException += (_, e) => {
            AppLog.Crash("UI 线程未处理异常（已恢复）", e.Exception);
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel() };
        base.OnFrameworkInitializationCompleted();
    }
}
