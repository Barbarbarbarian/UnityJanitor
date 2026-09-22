using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace UnityJanitor.Cli.Output;

/// <summary>
/// 三线分离的输出执行者：数据 → Out（stdout），进度/人话 → Err（stderr），成败 → 退出码。
/// --json 与 --out 的组合在此收敛（文本/JSON × 内联/落盘），命令层只管产出数据与文本渲染。
/// </summary>
public sealed class CliWriter {
    readonly CliContext _ctx;

    public CliWriter(CliContext ctx) {
        _ctx = ctx;
    }

    /// <summary>成功路径统一出口：文本模式打（可截断的）TextReport；JSON 模式 stdout 只出单个文档。</summary>
    public int Report<T>(T dto, TextReport text, JsonTypeInfo<T> typeInfo, int exitCode = CliExitCodes.Success) {
        if (_ctx.Json) {
            if (_ctx.OutFile is { } outFilePath) {
                WriteJsonFile(outFilePath, dto, typeInfo);
                WriteDoc(new FilePointer(outFilePath), JsonContext.Default.FilePointer);
            } else {
                WriteDoc(dto, typeInfo);
            }
        } else {
            WriteText(text);
            if (_ctx.OutFile is { } outFilePath) {
                WriteJsonFile(outFilePath, dto, typeInfo);
                _ctx.Out.WriteLine($"Full results written to: {outFilePath}");
            }
        }
        return exitCode;
    }

    /// <summary>失败路径："Error: 诊断. 修复建议" 三段式走 stderr；JSON 模式下 stdout 仍是单个 JSON 文档。</summary>
    public int Fail(string message, string? hint, int exitCode) {
        _ctx.Err.WriteLine(hint is null ? $"Error: {message}" : $"Error: {message} {hint}");
        if (_ctx.Json) {
            WriteDoc(new JsonError(message, hint), JsonContext.Default.JsonError);
        }
        return exitCode;
    }

    /// <summary>stderr 人话（预览提示、跨工具交接等），不污染 stdout 数据流。</summary>
    public void Note(string line) => _ctx.Err.WriteLine(line);

    void WriteText(TextReport report) {
        foreach (var line in report.Header) {
            _ctx.Out.WriteLine(line);
        }
        // 截断只作用于条目行，且必附逃生门——静默截断是反模式之首
        for (int i = 0; i < report.Items.Count && i < TextReport.MaxItemLines; i++) {
            _ctx.Out.WriteLine(report.Items[i]);
        }
        if (report.Items.Count > TextReport.MaxItemLines) {
            _ctx.Out.WriteLine(
                $"... and {report.Items.Count - TextReport.MaxItemLines} more lines. Use --out FILE or --json for full results.");
        }
        foreach (var line in report.Footer) {
            _ctx.Out.WriteLine(line);
        }
    }

    void WriteDoc<T>(T dto, JsonTypeInfo<T> typeInfo) =>
        _ctx.Out.WriteLine(JsonSerializer.Serialize(dto, typeInfo));

    static void WriteJsonFile<T>(string outFilePath, T dto, JsonTypeInfo<T> typeInfo) {
        var dirPath = Path.GetDirectoryName(outFilePath);
        if (!string.IsNullOrEmpty(dirPath)) {
            Directory.CreateDirectory(dirPath);
        }
        using var stream = File.Create(outFilePath);
        JsonSerializer.Serialize(stream, dto, typeInfo);
    }
}
