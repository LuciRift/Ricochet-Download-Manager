using System.Net;
using MonoTorrent;
using MonoTorrent.Client;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// BitTorrent, through MonoTorrent: magnet links, .torrent files on disk and
/// .torrent links on the web.
/// </summary>
/// <remarks>
/// One MonoTorrent engine serves every torrent, created on first use so a
/// person who never touches a torrent never opens a listening port. A
/// finished torrent seeds until it reaches the share ratio in settings, then
/// stops; seeding does not take one of the queue's slots.
/// </remarks>
public sealed class TorrentEngine : IDownloadEngine, ISeeder, ISettingsAware, IAsyncDisposable
{
    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly SemaphoreSlim _start = new(1, 1);
    private readonly Dictionary<Guid, TorrentManager> _managers = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _seeding = [];
    private readonly object _gate = new();
    private ClientEngine? _engine;
    private Settings _settings = new();

    public DownloadKind Kind => DownloadKind.Torrent;

    public bool CanHandle(Uri uri) =>
        uri.Scheme == "magnet"
        || (uri.IsFile && uri.LocalPath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
        || (uri.Scheme is "http" or "https" && uri.AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase));

    public void Apply(Settings settings)
    {
        _settings = settings;
        var engine = _engine;
        if (engine is null) return;
        var builder = new EngineSettingsBuilder(engine.Settings)
        {
            MaximumDownloadRate = (int)Math.Min(int.MaxValue, settings.GlobalLimitKbps * 1024L),
        };
        _ = engine.UpdateSettingsAsync(builder.ToSettings());
    }

    public void ItemLimitChanged(DownloadItem item)
    {
        TorrentManager? manager;
        lock (_gate) _managers.TryGetValue(item.Id, out manager);
        if (manager is null) return;
        var builder = new TorrentSettingsBuilder(manager.Settings)
        {
            MaximumDownloadRate = (int)Math.Min(int.MaxValue, item.SpeedLimit),
        };
        _ = manager.UpdateSettingsAsync(builder.ToSettings());
    }

    private async Task<ClientEngine> EngineAsync(Settings settings)
    {
        if (_engine is not null) return _engine;
        await _start.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_engine is not null) return _engine;
            var port = settings.Torrent.Port > 0 ? settings.Torrent.Port : Random.Shared.Next(49160, 65000);
            var builder = new EngineSettingsBuilder
            {
                CacheDirectory = AppPaths.Ensure(AppPaths.TorrentCache),
                AllowPortForwarding = settings.Torrent.PortForwarding,
                AutoSaveLoadFastResume = true,
                AutoSaveLoadMagnetLinkMetadata = true,
                MaximumDownloadRate = (int)Math.Min(int.MaxValue, settings.GlobalLimitKbps * 1024L),
                ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = new(IPAddress.Any, port) },
                DhtEndPoint = settings.Torrent.Dht ? new IPEndPoint(IPAddress.Any, port) : null,
            };
            _engine = new ClientEngine(builder.ToSettings());
            Log.Info($"Torrent engine listening on port {port}.");
            return _engine;
        }
        finally
        {
            _start.Release();
        }
    }

    /// <summary>Fetches or reads a .torrent and keeps a copy in the cache, so
    /// the download no longer depends on where it came from.</summary>
    private static async Task<(Torrent Torrent, string CachedPath)> LoadTorrentAsync(string source, CancellationToken cancellation)
    {
        byte[] bytes;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            bytes = await Web.GetByteArrayAsync(uri, cancellation).ConfigureAwait(false);
        else
            bytes = await File.ReadAllBytesAsync(uri?.IsFile == true ? uri.LocalPath : source, cancellation).ConfigureAwait(false);

        var torrent = Torrent.Load(bytes);
        var hash = (torrent.InfoHashes.V1 ?? torrent.InfoHashes.V2!).ToHex();
        var cached = Path.Combine(AppPaths.Ensure(AppPaths.TorrentCache), hash + ".torrent");
        if (!File.Exists(cached)) await File.WriteAllBytesAsync(cached, bytes, cancellation).ConfigureAwait(false);
        return (torrent, cached);
    }

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation)
    {
        try
        {
            if (source.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
            {
                var magnet = MagnetLink.Parse(source);
                return new ProbeResult
                {
                    Source = source,
                    Kind = Kind,
                    FileName = FileNames.Clean(magnet.Name, "Magnet " + (magnet.InfoHashes.V1 ?? magnet.InfoHashes.V2!).ToHex()[..8]),
                    TotalBytes = magnet.Size,
                    Resumable = true,
                };
            }

            var (torrent, cached) = await LoadTorrentAsync(source, cancellation).ConfigureAwait(false);
            return new ProbeResult
            {
                Source = cached,
                Kind = Kind,
                FileName = FileNames.Clean(torrent.Name),
                TotalBytes = torrent.Size,
                Resumable = true,
                Files = torrent.Files.Select((f, i) => new TorrentFileEntry { Index = i, Path = f.Path.ToString(), Size = f.Length }).ToList(),
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return ProbeResult.Fail(source, Kind, "That torrent could not be read: " + error.Message);
        }
    }

    public async Task RunAsync(DownloadJob job, CancellationToken cancellation)
    {
        var item = job.Item;
        _settings = job.Settings;
        StopSeedingWatcher(item.Id);
        job.SetState(DownloadState.Connecting);

        var engine = await EngineAsync(job.Settings).ConfigureAwait(false);
        var manager = await ManagerAsync(engine, item, cancellation).ConfigureAwait(false);
        lock (_gate) _managers[item.Id] = manager;

        try
        {
            if (manager.State is TorrentState.Stopped or TorrentState.Error)
                await manager.StartAsync().ConfigureAwait(false);

            if (!manager.HasMetadata)
            {
                await manager.WaitForMetadataAsync(cancellation).ConfigureAwait(false);
            }
            await ApplyMetadataAsync(item, manager).ConfigureAwait(false);
            job.SetState(DownloadState.Downloading);

            while (!manager.Complete || manager.PartialProgress < 100)
            {
                if (manager.State == TorrentState.Seeding) break;
                if (manager.State == TorrentState.Error)
                    throw new DownloadException("The torrent stopped: " + (manager.Error?.Exception.Message ?? "unknown error"));
                Sample(item, manager);
                await Task.Delay(500, cancellation).ConfigureAwait(false);
            }
            Sample(item, manager);
            lock (item.Gate) item.DoneBytes = item.TotalBytes ?? item.DoneBytes;
        }
        catch (OperationCanceledException)
        {
            await StopQuietlyAsync(manager).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await StopQuietlyAsync(manager).ConfigureAwait(false);
            throw;
        }

        // Finished: seed in the background, outside the queue.
        if (job.Settings.Torrent.StopSeedingAtRatio > 0)
        {
            job.SetState(DownloadState.Seeding);
            var watch = new CancellationTokenSource();
            lock (_gate) _seeding[item.Id] = watch;
            _ = SeedAsync(item, manager, job.Settings.Torrent.StopSeedingAtRatio, watch.Token);
        }
        else
        {
            await StopQuietlyAsync(manager).ConfigureAwait(false);
        }
    }

    private async Task<TorrentManager> ManagerAsync(ClientEngine engine, DownloadItem item, CancellationToken cancellation)
    {
        TorrentManager? existing;
        lock (_gate) _managers.TryGetValue(item.Id, out existing);
        if (existing is not null && engine.Torrents.Contains(existing)) return existing;

        Directory.CreateDirectory(item.Folder);
        var torrentSettings = new TorrentSettingsBuilder
        {
            MaximumDownloadRate = (int)Math.Min(int.MaxValue, item.SpeedLimit),
            CreateContainingDirectory = true,
        }.ToSettings();

        if (item.Source.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            var magnet = MagnetLink.Parse(item.Source);
            var found = engine.Torrents.FirstOrDefault(t => t.InfoHashes.Equals(magnet.InfoHashes));
            return found ?? await engine.AddAsync(magnet, item.Folder, torrentSettings).ConfigureAwait(false);
        }

        var (torrent, _) = await LoadTorrentAsync(item.Source, cancellation).ConfigureAwait(false);
        var match = engine.Torrents.FirstOrDefault(t => t.InfoHashes.Equals(torrent.InfoHashes));
        return match ?? await engine.AddAsync(torrent, item.Folder, torrentSettings).ConfigureAwait(false);
    }

    private static async Task ApplyMetadataAsync(DownloadItem item, TorrentManager manager)
    {
        var torrent = manager.Torrent!;
        var wanted = item.TorrentFiles.Count > 0
            ? item.TorrentFiles.Where(f => !f.Wanted).Select(f => f.Index).ToHashSet()
            : [];
        lock (item.Gate)
        {
            item.FileName = FileNames.Clean(torrent.Name, item.FileName);
            item.TorrentFiles = manager.Files.Select((f, i) => new TorrentFileEntry
            {
                Index = i,
                Path = f.Path.ToString(),
                Size = f.Length,
                Wanted = !wanted.Contains(i),
            }).ToList();
            item.TotalBytes = item.TorrentFiles.Where(f => f.Wanted).Sum(f => f.Size);
        }
        for (var i = 0; i < manager.Files.Count; i++)
        {
            var priority = wanted.Contains(i) ? Priority.DoNotDownload : Priority.Normal;
            if (manager.Files[i].Priority != priority)
                await manager.SetFilePriorityAsync(manager.Files[i], priority).ConfigureAwait(false);
        }
    }

    /// <summary>Turns one file of a torrent on or off while it runs.</summary>
    public async Task SetFileWantedAsync(DownloadItem item, int index, bool wanted)
    {
        TorrentManager? manager;
        lock (_gate) _managers.TryGetValue(item.Id, out manager);
        lock (item.Gate)
        {
            var entry = item.TorrentFiles.FirstOrDefault(f => f.Index == index);
            if (entry is not null) entry.Wanted = wanted;
            item.TotalBytes = item.TorrentFiles.Where(f => f.Wanted).Sum(f => f.Size);
        }
        if (manager?.HasMetadata == true && index < manager.Files.Count)
            await manager.SetFilePriorityAsync(manager.Files[index], wanted ? Priority.Normal : Priority.DoNotDownload).ConfigureAwait(false);
    }

    private static void Sample(DownloadItem item, TorrentManager manager)
    {
        lock (item.Gate)
        {
            var total = item.TotalBytes ?? manager.Torrent?.Size ?? 0;
            item.DoneBytes = (long)(manager.PartialProgress / 100.0 * total);
            item.Speed = manager.Monitor.DownloadRate;
            item.UploadSpeed = manager.Monitor.UploadRate;
            item.Peers = manager.Peers.Seeds + manager.Peers.Leechs;
            item.Seeds = manager.Peers.Seeds;
            item.Connections = manager.OpenConnections;
            item.Ratio = total > 0 ? manager.Monitor.DataBytesSent / (double)total : 0;
            for (var i = 0; i < item.TorrentFiles.Count && i < manager.Files.Count; i++)
                item.TorrentFiles[i].Progress = manager.Files[i].BitField.PercentComplete;
        }
    }

    private async Task SeedAsync(DownloadItem item, TorrentManager manager, double ratio, CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                Sample(item, manager);
                if (item.Ratio >= ratio) break;
                await Task.Delay(1000, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        await StopQuietlyAsync(manager).ConfigureAwait(false);
        lock (item.Gate)
        {
            if (item.State == DownloadState.Seeding) item.State = DownloadState.Completed;
            item.Speed = item.UploadSpeed = 0;
            item.Peers = item.Seeds = item.Connections = 0;
        }
        lock (_gate) _seeding.Remove(item.Id);
    }

    public void StopSeeding(DownloadItem item) => StopSeedingWatcher(item.Id);

    private void StopSeedingWatcher(Guid id)
    {
        CancellationTokenSource? watch;
        lock (_gate)
        {
            _seeding.Remove(id, out watch);
        }
        watch?.Cancel();
    }

    private static async Task StopQuietlyAsync(TorrentManager manager)
    {
        try
        {
            if (manager.State is not TorrentState.Stopped and not TorrentState.Stopping)
                await manager.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Log.Warn("Stopping a torrent: " + error.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        List<CancellationTokenSource> watches;
        lock (_gate) watches = [.. _seeding.Values];
        foreach (var w in watches) w.Cancel();
        if (_engine is not null)
        {
            try
            {
                await _engine.StopAllAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await _engine.SaveStateAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Log.Warn("Closing the torrent engine: " + error.Message);
            }
            _engine.Dispose();
        }
    }
}
