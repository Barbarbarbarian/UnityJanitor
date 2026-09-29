using System.CommandLine;
using System.Text;
using UnityJanitor.Cli;
using UnityJanitor.Cli.Commands;
using UnityJanitor.Core.Logging;

// agent 的字符级感官工程：显式 UTF-8 输出，防 GBK 终端下的乱码
Console.OutputEncoding = Encoding.UTF8;
AppLog.Init();

// Ctrl+C 请求取消而非强杀：让引擎走正常取消路径，半成品状态由各引擎自行防御（.bak 还原等）
using var cancelSource = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => {
    e.Cancel = true;
    cancelSource.Cancel();
};

var rootCommand = new RootCommand("Unity project disk maintenance CLI: project discovery, analysis, Library cleanup, build scanning, GUID duplicate check, project diff, hardlink dedup, archiving, incremental patch packaging");
var (effectiveArgs, globalOverrides) = CommandKit.ExtractLeadingGlobal(args);
rootCommand.Subcommands.Add(FindCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(LibCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(BuildCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(GuidCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(DiffCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(DupCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(ArchiveCommand.Create(cancelSource, globalOverrides));
rootCommand.Subcommands.Add(PatchCommand.Create(cancelSource, globalOverrides));

int code;
try {
    code = await new CommandLineConfiguration(rootCommand).InvokeAsync(effectiveArgs);
}
catch (OperationCanceledException) {
    Console.Error.WriteLine("Error: Cancelled by user.");
    code = CliExitCodes.RuntimeError;
}
catch (Exception ex) {
    AppLog.Crash("CLI", ex);
    Console.Error.WriteLine($"Fatal error: [{ex.GetType().FullName}] {ex.Message}");
    code = CliExitCodes.RuntimeError;
}
// 动作处理器可能已直接设置退出码（未来扩展），不让 InvokeAsync 的 0 把它冲掉
return Math.Max(code, Environment.ExitCode);
