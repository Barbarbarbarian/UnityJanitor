using System.Diagnostics;

namespace UnityJanitor.Core.Archiving;

/// <summary>
/// 从工程的版本控制忽略规则收集归档排除名：
/// SVN 读工程根的 svn:ignore（子进程调用，非工作副本或无 svn 时静默失败），
/// Git 解析 .gitignore 文本。两处都只采纳「不含通配符与路径分隔的整名规则」——
/// 版本控制的 ignore 语义是"不进库"，与"不进归档"不完全重合，按扩展名/路径的规则可能误伤应保留的文件。
/// </summary>
public static class IgnoreRules {
    public static async Task<IReadOnlyList<string>> CollectAsync(string projectRoot, CancellationToken ct = default) {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in await ReadSvnIgnoreAsync(projectRoot, ct).ConfigureAwait(false))
            CollectSimpleLine(line, names);
        var gitignore = Path.Combine(projectRoot, ".gitignore");
        if (File.Exists(gitignore)) {
            try {
                foreach (var line in await File.ReadAllLinesAsync(gitignore, ct).ConfigureAwait(false))
                    CollectSimpleLine(line, names);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return names.ToList();
    }

    static async Task<IReadOnlyList<string>> ReadSvnIgnoreAsync(string projectRoot, CancellationToken ct) {
        try {
            var psi = new ProcessStartInfo("svn", $"propget svn:ignore \"{projectRoot}\"") {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(psi);
            if (process is null)
                return [];
            using var reg = ct.Register(() => { try { process.Kill(); } catch { /* 已退出 */ } });
            var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            if (process.ExitCode != 0)
                return []; // 非工作副本等
            return output.Split('\n');
        }
        catch {
            // 无 svn / 超时 / 进程失败：静默回落
            return [];
        }
    }

    /// <summary>只采纳整名规则（如 Library、.vscode、.zcode/）；通配符、路径、否定规则一律忽略。</summary>
    public static void CollectSimpleLine(string? line, HashSet<string> names) {
        if (string.IsNullOrWhiteSpace(line))
            return;
        var trimmed = line.Trim().TrimEnd('/').Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('!'))
            return;
        if (trimmed.IndexOfAny(['*', '?', '[', ']', '/']) >= 0)
            return;
        names.Add(trimmed);
    }
}
