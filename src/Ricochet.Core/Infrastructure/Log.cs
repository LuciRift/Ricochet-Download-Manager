namespace Ricochet.Core.Infrastructure;

/// <summary>
/// A small log: the last few hundred lines in memory for the diagnostics
/// panel, and the same lines appended to a daily file under logs\.
/// </summary>
public static class Log
{
    private const int Keep = 300;
    private static readonly LinkedList<string> Lines = new();
    private static readonly object Gate = new();

    public static event Action<string>? Written;

    public static bool WriteToDisk { get; set; } = true;

    public static void Info(string message) => Write("info", message);
    public static void Warn(string message) => Write("warn", message);
    public static void Error(string message) => Write("fail", message);

    public static IReadOnlyList<string> Recent()
    {
        lock (Gate) return [.. Lines];
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {level} {message}";
        lock (Gate)
        {
            Lines.AddLast(line);
            while (Lines.Count > Keep) Lines.RemoveFirst();
            if (WriteToDisk)
            {
                try
                {
                    var folder = AppPaths.Ensure(AppPaths.Logs);
                    File.AppendAllText(Path.Combine(folder, $"ricochet-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        System.Diagnostics.Debug.WriteLine("[ricochet] " + line);
        Written?.Invoke(line);
    }

    /// <summary>Keeps a week of daily files.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(AppPaths.Logs)) return;
            foreach (var file in Directory.GetFiles(AppPaths.Logs, "ricochet-*.log"))
            {
                if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-7)) File.Delete(file);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
