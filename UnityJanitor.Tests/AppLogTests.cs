using UnityJanitor.Core.Logging;
using Xunit;

namespace UnityJanitor.Tests;

public class AppLogTests : IDisposable {
    readonly string _dir;

    public AppLogTests() {
        _dir = Path.Combine(Path.GetTempPath(), "UnityJanitorLogTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        AppLog.SetDirectory(_dir);
    }

    public void Dispose() {
        try { Directory.Delete(_dir, true); } catch { /* 忽略清理失败 */ }
    }

    [Fact]
    public void Info_WritesTimestampedLine() {
        AppLog.Info("扫描开始：D:\\Projects");

        var file = Path.Combine(_dir, $"unityjanitor-{DateTime.Now:yyyyMMdd}.log");
        Assert.True(File.Exists(file));
        var content = File.ReadAllText(file);
        Assert.Contains("[INFO ] 扫描开始：D:\\Projects", content);
        Assert.Matches(@"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}", content);
    }

    [Fact]
    public void Error_IncludesExceptionTypeAndStack() {
        AppLog.Error("扫描失败", new InvalidOperationException("boom") {
            Source = "test",
        });

        var file = Path.Combine(_dir, $"unityjanitor-{DateTime.Now:yyyyMMdd}.log");
        var content = File.ReadAllText(file);
        Assert.Contains("[ERROR] 扫描失败", content);
        Assert.Contains("InvalidOperationException: boom", content);
    }

    [Fact]
    public void Crash_WritesStandaloneReport() {
        AppLog.Crash("UI 线程", new NullReferenceException("null!"));

        var crashFiles = Directory.GetFiles(_dir, "crash-*.log");
        var report = Assert.Single(crashFiles);
        var content = File.ReadAllText(report);
        Assert.Contains("上下文: UI 线程", content);
        Assert.Contains("NullReferenceException", content);
        // 当日日志里同步留标记行
        var daily = File.ReadAllText(Path.Combine(_dir, $"unityjanitor-{DateTime.Now:yyyyMMdd}.log"));
        Assert.Contains("[CRASH]", daily);
    }

    [Fact]
    public void Cleanup_RemovesExpiredLogs_KeepsFresh() {
        var old = Path.Combine(_dir, "unityjanitor-20200101.log");
        File.WriteAllText(old, "old");
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        var fresh = Path.Combine(_dir, $"unityjanitor-{DateTime.Now:yyyyMMdd}.log");
        File.WriteAllText(fresh, "fresh");

        AppLog.CleanupOldFiles(_dir, keepDays: 14);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }
}
