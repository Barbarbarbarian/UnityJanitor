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
