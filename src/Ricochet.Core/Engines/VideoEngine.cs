using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// Video and audio from sites, through yt-dlp, with ffmpeg merging the best
/// video and audio streams into one file.
/// </summary>
public sealed class VideoEngine(ToolManager tools) : IDownloadEngine
{
    public const string MissingTools = "Video downloads need yt-dlp and ffmpeg. Install them from Settings, or when Ricochet offers.";

    /// <summary>Sites sent to yt-dlp rather than fetched as a web page.</summary>
    private static readonly string[] Hosts =
    [
        "youtube.com", "youtu.be", "youtube-nocookie.com", "vimeo.com", "dailymotion.com", "twitch.tv",
        "x.com", "twitter.com", "tiktok.com", "instagram.com", "facebook.com", "fb.watch", "reddit.com",
        "soundcloud.com", "bandcamp.com", "bilibili.com", "nicovideo.jp", "rumble.com", "kick.com",
        "streamable.com", "odysee.com", "peertube.tv", "archive.org", "ted.com", "bsky.app", "mixcloud.com",
    ];

    private static readonly int[] Heights = [2160, 1440, 1080, 720, 480, 360];

    public ToolManager Tools => tools;

    public DownloadKind Kind => DownloadKind.Video;

    public bool CanHandle(Uri uri) =>
        uri.Scheme is "http" or "https" &&
        Hosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation)
    {
        if (!tools.Ready)
            return new ProbeResult { Source = source, Kind = Kind, Error = MissingTools, NeedsTools = true, FileName = "Video" };

        var (code, output, error) = await RunToolAsync(["-J", "--no-playlist", "--no-warnings", "--", source], cancellation).ConfigureAwait(false);
        if (code != 0) return ProbeResult.Fail(source, Kind, LastError(error) ?? "yt-dlp could not read that link.");

        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        var title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
        var formats = new List<(int Height, long Size, bool Video, bool Audio)>();
        if (root.TryGetProperty("formats", out var list))
        {
            foreach (var f in list.EnumerateArray())
            {
                var height = f.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : 0;
                var size = Number(f, "filesize") ?? Number(f, "filesize_approx") ?? 0;
                var video = f.TryGetProperty("vcodec", out var v) && v.GetString() is { } vc && vc != "none";
                var audio = f.TryGetProperty("acodec", out var a) && a.GetString() is { } ac && ac != "none";
                formats.Add((height, size, video, audio));
            }
        }

        var bestAudio = formats.Where(f => f.Audio && !f.Video).Select(f => f.Size).DefaultIfEmpty(0).Max();
        long? SizeFor(int maxHeight)
        {
            var video = formats.Where(f => f.Video && f.Height <= maxHeight).OrderByDescending(f => f.Height).ThenByDescending(f => f.Size).FirstOrDefault();
            var total = video.Size + (video.Audio ? 0 : bestAudio);
            return total > 0 ? total : null;
        }

        var choices = new List<VideoFormat> { new("bv*+ba/b", "Best quality", SizeFor(int.MaxValue)) };
        var available = formats.Where(f => f.Video).Select(f => f.Height).ToHashSet();
        foreach (var height in Heights.Where(h => available.Any(a => a >= h * 0.9 && a <= h)))
            choices.Add(new($"bv*[height<={height}]+ba/b[height<={height}]", $"{height}p", SizeFor(height)));
        choices.Add(new("ba[ext=m4a]/ba/b", "Audio only", bestAudio > 0 ? bestAudio : null));

        return new ProbeResult
        {
            Source = source,
            Kind = Kind,
            FileName = FileNames.Clean(title, "Video") + ".mp4",
            TotalBytes = choices[0].ApproxBytes,
            Resumable = true,
            Formats = choices,
        };
    }

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? (long)value.GetDouble() : null;

    public async Task RunAsync(DownloadJob job, CancellationToken cancellation)
    {
        if (!tools.Ready) throw new DownloadException(MissingTools);
        var item = job.Item;
        job.SetState(DownloadState.Connecting);
        Directory.CreateDirectory(item.Folder);

        var format = item.VideoFormat ?? "bv*+ba/b";
        var audioOnly = format.StartsWith("ba", StringComparison.Ordinal);
        var stem = Path.GetFileNameWithoutExtension(item.FileName);
        var args = new List<string>
        {
            "-f", format, "--no-playlist", "--newline", "--progress", "--no-colors", "--no-mtime", "--continue",
            "--ffmpeg-location", tools.Folder,
            "-o", Path.Combine(item.Folder, stem + ".%(ext)s"),
            "--progress-template", "download:[ricochet] %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s",
            "--print", "after_move:[ricochet-file] %(filepath)s",
        };
        if (!audioOnly) args.AddRange(["--merge-output-format", "mp4"]);
        var limit = new[] { job.Settings.GlobalLimitKbps * 1024L, item.SpeedLimit }.Where(l => l > 0).DefaultIfEmpty(0).Min();
        if (limit > 0) args.AddRange(["-r", limit.ToString(CultureInfo.InvariantCulture)]);
        if (!string.IsNullOrWhiteSpace(job.Settings.Proxy)) args.AddRange(["--proxy", job.Settings.Proxy]);
        args.AddRange(["--", item.Source]);

        var start = new ProcessStartInfo(tools.YtDlp)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) start.ArgumentList.Add(a);

        using var process = Process.Start(start) ?? throw new DownloadException("yt-dlp did not start.");
        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (errors) errors.AppendLine(e.Data); };
        process.BeginErrorReadLine();

        using var kill = cancellation.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });

        long streamBase = 0, lastTotal = 0, lastDone = 0;
        var estimate = item.TotalBytes;
        string? line;
        while ((line = await process.StandardOutput.ReadLineAsync(cancellation).ConfigureAwait(false)) is not null)
        {
            if (line.StartsWith("[ricochet] ", StringComparison.Ordinal))
            {
                var parts = line[11..].Split(' ');
                var done = Parse(parts, 0);
                var total = Parse(parts, 1) ?? Parse(parts, 2) ?? 0;
                var speed = Parse(parts, 3) ?? 0;
                if (done is null) continue;
                // A new stream (the audio after the video) starts from zero.
                if (done < lastDone && lastTotal > 0) streamBase += lastTotal;
                lastDone = done.Value;
                lastTotal = total;
                lock (item.Gate)
                {
                    item.State = DownloadState.Downloading;
                    item.DoneBytes = streamBase + done.Value;
                    item.TotalBytes = Math.Max(estimate ?? 0, streamBase + total);
                    item.Speed = speed;
                    item.Connections = 1;
                }
            }
            else if (line.StartsWith("[ricochet-file] ", StringComparison.Ordinal))
            {
                var path = line[16..].Trim();
                lock (item.Gate) item.FileName = Path.GetFileName(path);
            }
            else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.StartsWith("[ExtractAudio]", StringComparison.Ordinal) || line.StartsWith("[Fixup", StringComparison.Ordinal))
            {
                job.SetState(DownloadState.Processing);
                lock (item.Gate) item.Speed = 0;
            }
        }

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        lock (item.Gate)
        {
            item.Connections = 0;
            item.Speed = 0;
        }
        if (process.ExitCode != 0)
        {
            string text;
            lock (errors) text = errors.ToString();
            throw new DownloadException(LastError(text) ?? $"yt-dlp stopped with code {process.ExitCode}.");
        }
        lock (item.Gate)
        {
            if (File.Exists(item.FullPath)) item.TotalBytes = item.DoneBytes = new FileInfo(item.FullPath).Length;
        }
    }

    private static long? Parse(string[] parts, int index) =>
        index < parts.Length && double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? (long)value : null;

    private static string? LastError(string text) =>
        text.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal))?[6..].Trim();

    private async Task<(int Code, string Output, string Error)> RunToolAsync(IEnumerable<string> args, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(tools.YtDlp)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new DownloadException("yt-dlp did not start.");
        using var kill = cancellation.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var error = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
        return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }
}
