using Microsoft.Win32;
using Ricochet.Core.Infrastructure;

namespace Ricochet.App.Services;

/// <summary>
/// The per-user registry entries Ricochet owns: the ricochet:// link
/// handler, optionally magnet: links, and starting with Windows. All under
/// HKCU, so nothing needs administrator rights.
/// </summary>
public static class Integration
{
    private const string Classes = @"Software\Classes\";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Ricochet";

    private static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Ricochet.exe");
    private static string Command => $"\"{Exe}\" \"%1\"";

    public static void RegisterProtocol() => Register("ricochet", "URL:Ricochet link");

    public static void SetMagnetHandler(bool enabled)
    {
        if (enabled) Register("magnet", "URL:Magnet link");
        else UnregisterIfOurs("magnet");
    }

    public static bool IsMagnetHandler()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Classes + @"magnet\shell\open\command");
        return key?.GetValue(null) is string value && value.Contains(Exe, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(RunName, $"\"{Exe}\" --tray");
            else key.DeleteValue(RunName, throwOnMissingValue: false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            Log.Warn("Could not change start with Windows: " + error.Message);
        }
    }

    public static void RemoveAll()
    {
        UnregisterIfOurs("ricochet");
        UnregisterIfOurs("magnet");
        SetStartWithWindows(false);
    }

    private static void Register(string scheme, string description)
    {
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(Classes + scheme);
            root.SetValue(null, description);
            root.SetValue("URL Protocol", string.Empty);
            using (var icon = root.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{Exe}\",0");
            using var command = root.CreateSubKey(@"shell\open\command");
            command.SetValue(null, Command);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            Log.Warn($"Could not register {scheme}: links: " + error.Message);
        }
    }

    /// <summary>Only removes a handler that still points at Ricochet, so
    /// another app that took magnet: links over is left alone.</summary>
    private static void UnregisterIfOurs(string scheme)
    {
        try
        {
            string? current;
            using (var command = Registry.CurrentUser.OpenSubKey(Classes + scheme + @"\shell\open\command"))
                current = command?.GetValue(null) as string;
            if (current is not null && current.Contains("Ricochet", StringComparison.OrdinalIgnoreCase))
                Registry.CurrentUser.DeleteSubKeyTree(Classes + scheme, throwOnMissingSubKey: false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            Log.Warn($"Could not remove {scheme}: links: " + error.Message);
        }
    }
}
