using Ricochet.App.Design;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.ViewModels;

/// <summary>
/// One download as the list shows it. Re-read from the item twice a second;
/// only what changed is announced, so a quiet list costs nothing to redraw.
/// </summary>
public sealed class DownloadRow : Observable
{
    private string _name = string.Empty;
    private string _tone = "idle";
    private string _stateLabel = string.Empty;
    private double _progress;
    private bool _indeterminate;
    private string _line = string.Empty;
    private string _sizeChip = string.Empty;
    private string _when = string.Empty;
    private string _glyph = "";
    private bool _isActive;
    private bool _canPause;
    private bool _canResume;

    public DownloadRow(DownloadItem item)
    {
        Item = item;
        Refresh();
    }

    public DownloadItem Item { get; }
    public Guid Id => Item.Id;

    /// <summary>The last minute of speeds, newest last, for the graph.</summary>
    public Queue<double> History { get; } = new();

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Tone { get => _tone; private set => Set(ref _tone, value); }
    public string StateLabel { get => _stateLabel; private set => Set(ref _stateLabel, value); }
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public bool Indeterminate { get => _indeterminate; private set => Set(ref _indeterminate, value); }
    public string Line { get => _line; private set => Set(ref _line, value); }
    public string SizeChip { get => _sizeChip; private set => Set(ref _sizeChip, value); }
    public string When { get => _when; private set => Set(ref _when, value); }
    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }
    public bool IsActive { get => _isActive; private set => Set(ref _isActive, value); }
    public bool CanPause { get => _canPause; private set => Set(ref _canPause, value); }
    public bool CanResume { get => _canResume; private set => Set(ref _canResume, value); }

    public string KindLabel => Humanise.KindLabel(Item.Kind);

    public string Host
    {
        get
        {
            if (Item.Kind == DownloadKind.Torrent)
                return Item.Source.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ? "Magnet link" : ".torrent file";
            return Uri.TryCreate(Item.Source, UriKind.Absolute, out var uri) ? uri.Host : Item.Source;
        }
    }

    public void Refresh()
    {
        DownloadState state;
        long done;
        long? total;
        double speed;
        string? error;
        lock (Item.Gate)
        {
            state = Item.State;
            done = Item.DoneBytes;
            total = Item.TotalBytes;
            speed = Item.Speed;
            error = Item.Error;
        }

        Name = Item.FileName;
        Glyph = Humanise.Glyph(Item.Category, Item.Kind);
        Tone = Humanise.ToneOf(state);
        StateLabel = Humanise.StateLabel(state);
        IsActive = Item.IsActive || state == DownloadState.Seeding;
        CanPause = Item.IsActive || state is DownloadState.Queued or DownloadState.Seeding;
        CanResume = state is DownloadState.Paused or DownloadState.Failed;
        Indeterminate = (state == DownloadState.Connecting || state == DownloadState.Processing) || (Item.IsActive && total is null or <= 0);
        Progress = state == DownloadState.Completed || state == DownloadState.Seeding ? 100 : (total is > 0 ? Math.Clamp(done * 100.0 / total.Value, 0, 100) : 0);
        SizeChip = total is > 0 ? Sizes.Bytes(total.Value) : "Unknown size";
        When = Humanise.Ago(Item.Finished ?? Item.Added);

        Line = state switch
        {
            DownloadState.Downloading when total is > 0 =>
                $"{Sizes.Bytes(done)} of {Sizes.Bytes(total.Value)} · {Sizes.Rate(speed)}" + (Item.Eta is { } eta ? $" · {Sizes.Eta(eta)} left" : string.Empty),
            DownloadState.Downloading => $"{Sizes.Bytes(done)} · {Sizes.Rate(speed)}",
            DownloadState.Connecting => "Connecting…",
            DownloadState.Processing => "Merging video and audio…",
            DownloadState.Seeding => $"Seeding · ↑ {Sizes.Rate(Item.UploadSpeed)} · ratio {Item.Ratio:0.00}",
            DownloadState.Completed => $"{Sizes.Bytes(total ?? done)} · finished {Humanise.Ago(Item.Finished).ToLowerInvariant()}",
            DownloadState.Failed => error ?? "Failed",
            DownloadState.Paused when total is > 0 => $"Paused at {Sizes.Bytes(done)} of {Sizes.Bytes(total.Value)}",
            DownloadState.Paused => "Paused",
            _ => total is > 0 ? $"Waiting · {Sizes.Bytes(total.Value)}" : "Waiting",
        };

        History.Enqueue(speed);
        while (History.Count > 60) History.Dequeue();
    }
}

/// <summary>A file inside a torrent, for the detail pane.</summary>
public sealed class TorrentFileRow : Observable
{
    private bool _wanted;
    private double _progress;

    public TorrentFileRow(TorrentFileEntry entry, Action<TorrentFileRow, bool> changed)
    {
        Entry = entry;
        _wanted = entry.Wanted;
        _progress = entry.Progress;
        Changed = changed;
    }

    public TorrentFileEntry Entry { get; }
    private Action<TorrentFileRow, bool> Changed { get; }
    public string Name => Path.GetFileName(Entry.Path);
    public string Folder => Path.GetDirectoryName(Entry.Path) ?? string.Empty;
    public string Size => Sizes.Bytes(Entry.Size);

    public bool Wanted
    {
        get => _wanted;
        set
        {
            if (Set(ref _wanted, value)) Changed(this, value);
        }
    }

    public double Progress { get => _progress; set => Set(ref _progress, value); }
}
