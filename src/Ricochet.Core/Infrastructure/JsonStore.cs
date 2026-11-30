using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ricochet.Core.Infrastructure;

/// <summary>
/// Reads and writes one JSON file, atomically: written beside itself and then
/// swapped in, so a crash mid-write leaves the previous file rather than half
/// of a new one. A file that cannot be read is set aside, not trusted.
/// </summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (!File.Exists(path)) return new T();
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream, Options) ?? new T();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn($"Could not read {Path.GetFileName(path)} ({error.Message}); starting fresh.");
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (IOException) { }
            return new T();
        }
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, value, Options);
        }
        File.Move(temp, path, overwrite: true);
    }
}
