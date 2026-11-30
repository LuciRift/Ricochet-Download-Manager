namespace Ricochet.Core.Infrastructure;

/// <summary>Where Ricochet keeps its own files: %LOCALAPPDATA%\Ricochet.</summary>
public static class AppPaths
{
    private static string? _root;

    /// <summary>Overridable so tests never touch the real profile.</summary>
    public static string Root
    {
        get => _root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ricochet");
        set => _root = value;
    }

    public static string Downloads => Path.Combine(Root, "downloads.json");
    public static string Preferences => Path.Combine(Root, "preferences.json");
    public static string Tools => Path.Combine(Root, "tools");
    public static string Logs => Path.Combine(Root, "logs");
    public static string TorrentCache => Path.Combine(Root, "torrents");

    public static string Ensure(string directory)
    {
        Directory.CreateDirectory(directory);
        return directory;
    }
}
