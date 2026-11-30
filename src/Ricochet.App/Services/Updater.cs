using Ricochet.Core.Infrastructure;
using Velopack;
using Velopack.Sources;

namespace Ricochet.App.Services;

/// <summary>Updates from the GitHub releases of the open-source repository.</summary>
public sealed class Updater
{
    public const string Repository = "https://github.com/LuciRift/Ricochet-Download-Manager";

    private readonly UpdateManager _manager = new(new GithubSource(Repository, null, false));
    private UpdateInfo? _pending;

    /// <summary>False when running from a build folder rather than an install.</summary>
    public bool CanUpdate => _manager.IsInstalled;

    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString()
        ?? typeof(Updater).Assembly.GetName().Version?.ToString(3)
        ?? "1.0.0";

    /// <summary>The newer version's number, or null when up to date.</summary>
    public async Task<string?> CheckAsync()
    {
        if (!CanUpdate) return null;
        try
        {
            _pending = await _manager.CheckForUpdatesAsync();
            return _pending?.TargetFullRelease.Version.ToString();
        }
        catch (Exception error)
        {
            Log.Warn("Update check failed: " + error.Message);
            return null;
        }
    }

    public async Task DownloadAndRestartAsync(Action<int>? progress = null)
    {
        if (_pending is null) return;
        await _manager.DownloadUpdatesAsync(_pending, progress);
        _manager.ApplyUpdatesAndRestart(_pending);
    }
}
