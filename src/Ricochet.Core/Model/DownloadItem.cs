using System.Text.Json.Serialization;

namespace Ricochet.Core.Model;

public enum DownloadKind { Http, Ftp, Sftp, Torrent, Video }

public enum DownloadState { Queued, Connecting, Downloading, Paused, Completed, Failed, Seeding, Processing }

/// <summary>
/// One byte range of a segmented download. <see cref="End"/> is inclusive and
/// is -1 when the size is unknown, which means "until the stream ends".
/// </summary>
public sealed class Segment
{
    public long Start { get; set; }
    public long End { get; set; }
    public long Done { get; set; }

    [JsonIgnore] public long Length => End < 0 ? long.MaxValue : End - Start + 1;
    [JsonIgnore] public bool IsFinished => End >= 0 && Done >= Length;
    [JsonIgnore] public long Position => Start + Done;
}

/// <summary>A file inside a torrent, and whether it is wanted.</summary>
public sealed class TorrentFileEntry
{
    public int Index { get; set; }
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public bool Wanted { get; set; } = true;
    public double Progress { get; set; }
}

/// <summary>
/// A download, as persisted. Runtime-only figures (speed, peers) are marked
/// JsonIgnore so a restart does not resurrect a stale speed.
/// </summary>
public sealed class DownloadItem
{
    private readonly object _gate = new();

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Source { get; set; } = string.Empty;
    public DownloadKind Kind { get; set; }
    public string Folder { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long? TotalBytes { get; set; }
    public long DoneBytes { get; set; }
    public DownloadState State { get; set; } = DownloadState.Queued;
    public bool Resumable { get; set; }
    public List<Segment> Segments { get; set; } = [];
    public string? Error { get; set; }
    public DateTimeOffset Added { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? Finished { get; set; }
    public string Category { get; set; } = Categories.Other;
    /// <summary>Bytes per second, 0 for no cap of its own.</summary>
    public long SpeedLimit { get; set; }
    /// <summary>Lower runs first.</summary>
    public long Order { get; set; }
    /// <summary>yt-dlp format expression, for video.</summary>
    public string? VideoFormat { get; set; }
    public string? VideoFormatLabel { get; set; }
    public List<TorrentFileEntry> TorrentFiles { get; set; } = [];
    /// <summary>DPAPI-sealed password for SFTP/FTP, never the plain text.</summary>
    public string? SealedSecret { get; set; }
    public string? Referrer { get; set; }

    [JsonIgnore] public double Speed { get; set; }
    [JsonIgnore] public double UploadSpeed { get; set; }
    [JsonIgnore] public int Peers { get; set; }
    [JsonIgnore] public int Seeds { get; set; }
    [JsonIgnore] public double Ratio { get; set; }
    [JsonIgnore] public int Connections { get; set; }
    [JsonIgnore] public object Gate => _gate;

    [JsonIgnore] public string FullPath => System.IO.Path.Combine(Folder, FileName);
    [JsonIgnore] public string PartPath => FullPath + ".ricochet";

    [JsonIgnore]
    public bool IsActive => State is DownloadState.Connecting or DownloadState.Downloading or DownloadState.Processing;

    [JsonIgnore]
    public double Fraction => TotalBytes is > 0 ? Math.Clamp((double)DoneBytes / TotalBytes.Value, 0, 1) : 0;

    [JsonIgnore]
    public TimeSpan? Eta => TotalBytes is > 0 && Speed > 1 ? TimeSpan.FromSeconds((TotalBytes.Value - DoneBytes) / Speed) : null;

    /// <summary>A copy of the segments, safe to draw while workers move them.</summary>
    public Segment[] SnapshotSegments()
    {
        lock (_gate) return Segments.Select(s => new Segment { Start = s.Start, End = s.End, Done = s.Done }).ToArray();
    }
}
