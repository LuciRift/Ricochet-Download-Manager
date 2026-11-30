namespace Ricochet.Core.Model;

/// <summary>A choice of quality for a video link.</summary>
public sealed record VideoFormat(string Expression, string Label, long? ApproxBytes);

/// <summary>What a link turned out to be, before anything is downloaded.</summary>
public sealed class ProbeResult
{
    public required string Source { get; init; }
    public DownloadKind Kind { get; init; }
    public string FileName { get; init; } = "download";
    public long? TotalBytes { get; init; }
    public bool Resumable { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<VideoFormat> Formats { get; init; } = [];
    public IReadOnlyList<TorrentFileEntry> Files { get; init; } = [];
    /// <summary>The link needs yt-dlp and ffmpeg, which are not installed yet.</summary>
    public bool NeedsTools { get; init; }
    public bool Ok => Error is null;

    public static ProbeResult Fail(string source, DownloadKind kind, string error) =>
        new() { Source = source, Kind = kind, Error = error };
}
