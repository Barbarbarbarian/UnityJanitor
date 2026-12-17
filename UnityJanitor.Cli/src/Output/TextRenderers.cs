using System.Globalization;
using UnityJanitor.Core;
using UnityJanitor.Core.Archiving;
using UnityJanitor.Core.BuildScanning;
using UnityJanitor.Core.DuplicateLinking;
using UnityJanitor.Core.LibraryCleaning;
using UnityJanitor.Core.MetaScanning;
using UnityJanitor.Core.PatchPackaging;
using UnityJanitor.Core.ProjectDiscovery;

namespace UnityJanitor.Cli.Output;

/// <summary>
/// 纯渲染层：引擎 record → 文本行。无 IO、无状态，是单元测试的直接对象。
/// 行内各段用固定标签（Library / extras / freed …）而非对齐表格：路径长短悬殊，标签式更抗噪。
/// </summary>
public static class TextRenderers {
    // ── lib scan / clean ─────────────────────────────────────────────

    public static TextReport RenderLibScan(IReadOnlyList<ProjectCleanEntry> entries, string rootPath, int depth) {
        if (entries.Count == 0) {
            return new TextReport([$"No Unity projects found under {rootPath} (depth {depth})."], [], []);
        }
        var header = new List<string> {
            $"{entries.Count} Unity project(s) under {rootPath} (depth {depth}), {ByteFormat.Format(entries.Sum(e => e.TotalSizeBytes))} reclaimable:",
        };
        return new TextReport(header, entries.Select(RenderCleanEntry).ToList(), []);
    }

    public static TextReport RenderLibCleanPreview(IReadOnlyList<ProjectCleanEntry> entries, bool recycleBin) {
        var header = new List<string> {
            $"Preview — would delete the following (mode: {(recycleBin ? "recycle bin" : "permanent delete")}):",
        };
        var footer = new List<string> {
            $"Total reclaimable: {ByteFormat.Format(entries.Sum(e => e.TotalSizeBytes))}",
            "Nothing deleted. Re-run with --execute to delete.",
        };
        return new TextReport(header, entries.Select(RenderCleanEntry).ToList(), footer);
    }

    public static TextReport RenderLibCleanResults(IReadOnlyList<EntryDeleteResult> results, bool recycleBin) {
        var items = results.Select(r => r.Success
            ? $"[ok] {r.ProjectPath}  freed {ByteFormat.Format(r.FreedBytes)}"
            : $"[FAIL] {r.ProjectPath}  {r.Error}").ToList();
        int failed = results.Count(r => !r.Success);
        var footer = new List<string> {
            $"Freed {ByteFormat.Format(results.Sum(r => r.FreedBytes))} total ({results.Count - failed} succeeded, {failed} failed"
                + (recycleBin ? ", sent to recycle bin)." : ", permanently deleted)."),
        };
        return new TextReport([], items, footer);
    }

    static string RenderCleanEntry(ProjectCleanEntry entry) {
        var extras = entry.ExtraFolders.Count == 0
            ? ""
            : $" + extras {ByteFormat.Format(entry.TotalSizeBytes - entry.LibrarySizeBytes)}";
        return $"{entry.ProjectPath}  Library {ByteFormat.Format(entry.LibrarySizeBytes)}{extras}"
            + $" = {ByteFormat.Format(entry.TotalSizeBytes)}  (last write {FormatDateTime(entry.LastWriteTime)})";
    }

    // ── build scan ───────────────────────────────────────────────────

    public static TextReport RenderBuildScan(IReadOnlyList<UnityBuildEntry> builds, string rootPath, int depth) {
        if (builds.Count == 0) {
            return new TextReport([$"No Unity builds found under {rootPath} (depth {depth})."], [], []);
        }
        var header = new List<string> {
            $"{builds.Count} Unity build(s) under {rootPath} (depth {depth}), {ByteFormat.Format(builds.Sum(b => b.SizeBytes))} total:",
        };
        var items = new List<string>();
        foreach (var build in builds) {
            var version = build.UnityVersion is { } v ? $"Unity {v}" : "Unity version unknown";
            items.Add($"{build.BuildPath}  {build.ProductName}  {version}  {ByteFormat.Format(build.SizeBytes)}  {FormatDateTime(build.LastWriteTime)}");
            // 跨工具编排：删除是通用文件操作，直接交接给 agent 手里的 shell（本工具不提供删除打包目录的命令）
            items.Add($"  -> to remove: rm -rf \"{build.BuildPath}\"");
        }
        return new TextReport(header, items, []);
    }

    // ── find（工程盘点）─────────────────────────────────────────────

    public static TextReport RenderFind(IReadOnlyList<DiscoveredProject> projects, IReadOnlyList<string> roots, int depth) {
        var rootsText = string.Join(", ", roots);
        if (projects.Count == 0) {
            return new TextReport([$"No Unity projects found under {rootsText} (depth {depth})."], [], []);
        }
        var header = new List<string> {
            $"{projects.Count} Unity project(s) under {rootsText} (depth {depth}):",
        };
        return new TextReport(header, projects.Select(RenderDiscoveredProject).ToList(), []);
    }

    static string RenderDiscoveredProject(DiscoveredProject project) {
        var segments = new List<string> {
            project.UnityVersion is { } version ? $"Unity {version}" : "Unity version unknown",
        };
        segments.Add(project.LibrarySizeBytes is { } size
            ? $"Library {ByteFormat.Format(size)}"
            : project.HasLibrary ? "Library present" : "no Library yet");
        // 无版本控制不缺省段落：显式写 No VCS，读者无需区分「没有」和「没显示」（2026-09-24 用户要求）
        var vcs = new List<string>(2);
        if (project.HasSvn) vcs.Add("svn");
        if (project.HasGit) vcs.Add("git");
        segments.Add(vcs.Count > 0 ? string.Join("+", vcs) : "No VCS");
        segments.Add($"last asset write {FormatDateTime(project.AssetsLastWriteTime)}");
        return $"{project.ProjectPath}  " + string.Join("  ", segments);
    }

    // ── guid ─────────────────────────────────────────────────────────

    public static TextReport RenderGuidScan(IReadOnlyList<DuplicateGuidGroup> groups) {
        if (groups.Count == 0) {
            return new TextReport(["No duplicate GUIDs found."], [], []);
        }
        var items = new List<string>();
        foreach (var group in groups) {
            items.Add($"[{StatusText(group.Status)}] GUID {group.Guid} ({group.Assets.Count} paths)");
            foreach (var asset in group.Assets) {
                var flags = !asset.Exists ? " (missing)" : asset.IsFolder ? " (folder)" : "";
                var size = asset.Exists && !asset.IsFolder ? $"  {ByteFormat.Format(asset.SizeBytes)}" : "";
                items.Add($"    {asset.AssetPath}{flags}{size}");
            }
        }
        var footer = new List<string> {
            $"{groups.Count} group(s): " + string.Join(", ", GroupStatusCounts(groups)) + ".",
        };
        return new TextReport([$"{groups.Count} duplicate GUID group(s):"], items, footer);
    }

    static string StatusText(DuplicateGuidStatus status) => status switch {
        DuplicateGuidStatus.Different => "DIFFERENT",
        DuplicateGuidStatus.MissingFile => "MISSING FILE",
        DuplicateGuidStatus.Folder => "FOLDER",
        _ => "identical",
    };

    static IEnumerable<string> GroupStatusCounts(IReadOnlyList<DuplicateGuidGroup> groups) =>
        groups.GroupBy(g => g.Status, (status, list) => $"{list.Count()} {StatusText(status).ToLowerInvariant()}");

    // ── diff ─────────────────────────────────────────────────────────

    public static TextReport RenderDiff(ProjectDiffResult result, string rootA, string rootB) {
        if (result.Entries.Count == 0) {
            return new TextReport([$"No differences: {result.GuidsCompared} GUIDs compared, all identical."], [], []);
        }
        var header = new List<string> {
            $"{result.Entries.Count} difference(s) between:",
            $"  A: {rootA}",
            $"  B: {rootB}",
            $"({result.GuidsCompared} GUIDs compared, {result.IdenticalCount} identical)",
        };
        var items = new List<string>();
        foreach (var section in result.Entries.GroupBy(e => e.Status)) {
            items.Add($"-- {DiffSectionTitle(section.Key)} ({section.Count()}) --");
            foreach (var entry in section) {
                switch (entry.Status) {
                    case ProjectDiffStatus.OnlyInA:
                        items.Add($"  {entry.Guid}  {string.Join("; ", entry.RelativePathsA.Select(p => $"A/{p}"))}");
                        break;
                    case ProjectDiffStatus.OnlyInB:
                        items.Add($"  {entry.Guid}  {string.Join("; ", entry.RelativePathsB.Select(p => $"B/{p}"))}");
                        break;
                    case ProjectDiffStatus.Moved:
                        items.Add($"  {entry.Guid}  A/{entry.RelativePathsA[0]} -> B/{entry.RelativePathsB[0]}");
                        break;
                    case ProjectDiffStatus.Changed:
                        items.Add($"  {entry.Guid}  {entry.RelativePathsA[0]}  A {ByteFormat.Format(entry.SizeA)} vs B {ByteFormat.Format(entry.SizeB)}");
                        break;
                }
            }
        }
        return new TextReport(header, items, []);
    }

    static string DiffSectionTitle(ProjectDiffStatus status) => status switch {
        ProjectDiffStatus.OnlyInA => "Only in A",
        ProjectDiffStatus.OnlyInB => "Only in B",
        ProjectDiffStatus.Moved => "Moved (same GUID, different path)",
        ProjectDiffStatus.Changed => "Changed (same GUID and path, different content)",
        _ => status.ToString(),
    };

    // ── dup scan / link ──────────────────────────────────────────────

    public static TextReport RenderDupScan(DuplicateScanResult result) {
        if (result.Groups.Count == 0) {
            return new TextReport([$"No duplicate files found ({result.FilesScanned} files scanned)."], [], []);
        }
        var header = new List<string> {
            $"{result.Groups.Count} duplicate group(s), {ByteFormat.Format(result.SavableBytes)} savable"
                + $" ({result.FilesScanned} files scanned, {result.AlreadyLinkedFiles} already linked):",
        };
        return new TextReport(header, RenderGroups(result, keepLabel: null), []);
    }

    public static TextReport RenderDupLinkPreview(DuplicateScanResult result) {
        var header = new List<string> {
            $"Preview — would hardlink {TotalLinkTargets(result)} file(s) in {result.Groups.Count} group(s),"
                + $" saving {ByteFormat.Format(result.SavableBytes)}:",
        };
        var footer = new List<string> {
            "Keeper is the alphabetically first path in each group. Nothing changed. Re-run with --execute to replace duplicates with hardlinks.",
        };
        return new TextReport(header, RenderGroups(result, keepLabel: true), footer);
    }

    public static TextReport RenderDupLinkResults(IReadOnlyList<HardLinkResult> results, long freedBytes) {
        var items = results.Select(r => r.Success
            ? r.AlreadyLinked
                ? $"[skip] {r.FilePath}  already linked to keeper"
                : $"[ok] {r.FilePath}  -> {r.KeeperPath}  freed {ByteFormat.Format(r.FreedBytes)}"
            : $"[FAIL] {r.FilePath}  {r.Error}").ToList();
        int failed = results.Count(r => !r.Success);
        int skipped = results.Count(r => r.AlreadyLinked);
        var footer = new List<string> {
            $"Freed {ByteFormat.Format(freedBytes)} total ({results.Count - failed - skipped} linked, {skipped} already linked, {failed} failed).",
        };
        return new TextReport([], items, footer);
    }

    static int TotalLinkTargets(DuplicateScanResult result) =>
        result.Groups.Sum(g => g.Paths.Count - 1 - g.AlreadyLinkedCount);

    static List<string> RenderGroups(DuplicateScanResult result, bool? keepLabel) {
        var items = new List<string>();
        foreach (var group in result.Groups) {
            items.Add($"{ByteFormat.Format(group.FileSize)} x{group.Paths.Count}  md5 {group.Hash[..12]}  savable {ByteFormat.Format(group.SavableBytes)}");
            for (int i = 0; i < group.Paths.Count; i++) {
                var prefix = keepLabel is null ? "    " : i == 0 ? "    keep: " : "    link: ";
                items.Add(prefix + group.Paths[i]);
            }
        }
        return items;
    }

    // ── archive ──────────────────────────────────────────────────────

    public static TextReport RenderArchive(IReadOnlyList<ArchiveResult> outputs) {
        var items = outputs.Select(r => {
            var baseLine = $"Wrote {r.ArchivePath}  ({r.FileCount} files, {ByteFormat.Format(r.OriginalBytes)} -> {ByteFormat.Format(r.ArchiveBytes)}, {r.Elapsed.TotalSeconds:F0}s)";
            return r.SkippedFiles.Count > 0
                ? $"{baseLine}  [SKIPPED {r.SkippedFiles.Count}: {string.Join(", ", r.SkippedFiles.Take(3))}{(r.SkippedFiles.Count > 3 ? ", …" : "")}]"
                : baseLine;
        }).ToList();
        var footer = new List<string> {
            $"{outputs.Count} archive(s) written, {ByteFormat.Format(outputs.Sum(r => r.OriginalBytes))} -> {ByteFormat.Format(outputs.Sum(r => r.ArchiveBytes))}.",
        };
        return new TextReport([], items, footer);
    }

    // ── patch（差分包）──────────────────────────────────────────────

    public static TextReport RenderPatchPreview(PatchAnalysis analysis) {
        if (analysis.Changed.Count == 0) {
            return new TextReport(
                [NoDifferencesLine(analysis.NewFilesScanned, analysis.IdenticalCount, analysis.RemovedFiles.Count)
                    + " Use --output to write a zip anyway if you need one."],
                [], []);
        }
        int added = analysis.Changed.Count(c => c.Status == PatchFileStatus.Added);
        var header = new List<string> {
            $"Patch plan — {analysis.Changed.Count} file(s) would be packaged ({ByteFormat.Format(analysis.Changed.Sum(c => c.SizeBytes))}):",
            $"  old: {analysis.OldRoot}",
            $"  new: {analysis.NewRoot}",
            $"({analysis.NewFilesScanned} files in new: {analysis.IdenticalCount} identical, {added} added, {analysis.Changed.Count - added} changed; {analysis.RemovedFiles.Count} only in old)",
        };
        var items = analysis.Changed.Select(c =>
            $"{(c.Status == PatchFileStatus.Added ? "[added]" : "[changed]")} {c.RelativePath}  {ByteFormat.Format(c.SizeBytes)}").ToList();
        items.AddRange(analysis.RemovedFiles.Select(r => $"[removed] {r}  (only in old — unzip cannot remove it)"));
        var footer = new List<string> {
            "Preview only. Re-run with --output (and without --preview) to write the zip.",
        };
        AddRemovedWarning(analysis.RemovedFiles.Count, footer);
        return new TextReport(header, items, footer);
    }

    public static TextReport RenderPatchResult(PatchResult result) {
        if (result.ArchivePath is null) {
            return new TextReport(
                [NoDifferencesLine(result.NewFilesScanned, result.IdenticalCount, result.RemovedFiles.Count)
                    + " No zip written."],
                [], []);
        }
        var items = new List<string> {
            $"Wrote {result.ArchivePath}  ({result.Packaged.Count} files, {ByteFormat.Format(result.PatchBytes)} -> {ByteFormat.Format(result.ArchiveBytes)}, {result.Elapsed.TotalSeconds:F0}s)",
        };
        items.AddRange(result.FailedFiles.Select(f => $"[FAIL] {f.RelativePath}  {f.Error}"));
        int added = result.Packaged.Count(p => p.Status == PatchFileStatus.Added);
        var footer = new List<string> {
            $"{result.Packaged.Count} file(s) packaged ({added} added, {result.Packaged.Count - added} changed); {result.IdenticalCount} identical skipped.",
        };
        if (result.FailedFiles.Count > 0)
            footer.Add($"{result.FailedFiles.Count} file(s) could not be read and are NOT in the zip — do not ship this patch as-is.");
        AddRemovedWarning(result.RemovedFiles.Count, footer);
        return new TextReport([], items, footer);
    }

    static string NoDifferencesLine(int newFilesScanned, int identicalCount, int removedCount) =>
        $"No differences: {newFilesScanned} files in new, {identicalCount} identical, {removedCount} only in old.";

    static void AddRemovedWarning(int removedCount, List<string> footer) {
        if (removedCount > 0)
            footer.Add($"{removedCount} file(s) exist only in the old folder — overlaying the patch zip cannot delete them; plan a cleanup if they matter.");
    }

    static string FormatDateTime(DateTime time) =>
        time == DateTime.MinValue ? "unknown" : time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
