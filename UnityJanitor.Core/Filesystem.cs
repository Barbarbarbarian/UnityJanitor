using System.Runtime.InteropServices;
namespace UnityJanitor.Core;

/// <summary>
/// 跨模块共享的文件系统枚举助手。所有目录遍历统一走这里，
/// 保证忽略 ReparsePoint（junction/symlink 防遍历循环）并包含隐藏/系统目录。
/// </summary>
internal static class Filesystem {
    public static readonly EnumerationOptions TraverseOptions = new() {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
    };
    public static readonly EnumerationOptions SizeOptions = new() {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
    };

    public static long GetDirectorySize(string path, CancellationToken ct) {
        long total = 0;
        var dirInfo = new DirectoryInfo(path);
        foreach (var file in dirInfo.EnumerateFiles("*", SizeOptions)) {
            // 逐文件检查取消：大目录树算大小可能耗时分钟级，不能让取消等到枚举结束
            ct.ThrowIfCancellationRequested();
            total += file.Length;
        }
        return total;
    }

    /// <summary>
    /// 两文件内容是否一致：先比长度，再双流分块比对、首异即停（差分包同大小文件判等的主体路径）。
    /// 与先哈希再比哈希等价，但省掉拼哈希的整文件必读——差异通常出现在前几块。
    /// </summary>
    public static bool ContentsEqual(string pathA, string pathB, CancellationToken ct) {
        using var streamA = File.OpenRead(pathA);
        using var streamB = File.OpenRead(pathB);
        if (streamA.Length != streamB.Length)
            return false;
        var bufferA = new byte[64 * 1024];
        var bufferB = new byte[64 * 1024];
        while (true) {
            ct.ThrowIfCancellationRequested();
            int readA = ReadFill(streamA, bufferA);
            int readB = ReadFill(streamB, bufferB);
            if (readA != readB)
                return false; // 长度已相等，理论走不到；保留防御
            if (readA == 0)
                return true;
            if (!bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB)))
                return false;
        }
    }

    static int ReadFill(Stream stream, byte[] buffer) {
        int total = 0;
        while (total < buffer.Length) {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0)
                break;
            total += read;
        }
        return total;
    }

    /// <summary>64KB 分块流拷贝；传 ct 时每块边界检查取消——zip 写入大文件也要能近乎即时地响应取消。</summary>
    public static void CopyStream(Stream source, Stream target, CancellationToken ct = default) {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0) {
            ct.ThrowIfCancellationRequested();
            target.Write(buffer, 0, read);
        }
    }

    /// <summary>分块读取计算 MD5，每块边界检查取消——单个大文件的哈希也要能近乎即时地响应取消。</summary>
    public static string ComputeMd5(string path, CancellationToken ct) {
        using var md5 = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.MD5);
        using var stream = File.OpenRead(path);
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
            ct.ThrowIfCancellationRequested();
            md5.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(md5.GetHashAndReset());
    }

    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const int FileIdInfoClass = 18;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_ID_128 {
        public ulong LowPart;
        public ulong HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_ID_INFO {
        public ulong VolumeSerialNumber;
        public FILE_ID_128 FileId;
    }

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(
        string lpFileName, uint dwDesiredAccess, FileShare dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("Kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile, int informationClass,
        out FILE_ID_INFO info, uint bufferSize);

    /// <summary>
    /// 取文件的 (卷序列号, FileId) 身份键，用于判断多个路径是否指向同一份数据（互为硬链接）。
    /// 仅 NTFS/ReFS 可靠：FAT/exFAT 无硬链接、网络卷 FileId 不稳定，这些场景返回 null（调用方按未知降级）。
    /// </summary>
    internal static string? TryGetFileId(string path) {
        if (!OperatingSystem.IsWindows())
            return null;
        try {
            using var handle = CreateFile(path, FILE_READ_ATTRIBUTES,
                FileShare.Read | FileShare.Write | FileShare.Delete,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            if (handle.IsInvalid)
                return null;
            // 泛型 SizeOf 是 AOT 安全重载；Type 版带 RequiresDynamicCode，CLI 的 NativeAOT 发布会告警
            if (!GetFileInformationByHandleEx(handle, FileIdInfoClass, out var info,
                    (uint)Marshal.SizeOf<FILE_ID_INFO>()))
                return null;
            return $"{info.VolumeSerialNumber:X16}-{info.FileId.LowPart:X16}{info.FileId.HighPart:X16}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }
}

/// <summary>目录删除助手：永久删除，或（仅 Windows）移入回收站。</summary>
internal static class RecycleBin {
    public static void DeleteDirectory(string path, bool sendToRecycleBin) {
        if (!sendToRecycleBin) {
            Directory.Delete(path, recursive: true);
            return;
        }
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("移入回收站仅支持 Windows。");
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
    }
}
