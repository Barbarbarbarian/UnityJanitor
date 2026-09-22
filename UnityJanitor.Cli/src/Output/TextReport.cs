namespace UnityJanitor.Cli.Output;

/// <summary>
/// 文本输出的三段结构：Header（计数/范围）/ Items（逐条，唯一可截断段）/ Footer（合计、下一跳提示）。
/// 路径是 agent 的稳定句柄，永不截断；截断只发生在 Items 的行级，且必附逃生门指引。
/// </summary>
public sealed record TextReport(IReadOnlyList<string> Header, IReadOnlyList<string> Items, IReadOnlyList<string> Footer) {
    /// <summary>条目行截断上限：防整盘扫描的输出淹没上下文；配合 --out / --json 作全量逃生门。</summary>
    public const int MaxItemLines = 50;
}
