using Windows.ApplicationModel.DataTransfer;

namespace Ricochet.App.Services;

/// <summary>
/// Notices a downloadable link being copied. Only links that look like a
/// file, a magnet or a video page are offered, and the same link is never
/// offered twice in a row.
/// </summary>
public sealed class ClipboardWatcher : IDisposable
{
    private static readonly string[] FileLike =
    [
        ".zip", ".rar", ".7z", ".iso", ".exe", ".msi", ".msix", ".dmg", ".pkg", ".deb", ".rpm", ".appimage", ".apk",
        ".mp4", ".mkv", ".webm", ".avi", ".mov", ".mp3", ".flac", ".wav", ".m4a", ".ogg", ".pdf", ".epub",
        ".tar", ".gz", ".xz", ".bz2", ".zst", ".img", ".bin", ".torrent", ".jar", ".nupkg",
    ];

    private readonly Func<string, bool> _isVideoPage;
    private string? _last;
    private bool _enabled;

    public ClipboardWatcher(Func<string, bool> isVideoPage) => _isVideoPage = isVideoPage;

    public event Action<string>? LinkCopied;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value) Clipboard.ContentChanged += OnChanged;
            else Clipboard.ContentChanged -= OnChanged;
        }
    }

    private async void OnChanged(object? sender, object e)
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text)) return;
            var text = (await content.GetTextAsync()).Trim();
            if (text.Length is 0 or > 4096 || text.Contains('\n') || text == _last) return;
            if (!Worth(text)) return;
            _last = text;
            LinkCopied?.Invoke(text);
        }
        catch (Exception)
        {
            // Another app holding the clipboard is not worth a word.
        }
    }

    private bool Worth(string text)
    {
        if (text.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "ftp" or "ftps" or "sftp") return true;
        if (uri.Scheme is not ("http" or "https")) return false;
        if (_isVideoPage(text)) return true;
        var path = uri.AbsolutePath;
        return FileLike.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => Enabled = false;
}
