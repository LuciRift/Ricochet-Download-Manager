using System.Collections.ObjectModel;
using Ricochet.App.Design;
using Ricochet.Core;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.ViewModels;

/// <summary>One link in the Add sheet, once Ricochet has looked at it.</summary>
public sealed class ProbeRow : Observable
{
    private VideoFormat? _format;

    public ProbeRow(ProbeResult result)
    {
        Result = result;
        Formats = [.. result.Formats];
        _format = Formats.FirstOrDefault();
        Files = [.. result.Files.Select(f => new FileChoice(f))];
    }

    public ProbeResult Result { get; }
    public bool Ok => Result.Ok;
    public string Name => Result.Ok ? Result.FileName : Result.Source;
    public string Glyph => Humanise.Glyph(Categories.For(Result.FileName, Result.Kind), Result.Kind);
    public string Kind => Humanise.KindLabel(Result.Kind);
    public string Size => SelectedFormat?.ApproxBytes is long approx ? "about " + Sizes.Bytes(approx)
        : Result.TotalBytes is long total ? Sizes.Bytes(total) : "Size unknown";
    public string Note => !Result.Ok ? Result.Error! : Result.Kind switch
    {
        DownloadKind.Http => Result.Resumable ? "Resumable · split across connections" : "Not resumable · one connection",
        DownloadKind.Torrent => Files.Count > 0 ? $"{Files.Count} files" : "Details arrive once peers are found",
        DownloadKind.Video => "Pick a quality",
        _ => "Resumable",
    };
    public bool HasFormats => Formats.Count > 0;
    public bool HasFiles => Files.Count > 1;
    public List<VideoFormat> Formats { get; }
    public ObservableCollection<FileChoice> Files { get; }

    public VideoFormat? SelectedFormat
    {
        get => _format;
        set
        {
            if (Set(ref _format, value)) Raise(nameof(Size));
        }
    }
}

public sealed class FileChoice(TorrentFileEntry entry) : Observable
{
    private bool _wanted = true;
    public TorrentFileEntry Entry { get; } = entry;
    public string Label => $"{Entry.Path}  ·  {Sizes.Bytes(Entry.Size)}";
    public bool Wanted { get => _wanted; set => Set(ref _wanted, value); }
}

/// <summary>
/// The Add download sheet: paste links, see what they are, choose where they
/// go and start them.
/// </summary>
public sealed class AddDownloadViewModel : Observable
{
    private readonly ShellViewModel _shell;
    private string _text = string.Empty;
    private bool _probing;
    private string _folder = string.Empty;
    private int _categoryIndex;
    private string? _problem;
    private bool _installing;
    private string _toolProgress = string.Empty;
    private CancellationTokenSource? _probe;

    public AddDownloadViewModel(ShellViewModel shell)
    {
        _shell = shell;
        StartNow = new AsyncCommand(() => AddAsync(true), CanAdd);
        AddToQueue = new AsyncCommand(() => AddAsync(false), CanAdd);
        Check = new AsyncCommand(ProbeAsync, () => !string.IsNullOrWhiteSpace(_text));
        InstallTools = new AsyncCommand(InstallToolsAsync, () => !_installing);
        Close = new Command(() => _shell.AddOpen = false);
    }

    public ObservableCollection<ProbeRow> Probes { get; } = [];
    public AsyncCommand StartNow { get; }
    public AsyncCommand AddToQueue { get; }
    public AsyncCommand Check { get; }
    public AsyncCommand InstallTools { get; }
    public Command Close { get; }

    public List<string> CategoryChoices { get; } = ["Sort automatically", .. Categories.All];

    public string Text
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value)) return;
            Check.Refresh();
            _ = DebouncedProbeAsync();
        }
    }

    public bool Probing { get => _probing; private set => Set(ref _probing, value); }

    /// <summary>Empty means the download folder from settings.</summary>
    public string Folder
    {
        get => _folder;
        set
        {
            if (Set(ref _folder, value)) Raise(nameof(FolderLabel));
        }
    }

    public string FolderLabel => string.IsNullOrWhiteSpace(_folder)
        ? _shell.Settings.DownloadFolder + (_shell.Settings.SortIntoCategories ? "\\<category>" : string.Empty)
        : _folder;

    public int CategoryIndex { get => _categoryIndex; set => Set(ref _categoryIndex, value); }

    public string? Problem
    {
        get => _problem;
        private set
        {
            if (Set(ref _problem, value)) Raise(nameof(HasProblem));
        }
    }

    public bool HasProblem => !string.IsNullOrEmpty(_problem);
    public bool NeedsTools => Probes.Any(p => p.Result.NeedsTools);
    public bool Installing { get => _installing; private set => Set(ref _installing, value); }
    public string ToolProgress { get => _toolProgress; private set => Set(ref _toolProgress, value); }
    public bool ShowProbes => Probes.Count > 0;
    public string Summary => Probes.Count == 0 ? string.Empty
        : $"{Probes.Count(p => p.Ok)} ready" + (Probes.Any(p => !p.Ok) ? $" · {Probes.Count(p => !p.Ok)} with a problem" : string.Empty);

    public void Reset(string? prefill)
    {
        _probe?.Cancel();
        Probes.Clear();
        Problem = null;
        Folder = string.Empty;
        CategoryIndex = 0;
        _text = prefill ?? string.Empty;
        Raise(nameof(Text));
        RaiseProbeState();
        if (!string.IsNullOrWhiteSpace(prefill)) _ = ProbeAsync();
    }

    private bool CanAdd() => !Probing && Probes.Any(p => p.Ok);

    private static IEnumerable<string> Links(string text) =>
        text.Split(['\n', '\r', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim().Trim('"', '\''))
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.Ordinal);

    private async Task DebouncedProbeAsync()
    {
        var mine = _text;
        await Task.Delay(650);
        if (mine == _text && !string.IsNullOrWhiteSpace(mine)) await ProbeAsync();
    }

    private async Task ProbeAsync()
    {
        _probe?.Cancel();
        var cts = _probe = new CancellationTokenSource();
        var links = Links(_text).Take(50).ToList();
        Problem = null;
        if (links.Count == 0)
        {
            Probes.Clear();
            RaiseProbeState();
            return;
        }

        Probing = true;
        RaiseProbeState();
        try
        {
            using var gate = new SemaphoreSlim(4);
            var tasks = links.Select(async link =>
            {
                await gate.WaitAsync(cts.Token);
                try { return await _shell.Manager.ProbeAsync(link, cts.Token); }
                finally { gate.Release(); }
            }).ToList();
            var results = await Task.WhenAll(tasks);
            if (cts.IsCancellationRequested) return;
            Probes.Clear();
            foreach (var r in results) Probes.Add(new ProbeRow(r));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (_probe == cts)
            {
                Probing = false;
                RaiseProbeState();
            }
        }
    }

    private void RaiseProbeState()
    {
        Raise(nameof(ShowProbes));
        Raise(nameof(Summary));
        Raise(nameof(NeedsTools));
        StartNow.Refresh();
        AddToQueue.Refresh();
    }

    private async Task AddAsync(bool start)
    {
        var added = 0;
        string? category = _categoryIndex > 0 ? CategoryChoices[_categoryIndex] : null;
        foreach (var row in Probes.Where(p => p.Ok).ToList())
        {
            try
            {
                _shell.Manager.Add(new AddRequest
                {
                    Source = row.Result.Source,
                    Probe = row.Result,
                    Folder = string.IsNullOrWhiteSpace(_folder) ? null : _folder,
                    Category = category,
                    VideoFormat = row.SelectedFormat?.Expression,
                    VideoFormatLabel = row.SelectedFormat?.Label,
                    SkippedFiles = row.Files.Where(f => !f.Wanted).Select(f => f.Entry.Index).ToList(),
                    StartNow = start,
                });
                added++;
            }
            catch (Exception error)
            {
                Problem = error.Message;
            }
        }
        await Task.CompletedTask;
        if (added > 0 && !HasProblem)
        {
            _shell.AddOpen = false;
            _shell.ShowDownloads();
        }
    }

    private async Task InstallToolsAsync()
    {
        Installing = true;
        InstallTools.Refresh();
        try
        {
            var progress = new Progress<(string What, double Fraction)>(p => ToolProgress = $"Fetching {p.What} · {p.Fraction:P0}");
            await _shell.Tools.InstallAsync(update: false, progress, CancellationToken.None);
            ToolProgress = "Installed.";
            await ProbeAsync();
            _shell.SettingsPage.RefreshTools();
        }
        catch (Exception error)
        {
            Problem = "Could not install the video tools: " + error.Message;
        }
        finally
        {
            Installing = false;
            InstallTools.Refresh();
        }
    }
}
