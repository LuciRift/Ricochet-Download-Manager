namespace Ricochet.Core.Model;

public enum AfterQueue { Nothing, Sleep, Shutdown }

public sealed class ScheduleSettings
{
    public bool Enabled { get; set; }
    /// <summary>Days the window is open, Sunday = 0.</summary>
    public List<DayOfWeek> Days { get; set; } = [.. Enum.GetValues<DayOfWeek>()];
    public TimeSpan Start { get; set; } = new(1, 0, 0);
    public TimeSpan Stop { get; set; } = new(7, 0, 0);
    public AfterQueue AfterQueue { get; set; } = AfterQueue.Nothing;
}

public sealed class TorrentSettings
{
    /// <summary>0 picks a port at random on each start.</summary>
    public int Port { get; set; } = 0;
    public double StopSeedingAtRatio { get; set; } = 1.0;
    public bool Dht { get; set; } = true;
    public bool PortForwarding { get; set; } = true;
}

/// <summary>Everything a person can change, stored as preferences.json.</summary>
public sealed class Settings
{
    public string DownloadFolder { get; set; } = DefaultFolder();
    public bool SortIntoCategories { get; set; } = true;
    public int ConnectionsPerFile { get; set; } = 8;
    public int MaxConcurrent { get; set; } = 3;
    public int Retries { get; set; } = 5;
    /// <summary>Kilobytes per second across everything, 0 for no cap.</summary>
    public int GlobalLimitKbps { get; set; }
    public string UserAgent { get; set; } = "Ricochet/1.0 (+https://github.com/LuciRift/Ricochet-Download-Manager)";
    public string Proxy { get; set; } = string.Empty;
    public bool WatchClipboard { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool HandleMagnetLinks { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public ScheduleSettings Schedule { get; set; } = new();
    public TorrentSettings Torrent { get; set; } = new();

    public static string DefaultFolder()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, "Downloads", "Ricochet");
    }
}
