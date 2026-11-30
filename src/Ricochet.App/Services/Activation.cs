using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Ricochet.App.Services;

/// <summary>
/// Turns how Ricochet was started into a list of arguments, and arguments
/// into things to download.
/// </summary>
public static partial class Activation
{
    public static string[] ArgumentsOf(AppActivationArguments activation)
    {
        try
        {
            return activation.Kind switch
            {
                ExtendedActivationKind.Launch when activation.Data is ILaunchActivatedEventArgs launch => Split(launch.Arguments),
                ExtendedActivationKind.Protocol when activation.Data is IProtocolActivatedEventArgs protocol => [protocol.Uri.OriginalString],
                ExtendedActivationKind.File when activation.Data is IFileActivatedEventArgs file =>
                    [.. file.Files.Select(f => f.Path)],
                _ => [],
            };
        }
        catch (COMException)
        {
            return [];
        }
    }

    /// <summary>Whatever in the arguments can be downloaded: links, magnets,
    /// ricochet:// links and .torrent files.</summary>
    public static IReadOnlyList<string> Sources(IEnumerable<string> arguments)
    {
        var found = new List<string>();
        foreach (var raw in arguments)
        {
            var arg = raw.Trim().Trim('"');
            if (arg.Length == 0 || arg.StartsWith("--", StringComparison.Ordinal) || arg.StartsWith("-ServerName", StringComparison.OrdinalIgnoreCase)) continue;
            if (arg.StartsWith("ricochet:", StringComparison.OrdinalIgnoreCase))
            {
                var inner = FromRicochetLink(arg);
                if (inner is not null) found.Add(inner);
                continue;
            }
            if (arg.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) found.Add(arg);
            else if (Uri.TryCreate(arg, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "ftp" or "ftps" or "sftp") found.Add(arg);
            else if (arg.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(arg)) found.Add(Path.GetFullPath(arg));
        }
        return found;
    }

    /// <summary>ricochet://add?url=ENCODED, or ricochet:URL.</summary>
    public static string? FromRicochetLink(string link)
    {
        var rest = link["ricochet:".Length..].TrimStart('/');
        if (rest.StartsWith("add?", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("add/?", StringComparison.OrdinalIgnoreCase))
        {
            var query = rest[(rest.IndexOf('?') + 1)..];
            foreach (var pair in query.Split('&'))
            {
                var parts = pair.Split('=', 2);
                if (parts.Length == 2 && parts[0].Equals("url", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(parts[1].Replace('+', ' '));
            }
            return null;
        }
        var decoded = Uri.UnescapeDataString(rest);
        return decoded.Contains("://") || decoded.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ? decoded : null;
    }

    /// <summary>Splits a command line the way Windows does.</summary>
    public static string[] Split(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return [];
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero) return [commandLine];
        try
        {
            var result = new string[count];
            for (var i = 0; i < count; i++) result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? string.Empty;
            return result;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [LibraryImport("shell32.dll", EntryPoint = "CommandLineToArgvW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CommandLineToArgvW(string commandLine, out int count);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);
}
