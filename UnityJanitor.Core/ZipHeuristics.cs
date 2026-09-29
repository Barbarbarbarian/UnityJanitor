using System.IO.Compression;

namespace UnityJanitor.Core;

/// <summary>
/// zip 条目压缩级别启发式（归档与差分包共用）。内容本身已压缩的格式再 deflate 收益趋近于零，
/// 白费 CPU，直接存储换速度；其余格式按调用方要求取 Fastest 或 Optimal。
/// </summary>
internal static class ZipHeuristics {
    static readonly HashSet<string> AlreadyCompressedExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".heic", ".avif",
        ".mp3", ".ogg", ".m4a", ".aac", ".flac",
        ".mp4", ".mov", ".avi", ".webm", ".mkv",
        ".zip", ".7z", ".rar", ".gz", ".bz2", ".xz", ".zst",
        ".pdf", ".exe", ".dll", ".so", ".dylib",
        ".unitypackage", ".assetbundle", ".bundle", ".tpz",
    };

    public static CompressionLevel ResolveLevel(string path, bool skipCompressed, bool fastest) =>
        skipCompressed && AlreadyCompressedExtensions.Contains(Path.GetExtension(path))
            ? CompressionLevel.NoCompression
            : fastest ? CompressionLevel.Fastest : CompressionLevel.Optimal;
}
