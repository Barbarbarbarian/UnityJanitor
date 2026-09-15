using System.ComponentModel;
using System.Runtime.InteropServices;

namespace UnityJanitor.Core.DuplicateLinking;

/// <summary>
/// 把重复文件替换为指向组内保留文件的 NTFS 硬链接。
/// 安全措施沿袭旧工具 DupeToHardLink：NTFS 与同盘校验；替换时先移 .bak 再建链，失败自动还原。
/// 每个文件独立返回结果，单条失败不中断整批。
/// </summary>
public static class HardLinker {
    public static async Task<IReadOnlyList<HardLinkResult>> LinkAsync(
        IReadOnlyList<DuplicateFileGroup> groups,
        IProgress<DeleteProgress>? progress = null,
        CancellationToken ct = default) {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("硬链接依赖 NTFS（CreateHardLink），仅支持 Windows。");
        return await Task.Run(() => Link(groups, progress, ct), ct).ConfigureAwait(false);
    }

    private static readonly HashSet<string> LinkCapableFileSystems = new(StringComparer.OrdinalIgnoreCase) { "NTFS", "ReFS" };

    static IReadOnlyList<HardLinkResult> Link(
        IReadOnlyList<DuplicateFileGroup> groups,
        IProgress<DeleteProgress>? progress,
        CancellationToken ct) {
        // 每组保留第一个路径（扫描时已按路径排序，保留项确定且稳定），其余替换为硬链接
        var pairs = groups
            .SelectMany(g => g.Paths.Skip(1).Select(path => (Keeper: g.Paths[0], Path: path, Size: g.FileSize)))
            .ToList();
        if (pairs.Count == 0)
            return [];

        // 卷能力预检：硬链接在 NTFS 与 ReFS（含 Dev Drive）上受支持；FAT/exFAT 等整体中止，
        // 免得用户选错盘后逐文件失败一轮。SMB 共享的 DriveFormat 反映服务端卷格式。
        foreach (var drive in pairs.Select(p => Path.GetPathRoot(p.Keeper)).Distinct(StringComparer.OrdinalIgnoreCase)) {
            var info = new DriveInfo(drive!);
            if (!info.IsReady || !LinkCapableFileSystems.Contains(info.DriveFormat))
                throw new InvalidOperationException(
                    $"磁盘 {drive} 是 {info.DriveFormat} 格式，不支持硬链接（支持 NTFS/ReFS），无法执行。");
        }

        var results = new List<HardLinkResult>(pairs.Count);
        for (int i = 0; i < pairs.Count; i++) {
            ct.ThrowIfCancellationRequested();
            var (keeper, path, size) = pairs[i];
            progress?.Report(new DeleteProgress(i, pairs.Count, path));
            results.Add(LinkOne(keeper, path, size));
        }
        return results;
    }

    static HardLinkResult LinkOne(string keeper, string path, long size) {
        if (!File.Exists(path))
            return new HardLinkResult(path, keeper, false, 0, "文件不存在（可能已被移动或删除）");
        if (!File.Exists(keeper))
            return new HardLinkResult(path, keeper, false, 0, $"保留文件不存在: {keeper}");
        if (!IsSameDrive(path, keeper))
            return new HardLinkResult(path, keeper, false, 0, "硬链接必须与保留文件在同一磁盘分区，已跳过");

        // 执行前的身份校验：两路径已是同一份数据时，替换是零释放的空操作，直接跳过并如实上报
        var keeperId = Filesystem.TryGetFileId(keeper);
        if (keeperId != null && keeperId.Equals(Filesystem.TryGetFileId(path), StringComparison.Ordinal))
            return new HardLinkResult(path, keeper, true, 0, null, AlreadyLinked: true);

        var backup = path + ".bak";
        try {
            // 先移 .bak 腾出原路径，再在原路径上建指向保留文件的硬链接；失败即还原，不留半成品
            File.Move(path, backup);
            if (!CreateHardLink(path, keeper, IntPtr.Zero)) {
                int error = Marshal.GetLastWin32Error();
                File.Move(backup, path);
                var message = new Win32Exception(error).Message;
                return new HardLinkResult(path, keeper, false, 0, $"建立硬链接失败（Win32 错误 {error}）: {message}");
            }
            File.Delete(backup);
            return new HardLinkResult(path, keeper, true, size, null);
        }
        catch (Exception ex) {
            // Move/删除阶段失败：尽力还原原文件；还原也失败时保留 .bak 供手工恢复
            try {
                if (File.Exists(backup) && !File.Exists(path))
                    File.Move(backup, path);
            }
            catch {
                // 还原失败：保留 .bak 不动，错误信息里向用户说明
                return new HardLinkResult(path, keeper, false, 0,
                    $"{ex.Message}（还原失败，原文件保留在 {backup}）");
            }
            return new HardLinkResult(path, keeper, false, 0, ex.Message);
        }
    }

    static bool IsSameDrive(string path1, string path2) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(path1)), Path.GetPathRoot(Path.GetFullPath(path2)),
            StringComparison.OrdinalIgnoreCase);

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);
}
