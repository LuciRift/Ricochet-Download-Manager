using System.Net.Http.Headers;

namespace Ricochet.Core.Infrastructure;

public static class FileNames
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    public static string Clean(string? name, string fallback = "download")
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var cleaned = new string(name.Trim().Select(c => Array.IndexOf(Invalid, c) >= 0 ? '_' : c).ToArray()).Trim('.', ' ');
        if (cleaned.Length == 0) return fallback;
        return cleaned.Length > 180 ? cleaned[..120] + cleaned[^20..] : cleaned;
    }

    public static string FromUri(Uri uri, string fallback = "download")
    {
        var last = uri.Segments.Length > 0 ? Uri.UnescapeDataString(uri.Segments[^1]).Trim('/') : string.Empty;
        return Clean(last, string.IsNullOrEmpty(uri.Host) ? fallback : uri.Host);
    }

    public static string? FromContentDisposition(ContentDispositionHeaderValue? header)
    {
        if (header is null) return null;
        var name = header.FileNameStar ?? header.FileName;
        return string.IsNullOrWhiteSpace(name) ? null : Clean(name.Trim('"'));
    }

    /// <summary>"file.zip", "file (1).zip", ... — whichever is free, counting
    /// part files and names already claimed by other downloads.</summary>
    public static string Unique(string folder, string name, Func<string, bool>? taken = null)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (var n = 1; n < 10_000; n++)
        {
            var full = Path.Combine(folder, candidate);
            if (!File.Exists(full) && !File.Exists(full + ".ricochet") && taken?.Invoke(full) != true) return candidate;
            candidate = $"{stem} ({n}){ext}";
        }
        return $"{stem} {Guid.NewGuid():N}{ext}";
    }
}
