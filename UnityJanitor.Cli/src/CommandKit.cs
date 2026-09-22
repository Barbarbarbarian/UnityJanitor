using System.CommandLine;
using UnityJanitor.Core.LibraryCleaning;

namespace UnityJanitor.Cli;

/// <summary>
/// 各命令共用的装配与参数解析件。
/// beta5 的 Option/Argument 实例不保证可安全挂到多个 Command 上，全局选项按命令各建新实例，
/// 一致性由名称契约保证，并由 SkillManifestTests 锚定防漂移。
/// </summary>
internal static class CommandKit {
    public sealed record GlobalPorts(Option<bool> Json, Option<string> OutFile, Option<bool> Progress);

    /// <summary>写在子命令之前的全局选项（agent 两种顺序都会试，兼容而非惩罚）。</summary>
    public sealed record GlobalOverrides(bool Json, string? OutFile, bool Progress);

    /// <summary>
    /// 提取首个非选项 token 之前的 --json / --progress / --out [&lt;path&gt;]，并从参数列表移除。
    /// 其余 token 原样保留，交给 System.CommandLine 正常解析（包括 --help）。
    /// </summary>
    public static (string[] Remaining, GlobalOverrides Overrides) ExtractLeadingGlobal(string[] args) {
        bool json = false, progress = false;
        string? outFilePath = null;
        var remaining = new List<string>(args.Length);
        int i = 0;
        while (i < args.Length) {
            var token = args[i];
            if (token == "--json") {
                json = true;
            } else if (token == "--progress") {
                progress = true;
            } else if (token == "--out" && i + 1 < args.Length) {
                outFilePath = args[i + 1];
                i++;
            } else if (token.StartsWith("--out=", StringComparison.Ordinal)) {
                outFilePath = token["--out=".Length..];
            } else {
                remaining.Add(token);
                if (!token.StartsWith('-')) {
                    break; // 首个子命令名：其后的选项由子命令自行解析
                }
            }
            i++;
        }
        if (i < args.Length) {
            remaining.AddRange(args[(i + 1)..]);
        }
        return (remaining.ToArray(), new GlobalOverrides(json, outFilePath, progress));
    }

    public static GlobalPorts AttachGlobal(Command cmd) {
        var json = new Option<bool>("--json") { Description = "Print a single JSON document on stdout instead of text" };
        var outFilePath = new Option<string>("--out") { Description = "Write full results as JSON to FILE (stdout keeps a capped text view or a pointer)" };
        var progress = new Option<bool>("--progress") { Description = "Force progress lines on stderr (default: only when stderr is a terminal)" };
        cmd.Options.Add(json);
        cmd.Options.Add(outFilePath);
        cmd.Options.Add(progress);
        return new GlobalPorts(json, outFilePath, progress);
    }

    public static CliContext MakeContext(ParseResult parseResult, GlobalPorts ports, GlobalOverrides overrides, CancellationToken ct) =>
        CliContext.CreateConsole(
            overrides.Json || parseResult.GetValue(ports.Json),
            overrides.OutFile ?? parseResult.GetValue(ports.OutFile),
            overrides.Progress || parseResult.GetValue(ports.Progress),
            ct);

    /// <summary>解析 --include 清单（temp,logs,obj,usersettings 或 none）为清理选项；失败返回英文错误。</summary>
    public static bool TryParseInclude(string text, int depth, out LibraryCleanOptions options, out string? error) {
        options = new LibraryCleanOptions { Depth = depth };
        var tokens = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 1 && tokens[0].Equals("none", StringComparison.OrdinalIgnoreCase)) {
            error = null;
            return true;
        }
        bool temp = false, logs = false, obj = false, userSettings = false;
        foreach (var token in tokens) {
            switch (token.ToLowerInvariant()) {
                case "temp": temp = true; break;
                case "logs": logs = true; break;
                case "obj": obj = true; break;
                case "usersettings": userSettings = true; break;
                default:
                    error = $"Unknown --include item '{token}'.";
                    return false;
            }
        }
        options = new LibraryCleanOptions { Depth = depth, IncludeTemp = temp, IncludeLogs = logs, IncludeObj = obj, IncludeUserSettings = userSettings };
        error = null;
        return true;
    }

    /// <summary>解析带单位的大小（1048576 / 1KB / 10MB / 2GB，1024 进制，与 ByteFormat 的显示口径一致）。</summary>
    public static bool TryParseSizeBytes(string text, out long sizeBytes, out string? error) {
        sizeBytes = 0;
        var trimmed = text.Trim();
        if (trimmed.Length == 0) {
            error = "Empty size value.";
            return false;
        }
        int unitLength = 0;
        while (unitLength < trimmed.Length && (char.IsAsciiDigit(trimmed[unitLength]) || trimmed[unitLength] == '.')) {
            unitLength++;
        }
        if (unitLength == 0 || !double.TryParse(trimmed[..unitLength], out var value)) {
            error = $"Cannot parse size '{text}'.";
            return false;
        }
        var unit = trimmed[unitLength..].Trim().ToUpperInvariant();
        var multiplier = unit switch {
            "" or "B" => 1L,
            "KB" or "K" => 1L << 10,
            "MB" or "M" => 1L << 20,
            "GB" or "G" => 1L << 30,
            _ => 0,
        };
        if (multiplier == 0) {
            error = $"Unknown size unit in '{text}' (use B, KB, MB or GB).";
            return false;
        }
        sizeBytes = (long)(value * multiplier);
        if (sizeBytes < 0) {
            error = $"Size cannot be negative: '{text}'.";
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>逗号分隔的名称清单（--exclude 用），空值返回空表。</summary>
    public static IReadOnlyList<string> ParseNameList(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>校验目录存在且像 Unity 工程根（有 Assets）。返回 null 表示通过，否则为含修复建议的英文错误。</summary>
    public static string? ValidateUnityProject(string dirPath) {
        if (!Directory.Exists(dirPath)) {
            return $"Directory not found: {dirPath}. Check the path.";
        }
        if (!Directory.Exists(Path.Combine(dirPath, "Assets"))) {
            return $"Not a Unity project (no Assets folder): {dirPath}. Point at the project root — the folder that contains Assets.";
        }
        return null;
    }

    /// <summary>盘符根判定，整盘扫描负担预检用。</summary>
    public static bool IsDriveRoot(string dirPath) {
        var fullPath = Path.GetFullPath(dirPath);
        return string.Equals(Path.TrimEndingDirectorySeparator(fullPath), Path.GetPathRoot(fullPath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 多个目录的公共祖先（--single 归档收集杂项的默认 --root）。
    /// 跨盘或祖先即盘符根时返回 null：整盘收杂项太危险，应要求显式 --root。
    /// </summary>
    public static string? CommonAncestor(IReadOnlyList<string> dirPaths) {
        var segmentsList = dirPaths
            .Select(p => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .ToList();
        var first = segmentsList[0];
        int common = 0;
        while (common < first.Length
               && segmentsList.All(segments =>
                       common < segments.Length
                       && string.Equals(segments[common], first[common], StringComparison.OrdinalIgnoreCase))) {
            common++;
        }
        if (common <= 1) {
            return null;
        }
        return string.Join(Path.DirectorySeparatorChar, first[..common]);
    }
}
