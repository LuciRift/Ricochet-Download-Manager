namespace Ricochet.Core.Model;

/// <summary>Sorts downloads into folders by what they are.</summary>
public static class Categories
{
    public const string Video = "Video";
    public const string Music = "Music";
    public const string Archives = "Archives";
    public const string Programs = "Programs";
    public const string Documents = "Documents";
    public const string Images = "Images";
    public const string Other = "Other";

    public static readonly string[] All = [Video, Music, Archives, Programs, Documents, Images, Other];

    private static readonly Dictionary<string, string> ByExtension = Build();

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string category, params string[] extensions)
        {
            foreach (var e in extensions) map["." + e] = category;
        }
        Add(Video, "mp4", "mkv", "webm", "avi", "mov", "m4v", "wmv", "flv", "ts", "mpg", "mpeg");
        Add(Music, "mp3", "flac", "wav", "m4a", "aac", "ogg", "opus", "wma", "alac");
        Add(Archives, "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "iso", "img", "dmg");
        Add(Programs, "exe", "msi", "msix", "msixbundle", "appx", "bat", "cmd", "ps1", "apk", "deb", "rpm", "appimage");
        Add(Documents, "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "md", "epub", "csv", "odt", "rtf");
        Add(Images, "png", "jpg", "jpeg", "gif", "webp", "bmp", "svg", "tif", "tiff", "heic", "avif", "psd");
        return map;
    }

    public static string For(string fileName, DownloadKind kind)
    {
        if (kind == DownloadKind.Video) return Video;
        var ext = Path.GetExtension(fileName);
        return ext.Length > 0 && ByExtension.TryGetValue(ext, out var c) ? c : Other;
    }
}
