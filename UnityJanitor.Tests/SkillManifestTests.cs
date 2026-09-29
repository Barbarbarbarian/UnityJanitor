using System.CommandLine;
using System.Text.RegularExpressions;
using UnityJanitor.Cli;
using UnityJanitor.Cli.Commands;
using Xunit;

namespace UnityJanitor.Tests;

/// <summary>
/// Skill ↔ CLI 契约漂移闸门：SKILL.md 与 references 是随二进制分发的行为契约，
/// hint 与实际行为不一致会训练 agent 忽略一切提示。此测试解析文档代码块中的
/// ujanitor 调用，与真实命令树双向比对：文档提到的必须存在，CLI 定义的必须被提到。
/// </summary>
public partial class SkillManifestTests {
    static readonly string[] GlobalFlags = ["--json", "--out", "--progress", "-?", "-h", "--help", "--version"];

    [Fact]
    public void SkillDocs_MatchRealCommandTree() {
        var skillDir = LocateSkillDir();
        var docs = new[] { Path.Combine(skillDir, "SKILL.md") }
            .Concat(Directory.GetFiles(Path.Combine(skillDir, "references"), "*.md"));
        var invocations = docs
            .SelectMany(ExtractInvocations)
            .ToList();

        Assert.NotEmpty(invocations);

        var tree = CollectCommandTree();
        foreach (var invocation in invocations) {
            Assert.True(
                tree.ContainsKey(invocation.Path),
                $"Documented command '{invocation.Path}' does not exist in the CLI (file: {invocation.Source}).");
            var allowedFlags = tree[invocation.Path].Concat(GlobalFlags).ToHashSet(StringComparer.Ordinal);
            foreach (var flag in invocation.Flags) {
                Assert.True(
                    allowedFlags.Contains(flag),
                    $"Flag '{flag}' used with '{invocation.Path}' in {invocation.Source} does not exist on that command.");
            }
        }

        // 反向覆盖：CLI 每个叶子命令都必须在文档中至少出现一次
        var documentedPaths = invocations.Select(i => i.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var path in tree.Keys) {
            Assert.True(
                documentedPaths.Contains(path),
                $"CLI command '{path}' is never mentioned in the skill docs — update SKILL.md or references.");
        }
    }

    [Fact]
    public void SkillFrontmatter_DeclaresRestrictedAllowedTools() {
        var skill = File.ReadAllText(Path.Combine(LocateSkillDir(), "SKILL.md"));

        Assert.Contains("name: unity-janitor", skill);
        // 只放行本工具：shell 删除（rm -rf）刻意不在白名单内，由 harness 弹确认
        Assert.Contains("Bash(ujanitor *)", skill);
    }

    // ── 命令树收集 ──────────────────────────────────────────────────

    /// <summary>叶子路径 → 该命令的全部选项名（含别名，去前导破折号前的原名）。</summary>
    static Dictionary<string, HashSet<string>> CollectCommandTree() {
        using var cancelSource = new CancellationTokenSource();
        var overrides = new CommandKit.GlobalOverrides(false, null, false);
        var root = new RootCommand("test");
        root.Subcommands.Add(FindCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(LibCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(BuildCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(GuidCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(DiffCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(DupCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(ArchiveCommand.Create(cancelSource, overrides));
        root.Subcommands.Add(PatchCommand.Create(cancelSource, overrides));

        var tree = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        // 跳过根命令自身：beta5 的 RootCommand 名字取自宿主程序集（测试里是 testhost），不属于文档契约
        foreach (var sub in root.Subcommands) {
            Walk(sub, prefix: "");
        }
        return tree;

        void Walk(Command cmd, string prefix) {
            var path = prefix.Length == 0 ? cmd.Name : $"{prefix} {cmd.Name}";
            if (cmd.Subcommands.Count == 0) {
                var flags = cmd.Options
                    .SelectMany(o => o.Aliases.Append(o.Name))
                    .ToHashSet(StringComparer.Ordinal);
                tree[path] = flags;
                return;
            }
            foreach (var sub in cmd.Subcommands) {
                Walk(sub, path);
            }
        }
    }

    // ── 文档解析 ────────────────────────────────────────────────────

    sealed record Invocation(string Path, IReadOnlyList<string> Flags, string Source);

    static IEnumerable<Invocation> ExtractInvocations(string filePath) {
        var text = File.ReadAllText(filePath);
        foreach (Match block in FencedBlockRegex().Matches(text)) {
            foreach (var line in block.Groups[1].Value.Split('\n')) {
                var tokens = Tokenize(line);
                int start = FindUjanitorToken(tokens);
                if (start < 0) {
                    continue;
                }
                var invocation = ParseInvocation(tokens, start + 1, filePath);
                if (invocation is not null) {
                    yield return invocation;
                }
            }
        }
    }

    [GeneratedRegex(@"```(?:bash)?\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex FencedBlockRegex();

    static List<string> Tokenize(string line) {
        if (line.TrimStart().StartsWith('#')) {
            return [];
        }
        return line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.Trim('"'))
            .ToList();
    }

    static int FindUjanitorToken(List<string> tokens) => tokens.FindIndex(t =>
        t.Equals("ujanitor", StringComparison.Ordinal) || t.EndsWith("ujanitor.exe", StringComparison.Ordinal));

    /// <summary>
    /// 从 ujanitor 之后的 token 起解析：连续非选项 token 按已知前缀贪婪匹配出子命令路径，
    /// 其后的 - 开头 token 记为 flags（--out=FILE 归一为 --out）。
    /// </summary>
    static Invocation? ParseInvocation(List<string> tokens, int startIndex, string source) {
        var knownPaths = CollectCommandTreeCached();
        var pathParts = new List<string>();
        int i = startIndex;
        while (i < tokens.Count && !tokens[i].StartsWith('-')) {
            var candidate = string.Join(' ', pathParts.Append(tokens[i]));
            if (knownPaths.Keys.Any(p => p.Equals(candidate, StringComparison.Ordinal)
                    || p.StartsWith(candidate + ' ', StringComparison.Ordinal))) {
                pathParts.Add(tokens[i]);
                i++;
            } else {
                break; // 定位参数（路径等），子命令路径到此为止
            }
        }
        if (pathParts.Count == 0) {
            return null;
        }
        var flags = new List<string>();
        for (; i < tokens.Count; i++) {
            if (!tokens[i].StartsWith('-')) {
                continue;
            }
            var flag = tokens[i].Split('=', 2)[0];
            flags.Add(flag);
        }
        return new Invocation(string.Join(' ', pathParts), flags, Path.GetFileName(source));
    }

    static Dictionary<string, HashSet<string>>? _treeCache;

    static Dictionary<string, HashSet<string>> CollectCommandTreeCached() =>
        _treeCache ??= CollectCommandTree();

    static string LocateSkillDir() {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null) {
            var candidate = Path.Combine(dir.FullName, "Skill", "SKILL.md");
            if (File.Exists(candidate)) {
                return Path.Combine(dir.FullName, "Skill");
            }
            dir = dir.Parent!;
        }
        throw new Xunit.Sdk.XunitException("Skill/SKILL.md not found above the test assembly directory.");
    }
}
