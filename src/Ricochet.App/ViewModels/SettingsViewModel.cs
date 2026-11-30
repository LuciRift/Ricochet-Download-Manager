using System.Collections.ObjectModel;
using Ricochet.App.Services;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.App.ViewModels;

/// <summary>The Settings page. Every change is saved as it is made.</summary>
public sealed class SettingsViewModel : Observable
{
    private readonly ShellViewModel _shell;
    private string _ytDlpVersion = "Not installed";
    private string _ffmpegVersion = "Not installed";
    private string _toolStatus = string.Empty;
    private bool _toolsBusy;
    private string _updateStatus = string.Empty;
    private string? _newVersion;

    public SettingsViewModel(ShellViewModel shell)
    {
        _shell = shell;
        UpdateTools = new AsyncCommand(UpdateToolsAsync, () => !_toolsBusy);
        CheckUpdates = new AsyncCommand(CheckUpdatesAsync, () => _shell.Updater.CanUpdate);
        InstallUpdate = new AsyncCommand(InstallUpdateAsync, () => _newVersion is not null);
        OpenRepository = new Command(() => ShellOpen.Link(Updater.Repository));
        OpenLicence = new Command(() => ShellOpen.Link(Updater.Repository + "/blob/main/LICENSE"));
        OpenDataFolder = new Command(() => ShellOpen.File(AppPaths.Ensure(AppPaths.Root)));
        OpenDownloads = new Command(() => ShellOpen.File(AppPaths.Ensure(Settings.DownloadFolder)));
        foreach (var line in Log.Recent()) Diagnostics.Add(line);
        Log.Written += line => _shell.OnUi(() =>
        {
            Diagnostics.Add(line);
            while (Diagnostics.Count > 200) Diagnostics.RemoveAt(0);
        });
        RefreshTools();
    }

    private Settings Settings => _shell.Settings;

    public AsyncCommand UpdateTools { get; }
    public AsyncCommand CheckUpdates { get; }
    public AsyncCommand InstallUpdate { get; }
    public Command OpenRepository { get; }
    public Command OpenLicence { get; }
    public Command OpenDataFolder { get; }
    public Command OpenDownloads { get; }
    public ObservableCollection<string> Diagnostics { get; } = [];

    public string Version => _shell.Updater.CurrentVersion;
    public string DataFolder => AppPaths.Root;

    public string DownloadFolder
    {
        get => Settings.DownloadFolder;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || Settings.DownloadFolder == value) return;
            Settings.DownloadFolder = value;
            Save();
        }
    }

    public bool SortIntoCategories { get => Settings.SortIntoCategories; set => Change(Settings.SortIntoCategories, value, v => Settings.SortIntoCategories = v); }
    public bool CloseToTray { get => Settings.CloseToTray; set => Change(Settings.CloseToTray, value, v => Settings.CloseToTray = v); }
    public bool Notifications { get => Settings.Notifications; set => Change(Settings.Notifications, value, v => Settings.Notifications = v); }
    public bool CheckForUpdates { get => Settings.CheckForUpdates; set => Change(Settings.CheckForUpdates, value, v => Settings.CheckForUpdates = v); }

    public bool WatchClipboard
    {
        get => Settings.WatchClipboard;
        set => Change(Settings.WatchClipboard, value, v => { Settings.WatchClipboard = v; _shell.Clipboard.Enabled = v; });
    }

    public bool StartWithWindows
    {
        get => Settings.StartWithWindows;
        set => Change(Settings.StartWithWindows, value, v => { Settings.StartWithWindows = v; Integration.SetStartWithWindows(v); });
    }

    public bool HandleMagnetLinks
    {
        get => Settings.HandleMagnetLinks;
        set => Change(Settings.HandleMagnetLinks, value, v => { Settings.HandleMagnetLinks = v; Integration.SetMagnetHandler(v); });
    }

    public double ConnectionsPerFile
    {
        get => Settings.ConnectionsPerFile;
        set => Change(Settings.ConnectionsPerFile, (int)Math.Round(value), v => Settings.ConnectionsPerFile = Math.Clamp(v, 1, 32));
    }

    public double Retries
    {
        get => Settings.Retries;
        set => Change(Settings.Retries, (int)Math.Round(value), v => Settings.Retries = Math.Clamp(v, 0, 20));
    }

    public string Proxy { get => Settings.Proxy; set => Change(Settings.Proxy, value?.Trim() ?? string.Empty, v => Settings.Proxy = v); }
    public string UserAgent { get => Settings.UserAgent; set => Change(Settings.UserAgent, string.IsNullOrWhiteSpace(value) ? new Settings().UserAgent : value.Trim(), v => Settings.UserAgent = v); }

    public double TorrentPort
    {
        get => Settings.Torrent.Port;
        set => Change(Settings.Torrent.Port, (int)Math.Round(double.IsNaN(value) ? 0 : value), v => Settings.Torrent.Port = Math.Clamp(v, 0, 65535));
    }

    public double SeedRatio
    {
        get => Settings.Torrent.StopSeedingAtRatio;
        set => Change(Settings.Torrent.StopSeedingAtRatio, Math.Round(double.IsNaN(value) ? 0 : value, 1), v => Settings.Torrent.StopSeedingAtRatio = Math.Clamp(v, 0, 50));
    }

    public bool Dht { get => Settings.Torrent.Dht; set => Change(Settings.Torrent.Dht, value, v => Settings.Torrent.Dht = v); }
    public bool PortForwarding { get => Settings.Torrent.PortForwarding; set => Change(Settings.Torrent.PortForwarding, value, v => Settings.Torrent.PortForwarding = v); }

    public string YtDlpVersion { get => _ytDlpVersion; private set => Set(ref _ytDlpVersion, value); }
    public string FfmpegVersion { get => _ffmpegVersion; private set => Set(ref _ffmpegVersion, value); }
    public string ToolStatus { get => _toolStatus; private set => Set(ref _toolStatus, value); }
    public string ToolButton => _shell.Tools.Ready ? "Update tools" : "Install tools";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }
    public bool HasNewVersion => _newVersion is not null;
    public string UpdateHint => _shell.Updater.CanUpdate
        ? "Updates come from the project's GitHub releases."
        : "This copy is running from a build folder, so it cannot update itself. Installed copies can.";

    private void Change<T>(T current, T value, Action<T> apply, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        apply(value);
        Raise(name);
        Save();
    }

    private void Save() => _shell.SaveSettings();

    public void SetDownloadFolder(string folder)
    {
        DownloadFolder = folder;
        Raise(nameof(DownloadFolder));
    }

    public async void RefreshTools()
    {
        YtDlpVersion = await _shell.Tools.YtDlpVersionAsync() ?? "Not installed";
        FfmpegVersion = await _shell.Tools.FfmpegVersionAsync() ?? "Not installed";
        Raise(nameof(ToolButton));
    }

    private async Task UpdateToolsAsync()
    {
        _toolsBusy = true;
        UpdateTools.Refresh();
        try
        {
            var update = _shell.Tools.Ready;
            var progress = new Progress<(string What, double Fraction)>(p => ToolStatus = $"Fetching {p.What} · {p.Fraction:P0}");
            await _shell.Tools.InstallAsync(update, progress, CancellationToken.None);
            ToolStatus = "Up to date.";
            RefreshTools();
        }
        catch (Exception error)
        {
            ToolStatus = "Failed: " + error.Message;
        }
        finally
        {
            _toolsBusy = false;
            UpdateTools.Refresh();
        }
    }

    public async Task CheckUpdatesAsync()
    {
        UpdateStatus = "Checking…";
        _newVersion = await _shell.Updater.CheckAsync();
        UpdateStatus = _newVersion is null ? $"Ricochet {Version} is the latest." : $"Ricochet {_newVersion} is ready to install.";
        Raise(nameof(HasNewVersion));
        InstallUpdate.Refresh();
    }

    private async Task InstallUpdateAsync()
    {
        UpdateStatus = "Downloading the update…";
        _shell.Manager.Save();
        await _shell.Updater.DownloadAndRestartAsync(p => _shell.OnUi(() => UpdateStatus = $"Downloading the update · {p}%"));
    }
}
