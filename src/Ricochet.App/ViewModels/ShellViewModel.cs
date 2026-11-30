using Ricochet.App.Services;
using Ricochet.Core;
using Ricochet.Core.Engines;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.ViewModels;

/// <summary>
/// Everything the window shows, and the one place the download manager is
/// owned. Pages bind to the lists and the settings hanging off this.
/// </summary>
public sealed class ShellViewModel : Observable, IAsyncDisposable
{
    private readonly Action<Action> _onUi;
    private readonly Dictionary<Guid, DownloadRow> _rows = [];
    private bool _addOpen;
    private string _status = "Idle";
    private bool _live;
    private int _activeCount;
    private string _speedLabel = "0 B/s";
    private string _speedCaption = "Nothing running";
    private string? _clipboardOffer;
    private string? _ignoreClipboard;
    private bool _anyRunning;

    public ShellViewModel(Action<Action> onUi)
    {
        _onUi = onUi;
        Settings = JsonStore.Load<Settings>(AppPaths.Preferences);
        Tools = new ToolManager();
        Manager = DownloadManager.CreateDefault(Settings, Tools);
        Updater = new Updater();
        Notifications = new Notifications();
        Clipboard = new ClipboardWatcher(link => Manager.EngineFor(link)?.Kind == DownloadKind.Video);

        Downloads = new DownloadListViewModel(this, "Downloads", "TRANSFER QUEUE", "Nothing here yet",
            "Paste a link with Add, copy one anywhere and Ricochet will offer to take it, or open a ricochet:// link.", "", _ => true);
        Torrents = new DownloadListViewModel(this, "Torrents", "PEER TO PEER", "No torrents",
            "Add a magnet link or a .torrent file. Finished torrents seed until they reach the ratio in Settings.", "", i => i.Kind == DownloadKind.Torrent);
        Videos = new DownloadListViewModel(this, "Video", "FROM THE WEB", "No videos",
            "Paste a link to a video page (YouTube, Vimeo, Twitch and many more) and choose a quality.", "", i => i.Kind == DownloadKind.Video);
        Scheduler = new SchedulerViewModel(this);
        SettingsPage = new SettingsViewModel(this);
        Add = new AddDownloadViewModel(this);

        foreach (var item in Manager.Items) _rows[item.Id] = new DownloadRow(item);
        Manager.Ticked += () => _onUi(Tick);
        Manager.Added += item => _onUi(() => { _rows.TryAdd(item.Id, new DownloadRow(item)); RebuildLists(); });
        Manager.Removed += item => _onUi(() => { _rows.Remove(item.Id); RebuildLists(); });
        Manager.Completed += item => _onUi(() =>
        {
            if (Settings.Notifications) Notifications.Finished(item);
        });
        Manager.Failed += item => _onUi(() =>
        {
            if (Settings.Notifications) Notifications.Failed(item);
        });
        Manager.QueueFinished += () => _onUi(() => Power.After(Settings.Schedule.AfterQueue));

        PauseAll = new Command(() => { if (AnyRunning) Manager.PauseAll(); else Manager.ResumeAll(); Tick(); });
        OpenAddCommand = new Command(() => OpenAdd(null));
        AcceptClipboard = new Command(() =>
        {
            var link = ClipboardOffer;
            ClipboardOffer = null;
            if (link is not null) OpenAdd(link);
        });
        DismissClipboard = new Command(() => ClipboardOffer = null);

        Clipboard.LinkCopied += link => _onUi(() => OnLinkCopied(link));
        Clipboard.Enabled = Settings.WatchClipboard;
        RebuildLists();
    }

    public Settings Settings { get; }
    public ToolManager Tools { get; }
    public DownloadManager Manager { get; }
    public Updater Updater { get; }
    public Notifications Notifications { get; }
    public ClipboardWatcher Clipboard { get; }

    public DownloadListViewModel Downloads { get; }
    public DownloadListViewModel Torrents { get; }
    public DownloadListViewModel Videos { get; }
    public SchedulerViewModel Scheduler { get; }
    public SettingsViewModel SettingsPage { get; }
    public AddDownloadViewModel Add { get; }

    public Command PauseAll { get; }
    public Command OpenAddCommand { get; }
    public Command AcceptClipboard { get; }
    public Command DismissClipboard { get; }

    public IEnumerable<DownloadRow> Rows => _rows.Values;

    /// <summary>The last minute of total speed, for the rail's graph.</summary>
    public Queue<double> SpeedHistory { get; } = new();

    /// <summary>Asked by the window to bring the Downloads page forward.</summary>
    public event Action? ShowDownloadsRequested;
    /// <summary>Asked by the window when the Add sheet opens, to focus it.</summary>
    public event Action? AddOpened;
    /// <summary>Twice a second, after everything has been re-read.</summary>
    public event Action? Ticked;

    public bool WindowVisible { get; set; } = true;

    public bool AddOpen
    {
        get => _addOpen;
        set => Set(ref _addOpen, value);
    }

    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool Live { get => _live; private set => Set(ref _live, value); }
    public int ActiveCount { get => _activeCount; private set => Set(ref _activeCount, value); }
    public string SpeedLabel { get => _speedLabel; private set => Set(ref _speedLabel, value); }
    public string SpeedCaption { get => _speedCaption; private set => Set(ref _speedCaption, value); }
    public int TorrentCount => _rows.Values.Count(r => r.Item.Kind == DownloadKind.Torrent && (r.Item.IsActive || r.Item.State == DownloadState.Seeding));
    public int VideoCount => _rows.Values.Count(r => r.Item.Kind == DownloadKind.Video && r.Item.IsActive);

    public bool AnyRunning
    {
        get => _anyRunning;
        private set
        {
            if (Set(ref _anyRunning, value))
            {
                Raise(nameof(PauseAllGlyph));
                Raise(nameof(PauseAllTip));
            }
        }
    }

    public string PauseAllGlyph => AnyRunning ? "" : "";
    public string PauseAllTip => AnyRunning ? "Pause everything" : "Resume everything paused";

    public string? ClipboardOffer
    {
        get => _clipboardOffer;
        set
        {
            if (Set(ref _clipboardOffer, value))
            {
                Raise(nameof(HasClipboardOffer));
                Raise(nameof(ClipboardName));
            }
        }
    }

    public bool HasClipboardOffer => _clipboardOffer is not null;
    public string ClipboardName => _clipboardOffer is null ? string.Empty : NameOf(_clipboardOffer);

    public void OnUi(Action work) => _onUi(work);

    public void OpenAdd(string? prefill)
    {
        Add.Reset(prefill);
        AddOpen = true;
        AddOpened?.Invoke();
    }

    public void ShowDownloads() => ShowDownloadsRequested?.Invoke();

    /// <summary>Links from the command line, a ricochet:// link or a redirect.</summary>
    public void AddFromArguments(IReadOnlyList<string> sources)
    {
        if (sources.Count == 0) return;
        OpenAdd(string.Join(Environment.NewLine, sources));
    }

    public void IgnoreNextClipboard(string text) => _ignoreClipboard = text;

    private void OnLinkCopied(string link)
    {
        if (link == _ignoreClipboard) return;
        if (_rows.Values.Any(r => r.Item.Source == link)) return;
        if (WindowVisible)
        {
            ClipboardOffer = link;
        }
        else if (Settings.Notifications)
        {
            Notifications.LinkCopied(link, NameOf(link));
        }
    }

    private static string NameOf(string link)
    {
        if (link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
        {
            var dn = link.Split('&', '?').FirstOrDefault(p => p.StartsWith("dn=", StringComparison.OrdinalIgnoreCase));
            return dn is null ? "Magnet link" : Uri.UnescapeDataString(dn[3..].Replace('+', ' '));
        }
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) ? FileNames.FromUri(uri) + " · " + uri.Host : link;
    }

    public void SaveSettings()
    {
        try
        {
            JsonStore.Save(AppPaths.Preferences, Settings);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not save settings: " + error.Message);
        }
        Manager.ApplySettings(Settings);
    }

    private void RebuildLists()
    {
        Downloads.Rebuild();
        Torrents.Rebuild();
        Videos.Rebuild();
        Raise(nameof(TorrentCount));
        Raise(nameof(VideoCount));
    }

    private void Tick()
    {
        foreach (var item in Manager.Items)
        {
            if (_rows.TryGetValue(item.Id, out var row)) row.Refresh();
            else _rows[item.Id] = new DownloadRow(item);
        }
        RebuildLists();

        var active = _rows.Values.Count(r => r.Item.IsActive);
        var seeding = _rows.Values.Count(r => r.Item.State == DownloadState.Seeding);
        ActiveCount = active;
        AnyRunning = active > 0 || _rows.Values.Any(r => r.Item.State == DownloadState.Queued);
        var speed = Manager.TotalSpeed;
        SpeedHistory.Enqueue(speed);
        while (SpeedHistory.Count > 60) SpeedHistory.Dequeue();
        SpeedLabel = Sizes.Rate(speed);
        Live = active > 0;
        Status = active > 0
            ? $"{active} active · {Sizes.Rate(speed)}"
            : seeding > 0 ? $"Seeding {seeding}" : !Manager.ScheduleOpen && Manager.QueuedCount > 0 ? "Waiting for schedule" : "Idle";
        SpeedCaption = active > 0 ? $"{active} running" + (Manager.QueuedCount > 0 ? $" · {Manager.QueuedCount} queued" : string.Empty)
            : Manager.QueuedCount > 0 ? $"{Manager.QueuedCount} queued" : "Nothing running";

        Downloads.Tick();
        Torrents.Tick();
        Videos.Tick();
        Scheduler.Tick();
        Ticked?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        Clipboard.Dispose();
        Notifications.Dispose();
        await Manager.DisposeAsync();
    }
}
