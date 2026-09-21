namespace UnityJanitor.Core.Logging;

/// <summary>
/// 最小文件日志：按日一个文件追加写，启动时清理过期日志，崩溃时另写独立崩溃报告。
/// 所有写入静默失败——日志系统绝不能反过来拖垮主程序。
/// </summary>
public static class AppLog {
    static readonly object Gate = new();
    static string _directory = DefaultDirectory();

    public static string Directory {
        get { lock (Gate) return _directory; }
    }

    static string DefaultDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "UnityJanitor", "logs");

    /// <summary>重定向日志目录（测试用）。</summary>
    public static void SetDirectory(string directory) {
        lock (Gate) _directory = directory;
    }

    /// <summary>启动时调用：确保目录存在并清理过期日志（默认保留 14 天）。</summary>
    public static void Init(int keepDays = 14) {
        try {
            System.IO.Directory.CreateDirectory(Directory);
            CleanupOldFiles(Directory, keepDays);
        }
        catch { /* 静默 */ }
    }

    public static void Info(string message) => Write("INFO ", message, null);
    public static void Warn(string message) => Write("WARN ", message, null);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    /// <summary>崩溃报告：独立 crash-*.log 存全堆栈与环境信息，并在当日日志留标记行。</summary>
    public static void Crash(string context, Exception ex) {
        try {
            var dir = Directory;
            System.IO.Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd_HHmmss}.log");
            var content =
                $"UnityJanitor 崩溃报告 {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" +
                $"上下文: {context}\n" +
                $"OS: {Environment.OSVersion}  CLR: {Environment.Version}\n" +
                $"\n{ex}\n";
            for (var inner = ex.InnerException; inner != null; inner = inner.InnerException)
                content += $"\n--- 内层异常 {inner.GetType().Name} ---\n{inner}\n";
            File.WriteAllText(path, content);
            Write("CRASH", $"{context}: {ex.GetType().Name} {ex.Message}（详见 {Path.GetFileName(path)}）", ex);
        }
        catch { /* 静默 */ }
    }

    /// <summary>删除修改时间早于 keepDays 天的 *.log。</summary>
    public static void CleanupOldFiles(string directory, int keepDays) {
        var cutoff = DateTime.Now.AddDays(-keepDays);
        foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*.log")) {
            try {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static void Write(string level, string message, Exception? ex) {
        try {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
            if (ex != null)
                line += $"\n{ex.GetType().Name}: {ex.Message}\n{Indent(ex.StackTrace ?? "(无堆栈)")}";
            var path = Path.Combine(Directory, $"unityjanitor-{DateTime.Now:yyyyMMdd}.log");
            lock (Gate)
                File.AppendAllText(path, line + "\n");
        }
        catch { /* 静默 */ }
    }

    static string Indent(string text) =>
        string.Join("\n", text.Split('\n').Select(l => "    " + l.TrimEnd()));
}
