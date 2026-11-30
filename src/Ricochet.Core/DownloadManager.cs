using Ricochet.Core.Engines;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core;

/// <summary>What to add: a link, and the choices made about it.</summary>
public sealed class AddRequest
{
    public required string Source { get; init; }
    public ProbeResult? Probe { get; init; }
    public string? Folder { get; init; }
    public string? FileName { get; init; }
    public string? Category { get; init; }
    public string? VideoFormat { get; init; }
    public string? VideoFormatLabel { get; init; }
    public IReadOnlyCollection<int>? SkippedFiles { get; init; }
    public bool StartNow { get; init; } = true;
}

/// <summary>
/// Owns every download: the list, the queue, which ones are running, and the
/// file they are all saved in.
/// </summary>
/// <remarks>
/// A half-second tick does the bookkeeping: speeds, starting whatever the
/// queue and the schedule now allow, and saving when something changed. The
/// UI listens to <see cref="Ticked"/> and re-reads; it never needs an event
/// per byte.
/// </remarks>
public sealed class DownloadManager : IAsyncDisposable
{
    private readonly List<DownloadItem> _items = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _running = [];
    private readonly Dictionary<Guid, Throttle> _itemThrottles = [];
    private readonly Dictionary<Guid, (long Bytes, DateTime At)> _samples = [];
    private readonly HashSet<Guid> _heldBySchedule = [];
    private readonly object _gate = new();
    private readonly Timer _timer;
    private readonly string _store;
    private readonly HttpClientFactory _http = new();
    private bool _dirty;
    private bool _hadWork;
    private bool _disposed;
    private DateTime _lastSave = DateTime.MinValue;

    public DownloadManager(Settings settings, string? storePath = null, IEnumerable<IDownloadEngine>? engines = null)
    {
        Settings = settings;
        _store = storePath ?? AppPaths.Downloads;
        Http = new HttpEngine(_http) { Settings = settings };
        // HTTP is always there; the others are added by the app.
        Engines = [Http, .. engines ?? []];
        foreach (var engine in Engines.OfType<ISettingsAware>()) engine.Apply(settings);
        Global = new Throttle(settings.GlobalLimitKbps * 1024L);

        foreach (var item in JsonStore.Load<List<DownloadItem>>(_store))
        {
            // Anything that was mid-flight when Ricochet closed waits in the
            // queue again; nothing restarts on its own after a crash loop.
            if (item.State is DownloadState.Connecting or DownloadState.Downloading or DownloadState.Processing)
                item.State = DownloadState.Queued;
            if (item.State == DownloadState.Seeding) item.State = DownloadState.Completed;
            _items.Add(item);
        }

        _timer = new Timer(_ => Tick(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
    }

    /// <summary>Every engine Ricochet ships, for the app.</summary>
    public static DownloadManager CreateDefault(Settings settings, ToolManager tools, string? storePath = null) =>
        new(settings, storePath, [new VideoEngine(tools), new TorrentEngine(), new FtpEngine(), new SftpEngine()]);

    public Settings Settings { get; private set; }
    public HttpEngine Http { get; }
    public List<IDownloadEngine> Engines { get; }
    public Throttle Global { get; }
    public double TotalSpeed { get; private set; }
    public double TotalUpload { get; private set; }

    /// <summary>Raised from a pool thread every half second.</summary>
    public event Action? Ticked;
    public event Action<DownloadItem>? Added;
    public event Action<DownloadItem>? Removed;
    public event Action<DownloadItem>? Completed;
    public event Action<DownloadItem>? Failed;
    /// <summary>The queue ran dry after having had work, for the
    /// shut-down-when-done option.</summary>
    public event Action? QueueFinished;

    public IReadOnlyList<DownloadItem> Items
    {
        get { lock (_gate) return [.. _items]; }
    }

    public int ActiveCount
    {
        get { lock (_gate) return _items.Count(i => i.IsActive); }
    }

    public int QueuedCount
    {
        get { lock (_gate) return _items.Count(i => i.State == DownloadState.Queued); }
    }

    public bool ScheduleOpen => Scheduler.IsOpen(Settings.Schedule, DateTime.Now);

    public void ApplySettings(Settings settings)
    {
        Settings = settings;
        Http.Settings = settings;
        Global.BytesPerSecond = settings.GlobalLimitKbps * 1024L;
        foreach (var engine in Engines.OfType<ISettingsAware>()) engine.Apply(settings);
        MarkDirty();
    }

    public IDownloadEngine? EngineFor(string source, DownloadKind? kind = null)
    {
        if (kind is not null) return Engines.FirstOrDefault(e => e.Kind == kind);
        var trimmed = source.Trim();
        if (trimmed.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(trimmed))
            return Engines.FirstOrDefault(e => e.Kind == DownloadKind.Torrent);
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return null;
        // A .torrent wins over the site it is on; a video site wins over
        // plain HTTP, so a YouTube page is a video and not an HTML file.
        return Engines.OrderBy(e => e.Kind switch
        {
            DownloadKind.Torrent => 0,
            DownloadKind.Http => 2,
            _ => 1,
        }).FirstOrDefault(e => e.CanHandle(uri));
    }

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation = default)
    {
        var engine = EngineFor(source);
        if (engine is null) return ProbeResult.Fail(source, DownloadKind.Http, "Ricochet does not know how to download that link.");
        try
        {
            return await engine.ProbeAsync(source.Trim(), cancellation).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return ProbeResult.Fail(source, engine.Kind, error.Message);
        }
    }

    /// <summary>Resolves the folder a download lands in.</summary>
    public string FolderFor(string category, string? chosen = null)
    {
        var root = string.IsNullOrWhiteSpace(chosen) ? Settings.DownloadFolder : chosen;
        return Settings.SortIntoCategories && string.IsNullOrWhiteSpace(chosen) ? Path.Combine(root, category) : root;
    }

    public DownloadItem Add(AddRequest request)
    {
        var probe = request.Probe;
        var engine = EngineFor(request.Source, probe?.Kind)
            ?? throw new DownloadException("Ricochet does not know how to download that link.");
        var source = request.Source.Trim();
        string? sealedSecret = null;

        // A password typed into an ftp:// or sftp:// link is sealed to this
        // Windows account and taken out of the link that is saved.
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':') && engine.Kind is DownloadKind.Ftp or DownloadKind.Sftp)
        {
            var parts = uri.UserInfo.Split(':', 2);
            sealedSecret = Secrets.Seal(Uri.UnescapeDataString(parts[1]));
            source = new UriBuilder(uri) { Password = string.Empty }.Uri.ToString();
        }

        var name = FileNames.Clean(request.FileName ?? probe?.FileName ?? (uri is not null ? FileNames.FromUri(uri) : "download"));
        var category = request.Category ?? Categories.For(name, engine.Kind);
        var folder = FolderFor(category, request.Folder);

        DownloadItem item;
        lock (_gate)
        {
            if (engine.Kind is not DownloadKind.Torrent and not DownloadKind.Video)
                name = FileNames.Unique(folder, name, full => _items.Any(i => string.Equals(i.FullPath, full, StringComparison.OrdinalIgnoreCase)));

            item = new DownloadItem
            {
                Source = source,
                Kind = engine.Kind,
                Folder = folder,
                FileName = name,
                TotalBytes = probe?.TotalBytes,
                Resumable = probe?.Resumable ?? false,
                Category = category,
                VideoFormat = request.VideoFormat,
                VideoFormatLabel = request.VideoFormatLabel,
                SealedSecret = sealedSecret,
                State = request.StartNow ? DownloadState.Queued : DownloadState.Paused,
                Order = (_items.Count == 0 ? 0 : _items.Max(i => i.Order)) + 1,
                TorrentFiles = probe?.Files.Select(f => new TorrentFileEntry
                {
                    Index = f.Index,
                    Path = f.Path,
                    Size = f.Size,
                    Wanted = request.SkippedFiles?.Contains(f.Index) != true,
                }).ToList() ?? [],
            };
            _items.Add(item);
        }

        Log.Info($"Added {item.FileName} ({item.Kind}).");
        Added?.Invoke(item);
        MarkDirty();
        Pump();
        return item;
    }

    public void Start(Guid id)
    {
        var item = Find(id);
        if (item is null || item.IsActive || item.State == DownloadState.Seeding) return;
        lock (item.Gate)
        {
            if (item.State == DownloadState.Completed) return;
            item.State = DownloadState.Queued;
            item.Error = null;
        }
        _heldBySchedule.Remove(id);
        MarkDirty();
        Pump();
    }

    /// <summary>Starts it now, ahead of the queue and past the concurrency
    /// limit, because a person asked for this one.</summary>
    public void StartNow(Guid id)
    {
        var item = Find(id);
        if (item is null || item.IsActive || item.State is DownloadState.Completed or DownloadState.Seeding) return;
        Launch(item);
    }

    public void Pause(Guid id)
    {
        var item = Find(id);
        if (item is null) return;
        CancellationTokenSource? running;
        lock (_gate) _running.TryGetValue(id, out running);
        if (running is not null)
        {
            running.Cancel();
        }
        else if (item.State == DownloadState.Seeding)
        {
            foreach (var engine in Engines.OfType<ISeeder>()) engine.StopSeeding(item);
            lock (item.Gate) item.State = DownloadState.Completed;
        }
        else if (item.State is DownloadState.Queued or DownloadState.Failed)
        {
            lock (item.Gate) item.State = DownloadState.Paused;
        }
        MarkDirty();
    }

    public void PauseAll()
    {
        foreach (var item in Items.Where(i => i.IsActive || i.State == DownloadState.Queued)) Pause(item.Id);
    }

    public void ResumeAll()
    {
        foreach (var item in Items.Where(i => i.State is DownloadState.Paused or DownloadState.Failed)) Start(item.Id);
    }

    public async Task RemoveAsync(Guid id, bool deleteFiles)
    {
        var item = Find(id);
        if (item is null) return;
        CancellationTokenSource? running;
        lock (_gate) _running.TryGetValue(id, out running);
        if (running is not null)
        {
            running.Cancel();
            // Give the engine a moment to let go of the part file.
            for (var i = 0; i < 40 && IsRunning(id); i++) await Task.Delay(50).ConfigureAwait(false);
        }
        foreach (var engine in Engines.OfType<ISeeder>()) engine.StopSeeding(item);

        lock (_gate) _items.Remove(item);
        try
        {
            if (File.Exists(item.PartPath)) File.Delete(item.PartPath);
            if (deleteFiles)
            {
                if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
                else if (item.Kind == DownloadKind.Torrent && Directory.Exists(item.FullPath)) Directory.Delete(item.FullPath, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not delete {item.FileName}: {error.Message}");
        }
        Removed?.Invoke(item);
        MarkDirty();
    }

    public void ClearCompleted()
    {
        List<DownloadItem> done;
        lock (_gate)
        {
            done = _items.Where(i => i.State == DownloadState.Completed).ToList();
            foreach (var item in done) _items.Remove(item);
        }
        foreach (var item in done) Removed?.Invoke(item);
        MarkDirty();
    }

    /// <summary>Moves a queued item earlier (-1) or later (+1).</summary>
    public void Move(Guid id, int direction)
    {
        lock (_gate)
        {
            var ordered = _items.OrderBy(i => i.Order).ToList();
            var index = ordered.FindIndex(i => i.Id == id);
            var swap = index + Math.Sign(direction);
            if (index < 0 || swap < 0 || swap >= ordered.Count) return;
            (ordered[index].Order, ordered[swap].Order) = (ordered[swap].Order, ordered[index].Order);
        }
        MarkDirty();
    }

    public void SetSpeedLimit(Guid id, long bytesPerSecond)
    {
        var item = Find(id);
        if (item is null) return;
        item.SpeedLimit = Math.Max(0, bytesPerSecond);
        lock (_gate)
        {
            if (_itemThrottles.TryGetValue(id, out var throttle)) throttle.BytesPerSecond = item.SpeedLimit;
        }
        foreach (var engine in Engines.OfType<ISettingsAware>()) engine.ItemLimitChanged(item);
        MarkDirty();
    }

    public DownloadItem? Find(Guid id)
    {
        lock (_gate) return _items.FirstOrDefault(i => i.Id == id);
    }

    public bool IsRunning(Guid id)
    {
        lock (_gate) return _running.ContainsKey(id);
    }

    public void MarkDirty() => _dirty = true;

    /// <summary>Starts whatever the queue, the limit and the schedule allow.</summary>
    private void Pump()
    {
        if (_disposed) return;
        var open = ScheduleOpen;
        List<DownloadItem> toStart = [];
        List<CancellationTokenSource> toHold = [];
        lock (_gate)
        {
            if (!open)
            {
                // The window closed: what was started by the queue goes back
                // into it, to carry on when the window opens again.
                foreach (var (id, cts) in _running)
                {
                    if (_heldBySchedule.Add(id)) toHold.Add(cts);
                }
            }
            else
            {
                var slots = Math.Max(1, Settings.MaxConcurrent) - _running.Count;
                toStart = _items.Where(i => i.State == DownloadState.Queued && !_running.ContainsKey(i.Id))
                    .OrderBy(i => i.Order).Take(Math.Max(0, slots)).ToList();
            }
        }
        foreach (var cts in toHold) cts.Cancel();
        foreach (var item in toStart) Launch(item);
    }

    private void Launch(DownloadItem item)
    {
        var engine = EngineFor(item.Source, item.Kind);
        if (engine is null)
        {
            lock (item.Gate)
            {
                item.State = DownloadState.Failed;
                item.Error = "No engine can handle this download.";
            }
            return;
        }

        var cts = new CancellationTokenSource();
        Throttle itemThrottle;
        lock (_gate)
        {
            if (_running.ContainsKey(item.Id)) return;
            _running[item.Id] = cts;
            if (!_itemThrottles.TryGetValue(item.Id, out itemThrottle!))
                _itemThrottles[item.Id] = itemThrottle = new Throttle(item.SpeedLimit);
            _hadWork = true;
        }

        lock (item.Gate)
        {
            item.State = DownloadState.Connecting;
            item.Error = null;
        }

        var job = new DownloadJob { Item = item, Settings = Settings, Throttles = [Global, itemThrottle] };
        _ = Task.Run(() => RunAsync(engine, job, cts));
    }

    private async Task RunAsync(IDownloadEngine engine, DownloadJob job, CancellationTokenSource cts)
    {
        var item = job.Item;
        Log.Info($"Starting {item.FileName}.");
        try
        {
            await engine.RunAsync(job, cts.Token).ConfigureAwait(false);
            lock (item.Gate)
            {
                if (item.State != DownloadState.Seeding) item.State = DownloadState.Completed;
                item.Finished = DateTimeOffset.Now;
                item.Speed = 0;
                item.Error = null;
            }
            Log.Info($"Finished {item.FileName}.");
            Completed?.Invoke(item);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            bool held;
            lock (_gate) held = _heldBySchedule.Contains(item.Id);
            lock (item.Gate)
            {
                item.State = held ? DownloadState.Queued : DownloadState.Paused;
                item.Speed = 0;
            }
            Log.Info($"{(held ? "Held by the schedule" : "Paused")}: {item.FileName}.");
        }
        catch (Exception error)
        {
            lock (item.Gate)
            {
                item.State = DownloadState.Failed;
                item.Error = error is DownloadException or HttpRequestException or IOException ? error.Message : $"{error.GetType().Name}: {error.Message}";
                item.Speed = 0;
            }
            Log.Error($"{item.FileName}: {item.Error}");
            Failed?.Invoke(item);
        }
        finally
        {
            lock (_gate) _running.Remove(item.Id);
            cts.Dispose();
            MarkDirty();
            Pump();
        }
    }

    private void Tick()
    {
        if (_disposed) return;
        var now = DateTime.UtcNow;
        double total = 0, upload = 0;
        foreach (var item in Items)
        {
            if (item.IsActive && item.Kind is not DownloadKind.Torrent and not DownloadKind.Video)
            {
                long done;
                lock (item.Gate) done = item.DoneBytes;
                if (_samples.TryGetValue(item.Id, out var last))
                {
                    var seconds = (now - last.At).TotalSeconds;
                    if (seconds > 0)
                    {
                        var instant = Math.Max(0, (done - last.Bytes) / seconds);
                        // Smoothed, so the number can be read.
                        item.Speed = item.Speed <= 0 ? instant : item.Speed * 0.7 + instant * 0.3;
                    }
                }
                _samples[item.Id] = (done, now);
                item.Connections = HttpEngine.OpenConnections(item);
            }
            else if (!item.IsActive && item.State != DownloadState.Seeding)
            {
                _samples.Remove(item.Id);
                item.Speed = 0;
                item.Connections = 0;
            }
            total += item.Speed;
            upload += item.UploadSpeed;
        }
        TotalSpeed = total;
        TotalUpload = upload;

        Pump();

        bool idle;
        lock (_gate) idle = _running.Count == 0 && !_items.Any(i => i.State == DownloadState.Queued);
        if (idle && _hadWork && ScheduleOpen)
        {
            _hadWork = false;
            QueueFinished?.Invoke();
        }

        if (_dirty && (DateTime.UtcNow - _lastSave).TotalSeconds >= 2) Save();
        Ticked?.Invoke();
    }

    public void Save()
    {
        _dirty = false;
        _lastSave = DateTime.UtcNow;
        try
        {
            List<DownloadItem> snapshot;
            lock (_gate) snapshot = [.. _items];
            // Segments are copied under each item's lock so a worker cannot
            // move one halfway through being written.
            var copies = snapshot.Select(i =>
            {
                lock (i.Gate)
                {
                    return new DownloadItem
                    {
                        Id = i.Id, Source = i.Source, Kind = i.Kind, Folder = i.Folder, FileName = i.FileName,
                        TotalBytes = i.TotalBytes, DoneBytes = i.DoneBytes, State = i.State, Resumable = i.Resumable,
                        Segments = [.. i.Segments.Select(s => new Segment { Start = s.Start, End = s.End, Done = s.Done })],
                        Error = i.Error, Added = i.Added, Finished = i.Finished, Category = i.Category,
                        SpeedLimit = i.SpeedLimit, Order = i.Order, VideoFormat = i.VideoFormat,
                        VideoFormatLabel = i.VideoFormatLabel, TorrentFiles = [.. i.TorrentFiles],
                        SealedSecret = i.SealedSecret, Referrer = i.Referrer,
                    };
                }
            }).ToList();
            JsonStore.Save(_store, copies);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _dirty = true;
            Log.Warn("Could not save the download list: " + error.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _timer.DisposeAsync().ConfigureAwait(false);
        List<CancellationTokenSource> running;
        lock (_gate) running = [.. _running.Values];
        foreach (var cts in running)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
        for (var i = 0; i < 60 && _running.Count > 0; i++) await Task.Delay(50).ConfigureAwait(false);
        foreach (var engine in Engines.OfType<IAsyncDisposable>()) await engine.DisposeAsync().ConfigureAwait(false);
        Save();
        _http.Dispose();
    }
}

/// <summary>An engine that wants to hear about settings changes.</summary>
public interface ISettingsAware
{
    void Apply(Settings settings);
    void ItemLimitChanged(DownloadItem item);
}

/// <summary>An engine that keeps working on an item after it completes.</summary>
public interface ISeeder
{
    void StopSeeding(DownloadItem item);
}
