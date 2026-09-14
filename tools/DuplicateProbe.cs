// 诊断脚本：分析两个 Unity 工程的 .meta GUID 分布，回答"扫到第几个文件开始出现重复"。
// 用法: dotnet run tools/DuplicateProbe.cs [工程A] [工程B]（缺省用 H_1 / H_2）
// 枚举顺序与主程序一致：Assets 优先、Packages 其次，各自递归。
using System.Security.Cryptography;

string rootA = args.Length >= 1 ? args[0] : @"F:\unity-H\HNJT\HN\H_1";
string rootB = args.Length >= 1 ? args[1] : @"F:\unity-H\HNJT\HN\H_2";

foreach (var root in new[] { rootA, rootB }) {
    if (!Directory.Exists(Path.Combine(root, "Assets"))) {
        Console.WriteLine($"!! {root} 缺少 Assets 目录，不是 Unity 工程");
        return 1;
    }
}

var sw = System.Diagnostics.Stopwatch.StartNew();
Console.WriteLine($"扫描 {rootA} ...");
var listA = Scan(rootA);
Console.WriteLine($"  A: {listA.Count} 个 meta（含 {listA.Select(x => x.Guid).Count()} 个唯一 GUID），耗时 {sw.Elapsed.TotalSeconds:F1}s");

sw.Restart();
Console.WriteLine($"扫描 {rootB} ...");
var listB = Scan(rootB);
Console.WriteLine($"  B: {listB.Count} 个 meta（含 {listB.Select(x => x.Guid).Count()} 个唯一 GUID），耗时 {sw.Elapsed.TotalSeconds:F1}s");

// ── 工程内重复（GUID 重复扫描页检测的对象）──
foreach (var (name, list) in new[] { ("A", listA), ("B", listB) }) {
    var firstPos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    (int Pos, string Path, string Guid, int FirstPos)? firstDup = null;
    foreach (var m in list) {
        if (firstPos.TryGetValue(m.Guid, out var first)) {
            firstDup ??= (m.Pos, m.Asset, m.Guid, first);
        }
        else {
            firstPos[m.Guid] = m.Pos;
        }
    }
    int dupGroupCount = list.GroupBy(x => x.Guid, StringComparer.OrdinalIgnoreCase).Count(g => g.Count() > 1);
    Console.WriteLine($"\n工程 {name} 内部重复：{dupGroupCount} 组 GUID 被多个资源共用");
    if (firstDup != null) {
        var d = firstDup.Value;
        Console.WriteLine($"  最早在扫描到第 {d.Pos} 个文件时出现（第 {d.FirstPos} 个文件首次使用该 GUID）：{d.Guid}");
        Console.WriteLine($"    {d.Path}");
    }
    else {
        Console.WriteLine("  （无内部重复）");
    }
}

// ── 跨工程共有（工程对比页比较的对象）──
var setB = listB.Select(x => x.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
var firstSharedInA = listA.FirstOrDefault(x => setB.Contains(x.Guid));
Console.WriteLine($"\n跨工程共有 GUID：{listA.Select(x => x.Guid).Intersect(listB.Select(x => x.Guid), StringComparer.OrdinalIgnoreCase).Count()} 个");
if (firstSharedInA != default) {
    var counterB = listB.Select(x => x.Guid).FirstOrDefault(g => g.Equals(firstSharedInA.Guid, StringComparison.OrdinalIgnoreCase));
    Console.WriteLine($"  A 侧最早出现在第 {firstSharedInA.Pos} 个文件：{firstSharedInA.Asset}");
    Console.WriteLine($"  （GUID {firstSharedInA.Guid}）");
}
else {
    Console.WriteLine("  （两工程没有任何共有 GUID）");
}

// 共有 GUID 的路径关系统计（元数据级，不读文件内容）
var pathByGuidA = GroupPaths(listA);
var pathByGuidB = GroupPaths(listB);
int samePath = 0, movedPath = 0;
foreach (var guid in pathByGuidA.Keys.Intersect(pathByGuidB.Keys, StringComparer.OrdinalIgnoreCase)) {
    if (pathByGuidA[guid].SetEquals(pathByGuidB[guid]))
        samePath++;
    else
        movedPath++;
}
Console.WriteLine($"  共有 GUID 中相对路径一致：{samePath}，路径不同（移动过）：{movedPath}");

// 抽样 20 个"路径一致"的共有资源做 MD5，估计内容是否也一致（判断是不是拷贝关系）
var sample = pathByGuidA.Keys.Intersect(pathByGuidB.Keys, StringComparer.OrdinalIgnoreCase)
    .Where(g => pathByGuidA[g].SetEquals(pathByGuidB[g]))
    .Take(20)
    .ToList();
int sampledSame = 0, sampledDiff = 0;
foreach (var g in sample) {
    var fileA = pathByGuidA[g].First();
    var fileB = pathByGuidB[g].First();
    if (!File.Exists(fileA) || !File.Exists(fileB))
        continue;
    if (ComputeMd5(fileA) == ComputeMd5(fileB))
        sampledSame++;
    else
        sampledDiff++;
}
Console.WriteLine($"  内容抽样（{sampledSame + sampledDiff} 个路径一致的共有资源）：相同 {sampledSame}，不同 {sampledDiff}");
Console.WriteLine($"\n总耗时 {sw.Elapsed.TotalSeconds:F1}s");
return 0;

static List<(int Pos, string Meta, string Asset, string Guid)> Scan(string root) {
    var list = new List<(int, string, string, string)>();
    int pos = 0;
    foreach (var dir in new[] { "Assets", "Packages" }) {
        var d = Path.Combine(root, dir);
        if (!Directory.Exists(d))
            continue;
        foreach (var meta in new DirectoryInfo(d).EnumerateFiles("*.meta", new EnumerationOptions {
                     RecurseSubdirectories = true,
                     IgnoreInaccessible = true,
                     AttributesToSkip = FileAttributes.ReparsePoint,
                 })) {
            pos++;
            if (pos % 500 == 0)
                Console.WriteLine($"  已扫描 {pos} 个 ...");
            var guid = ExtractGuid(File.ReadAllLines(meta.FullName));
            if (guid != null)
                list.Add((pos, meta.FullName, meta.FullName[..^".meta".Length], guid));
        }
    }
    return list;
}

static string? ExtractGuid(string[] lines) {
    foreach (var line in lines) {
        var t = line.TrimStart();
        if (!t.StartsWith("guid:", StringComparison.Ordinal))
            continue;
        var v = t["guid:".Length..].Trim();
        return v.Length == 32 && v.All(Uri.IsHexDigit) ? v : null;
    }
    return null;
}

static Dictionary<string, HashSet<string>> GroupPaths(List<(int Pos, string Meta, string Asset, string Guid)> list) {
    var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
    foreach (var m in list) {
        if (!result.TryGetValue(m.Guid, out var set))
            result[m.Guid] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        set.Add(m.Asset);
    }
    return result;
}

static string ComputeMd5(string path) {
    using var md5 = System.Security.Cryptography.MD5.Create();
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(md5.ComputeHash(stream));
}
