using System.Globalization;
using Ricochet.Core.Model;

namespace Ricochet.App.Design;

/// <summary>Turning values into the words a person would use for them.</summary>
public static class Humanise
{
    /// <summary>How long ago, coarse past an hour.</summary>
    public static string Ago(DateTimeOffset? at, DateTimeOffset? now = null)
    {
        if (at is null) return "Never";

        var span = (now ?? DateTimeOffset.Now) - at.Value;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        if (span.TotalSeconds < 45) return "Just now";
        if (span.TotalMinutes < 60) return $"{Math.Max(1, (int)span.TotalMinutes)} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} hr ago";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} days ago";
        return at.Value.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }

    public static string FullStamp(DateTimeOffset? at) =>
        at is null ? "-" : at.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

    /// <summary>The tone key a state is coloured by (see <see cref="Tone"/>).</summary>
    public static string ToneOf(DownloadState state) => state switch
    {
        DownloadState.Connecting or DownloadState.Downloading or DownloadState.Processing => "active",
        DownloadState.Completed => "done",
        DownloadState.Seeding => "seeding",
        DownloadState.Failed => "failed",
        _ => "idle",
    };

    public static string StateLabel(DownloadState state) => state switch
    {
        DownloadState.Queued => "Queued",
        DownloadState.Connecting => "Connecting",
        DownloadState.Downloading => "Downloading",
        DownloadState.Paused => "Paused",
        DownloadState.Completed => "Done",
        DownloadState.Failed => "Failed",
        DownloadState.Seeding => "Seeding",
        DownloadState.Processing => "Merging",
        _ => state.ToString(),
    };

    public static string KindLabel(DownloadKind kind) => kind switch
    {
        DownloadKind.Http => "HTTP",
        DownloadKind.Ftp => "FTP",
        DownloadKind.Sftp => "SFTP",
        DownloadKind.Torrent => "Torrent",
        DownloadKind.Video => "Video",
        _ => kind.ToString(),
    };

    /// <summary>Segoe Fluent glyph for a category.</summary>
    public static string Glyph(string category, DownloadKind kind) => kind switch
    {
        DownloadKind.Torrent => "",
        DownloadKind.Video => "",
        _ => category switch
        {
            Categories.Video => "",
            Categories.Music => "",
            Categories.Archives => "",
            Categories.Programs => "",
            Categories.Documents => "",
            Categories.Images => "",
            _ => "",
        },
    };
}
