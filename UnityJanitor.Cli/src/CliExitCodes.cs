namespace UnityJanitor.Cli;

/// <summary>语义化退出码。零结果（无重复、无差异、无可清理项）不是错误，仍为 Success。</summary>
public static class CliExitCodes {
    /// <summary>成功（含零结果）。</summary>
    public const int Success = 0;

    /// <summary>用法错误：参数不合法、路径不存在、非 Unity 工程根、负担预检拒绝等，错误信息附修复建议。</summary>
    public const int UsageError = 1;

    /// <summary>运行时失败：IO 异常、不支持硬链接的卷、用户取消。</summary>
    public const int RuntimeError = 2;

    /// <summary>批量动作部分条目失败（逐条原因已在输出中），其余条目已生效。</summary>
    public const int PartialFailure = 3;
}
