using System.Diagnostics;
using Ricochet.Core.Infrastructure;

namespace Ricochet.App.Services;

/// <summary>Opening files, folders and links in what Windows uses for them.</summary>
public static class ShellOpen
{
    public static void File(string path)
    {
        try
        {
            if (System.IO.File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            Log.Warn("Could not open " + path + ": " + error.Message);
        }
    }

    public static void Reveal(string path)
    {
        try
        {
            if (System.IO.File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
            else if (Directory.Exists(Path.GetDirectoryName(path)))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(path)}\"") { UseShellExecute = false });
        }
        catch (Exception error)
        {
            Log.Warn("Could not show " + path + ": " + error.Message);
        }
    }

    public static void Link(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            Log.Warn("Could not open " + url + ": " + error.Message);
        }
    }
}
