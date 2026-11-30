using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>A failure worth showing to a person as it is.</summary>
public sealed class DownloadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What an engine gets to run one download.</summary>
public sealed class DownloadJob
{
    public required DownloadItem Item { get; init; }
    public required Settings Settings { get; init; }
    /// <summary>Global cap first, then the item's own.</summary>
    public required IReadOnlyList<Throttle> Throttles { get; init; }

    public void SetState(DownloadState state)
    {
        lock (Item.Gate) Item.State = state;
    }

    public void AddBytes(int count)
    {
        lock (Item.Gate) Item.DoneBytes += count;
    }
}

/// <summary>
/// One way of fetching things. Pausing is cancellation: an engine stops when
/// its token is cancelled and leaves enough on the item and on disk for the
/// next <see cref="RunAsync"/> to carry on from where it was.
/// </summary>
public interface IDownloadEngine
{
    DownloadKind Kind { get; }

    bool CanHandle(Uri uri);

    Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation);

    /// <summary>Returns when the file is complete; throws on failure.</summary>
    Task RunAsync(DownloadJob job, CancellationToken cancellation);
}

internal static class EngineHelpers
{
    public static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt - 1)));

    /// <summary>Moves the finished part file to its name, choosing another
    /// name if something has taken it since the download began.</summary>
    public static void Finish(DownloadItem item)
    {
        var target = item.FullPath;
        if (File.Exists(target))
        {
            item.FileName = FileNames.Unique(item.Folder, item.FileName);
            target = item.FullPath;
        }
        File.Move(item.PartPath, target);
    }

    public static (string? User, string? Password) Credentials(Uri uri, string? sealedSecret)
    {
        string? user = null, password = null;
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var parts = uri.UserInfo.Split(':', 2);
            user = Uri.UnescapeDataString(parts[0]);
            if (parts.Length > 1) password = Uri.UnescapeDataString(parts[1]);
        }
        return (user, Secrets.Open(sealedSecret) ?? password);
    }

    public static FileStream OpenAppend(string path, out long existing)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true);
        existing = stream.Length;
        stream.Seek(existing, SeekOrigin.Begin);
        return stream;
    }
}
