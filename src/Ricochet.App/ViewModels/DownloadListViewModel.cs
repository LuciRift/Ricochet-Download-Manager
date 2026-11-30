using System.Collections.ObjectModel;
using Ricochet.App.Design;
using Ricochet.App.Services;
using Ricochet.Core.Engines;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;
using Windows.ApplicationModel.DataTransfer;

namespace Ricochet.App.ViewModels;

/// <summary>
/// A list of downloads beside the one being looked at: the console's queue
/// and conversation, for files. Used three times, for everything, torrents
/// and video.
/// </summary>
public sealed class DownloadListViewModel : Observable
{
    private readonly ShellViewModel _shell;
    private readonly Func<DownloadItem, bool> _belongs;
    private string _tab = "all";
    private string _filter = string.Empty;
    private DownloadRow? _selected;
    private string _limitText = string.Empty;

    public DownloadListViewModel(ShellViewModel shell, string title, string eyebrow, string emptyTitle, string emptyMessage, string emptyGlyph, Func<DownloadItem, bool> belongs)
    {
        _shell = shell;
        _belongs = belongs;
        Title = title;
        Eyebrow = eyebrow;
        EmptyTitle = emptyTitle;
        EmptyMessage = emptyMessage;
        EmptyGlyph = emptyGlyph;

        TogglePause = new Command(DoTogglePause, () => Selected is { } r && (r.CanPause || r.CanResume));
        Open = new Command(() => { if (Selected is { } r) ShellOpen.File(r.Item.FullPath); }, () => Selected?.Item.State is DownloadState.Completed or DownloadState.Seeding);
        Reveal = new Command(() => { if (Selected is { } r) ShellOpen.Reveal(File.Exists(r.Item.FullPath) || Directory.Exists(r.Item.FullPath) ? r.Item.FullPath : r.Item.PartPath); }, () => Selected is not null);
        CopyLink = new Command(DoCopyLink, () => Selected is not null);
        Remove = new AsyncCommand(() => RemoveAsync(false), () => Selected is not null);
        RemoveWithFiles = new AsyncCommand(() => RemoveAsync(true), () => Selected is not null);
        MoveUp = new Command(() => Move(-1), () => Selected?.Item.State is DownloadState.Queued or DownloadState.Paused);
        MoveDown = new Command(() => Move(1), () => Selected?.Item.State is DownloadState.Queued or DownloadState.Paused);
        StartNow = new Command(() => { if (Selected is { } r) _shell.Manager.StartNow(r.Id); }, () => Selected?.Item.State is DownloadState.Queued or DownloadState.Paused or DownloadState.Failed);
        ApplyLimit = new Command(DoApplyLimit, () => Selected is not null);
        ClearFinished = new Command(() => _shell.Manager.ClearCompleted());
        AddNew = new Command(() => _shell.OpenAdd(null));
    }

    public string Title { get; }
    public string Eyebrow { get; }
    public string EmptyTitle { get; }
    public string EmptyMessage { get; }
    public string EmptyGlyph { get; }

    public ObservableCollection<DownloadRow> Visible { get; } = [];
    public ObservableCollection<TorrentFileRow> Files { get; } = [];

    public Command TogglePause { get; }
    public Command Open { get; }
    public Command Reveal { get; }
    public Command CopyLink { get; }
    public AsyncCommand Remove { get; }
    public AsyncCommand RemoveWithFiles { get; }
    public Command MoveUp { get; }
    public Command MoveDown { get; }
    public Command StartNow { get; }
    public Command ApplyLimit { get; }
    public Command ClearFinished { get; }
    public Command AddNew { get; }

    /// <summary>Raised twice a second for the selected download, so the page
    /// can redraw the segment map and the speed graph.</summary>
    public event Action? DetailTicked;

    public string Tab
    {
        get => _tab;
        set
        {
            if (Set(ref _tab, value)) Rebuild();
        }
    }

    public string Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value)) Rebuild();
        }
    }

    public DownloadRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Raise(nameof(HasSelection));
            _limitText = value?.Item.SpeedLimit > 0 ? (value.Item.SpeedLimit / 1024).ToString() : string.Empty;
            Raise(nameof(LimitText));
            RebuildFiles();
            RefreshDetail();
        }
    }

    public bool HasSelection => Selected is not null;
    public bool ShowEmpty => Visible.Count == 0;

    public string LimitText
    {
        get => _limitText;
        set => Set(ref _limitText, value);
    }

    // The detail pane, re-read on every tick.
    public string DetailSource => Selected?.Item.Source ?? string.Empty;
    public string DetailPath => Selected is { } r ? r.Item.FullPath : string.Empty;
    public string DetailSize => Selected?.Item.TotalBytes is long t ? $"{Sizes.Bytes(t)} ({t:N0} bytes)" : "Not known yet";
    public string DetailDone => Selected is { } r ? $"{Sizes.Bytes(r.Item.DoneBytes)} · {r.Progress:0.0}%" : string.Empty;
    public string DetailSpeed => Selected is { } r ? (r.Item.Kind == DownloadKind.Torrent ? $"↓ {Sizes.Rate(r.Item.Speed)}  ↑ {Sizes.Rate(r.Item.UploadSpeed)}" : Sizes.Rate(r.Item.Speed)) : string.Empty;
    public string DetailEta => Selected?.Item.Eta is { } eta ? Sizes.Eta(eta) : "-";
    public string DetailResumable => Selected is { } r ? (r.Item.Kind is DownloadKind.Http && !r.Item.Resumable ? "No, the server sends it in one piece" : "Yes") : string.Empty;
    public string DetailConnections => Selected is { } r ? (r.Item.Kind == DownloadKind.Torrent ? $"{r.Item.Connections} peers connected · {r.Item.Seeds} seeds of {r.Item.Peers}" : $"{r.Item.Connections} open") : string.Empty;
    public string DetailAdded => Humanise.FullStamp(Selected?.Item.Added);
    public string DetailFinished => Humanise.FullStamp(Selected?.Item.Finished);
    public string DetailKind => Selected is { } r ? r.KindLabel + (r.Item.VideoFormatLabel is { } f ? " · " + f : string.Empty) : string.Empty;
    public string DetailRatio => Selected is { } r ? $"{r.Item.Ratio:0.00}" : string.Empty;
    public string? DetailError => Selected?.Item.State == DownloadState.Failed ? Selected.Item.Error : null;
    public bool HasError => DetailError is not null;
    public bool IsTorrent => Selected?.Item.Kind == DownloadKind.Torrent;
    public bool IsSegmented => Selected?.Item.Kind is DownloadKind.Http or DownloadKind.Ftp or DownloadKind.Sftp;
    public string PauseLabel => Selected is { CanResume: true } ? "Resume" : "Pause";
    public string PauseGlyph => Selected is { CanResume: true } ? "" : "";

    public void Rebuild()
    {
        var query = _filter.Trim();
        var wanted = _shell.Rows
            .Where(r => _belongs(r.Item))
            .Where(r => _tab switch
            {
                "active" => r.Item.IsActive || r.Item.State == DownloadState.Seeding,
                "queued" => r.Item.State is DownloadState.Queued or DownloadState.Paused or DownloadState.Failed,
                "done" => r.Item.State == DownloadState.Completed,
                _ => true,
            })
            .Where(r => query.Length == 0
                || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Item.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Item.State is DownloadState.Completed ? 1 : 0)
            .ThenBy(r => r.Item.State is DownloadState.Completed ? -(r.Item.Finished ?? r.Item.Added).Ticks : r.Item.Order)
            .ToList();

        if (!wanted.SequenceEqual(Visible))
        {
            var keep = Selected;
            // Move in place where possible, so the selection and scroll survive.
            for (var i = Visible.Count - 1; i >= 0; i--)
                if (!wanted.Contains(Visible[i])) Visible.RemoveAt(i);
            for (var i = 0; i < wanted.Count; i++)
            {
                var at = Visible.IndexOf(wanted[i]);
                if (at == i) continue;
                if (at >= 0) Visible.Move(at, i);
                else Visible.Insert(i, wanted[i]);
            }
            if (keep is not null && !Visible.Contains(keep)) Selected = null;
            Raise(nameof(ShowEmpty));
        }
    }

    public void Tick()
    {
        RefreshDetail();
        if (IsTorrent && Selected is { } row)
        {
            if (Files.Count != row.Item.TorrentFiles.Count) RebuildFiles();
            else for (var i = 0; i < Files.Count; i++) Files[i].Progress = row.Item.TorrentFiles[i].Progress;
        }
        DetailTicked?.Invoke();
    }

    private void RefreshDetail()
    {
        foreach (var name in new[]
        {
            nameof(DetailSource), nameof(DetailPath), nameof(DetailSize), nameof(DetailDone), nameof(DetailSpeed), nameof(DetailEta),
            nameof(DetailResumable), nameof(DetailConnections), nameof(DetailAdded), nameof(DetailFinished), nameof(DetailKind),
            nameof(DetailRatio), nameof(DetailError), nameof(HasError), nameof(IsTorrent), nameof(IsSegmented), nameof(PauseLabel), nameof(PauseGlyph),
        }) Raise(name);
        TogglePause.Refresh();
        Open.Refresh();
        Reveal.Refresh();
        CopyLink.Refresh();
        Remove.Refresh();
        RemoveWithFiles.Refresh();
        MoveUp.Refresh();
        MoveDown.Refresh();
        StartNow.Refresh();
        ApplyLimit.Refresh();
    }

    private void RebuildFiles()
    {
        Files.Clear();
        if (Selected is not { } row || row.Item.Kind != DownloadKind.Torrent) return;
        List<TorrentFileEntry> entries;
        lock (row.Item.Gate) entries = [.. row.Item.TorrentFiles];
        foreach (var entry in entries)
        {
            Files.Add(new TorrentFileRow(entry, async (file, wanted) =>
            {
                var engine = _shell.Manager.Engines.OfType<TorrentEngine>().FirstOrDefault();
                if (engine is not null) await engine.SetFileWantedAsync(row.Item, file.Entry.Index, wanted);
                _shell.Manager.MarkDirty();
            }));
        }
    }

    private void DoTogglePause()
    {
        if (Selected is not { } row) return;
        if (row.CanResume) _shell.Manager.Start(row.Id);
        else _shell.Manager.Pause(row.Id);
        row.Refresh();
        RefreshDetail();
    }

    private void DoCopyLink()
    {
        if (Selected is not { } row) return;
        var package = new DataPackage();
        package.SetText(row.Item.Source);
        _shell.IgnoreNextClipboard(row.Item.Source);
        Clipboard.SetContent(package);
    }

    private async Task RemoveAsync(bool deleteFiles)
    {
        if (Selected is not { } row) return;
        Selected = null;
        await _shell.Manager.RemoveAsync(row.Id, deleteFiles);
    }

    private void Move(int direction)
    {
        if (Selected is not { } row) return;
        _shell.Manager.Move(row.Id, direction);
        Rebuild();
    }

    private void DoApplyLimit()
    {
        if (Selected is not { } row) return;
        var kb = int.TryParse(_limitText.Trim(), out var value) ? Math.Max(0, value) : 0;
        _shell.Manager.SetSpeedLimit(row.Id, kb * 1024L);
        LimitText = kb > 0 ? kb.ToString() : string.Empty;
    }
}
