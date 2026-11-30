using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ricochet.Core.Infrastructure;

namespace Ricochet.Core.Engines;

/// <summary>
/// yt-dlp and ffmpeg, fetched from their official GitHub releases into
/// %LOCALAPPDATA%\Ricochet\tools on first use and checked against the
/// SHA-256 sums those releases publish.
/// </summary>
/// <remarks>
/// Not bundled: it keeps the installer small, keeps their licences theirs,
/// and lets yt-dlp be updated as often as video sites change.
/// </remarks>
public sealed class ToolManager
{
    private const string YtDlpRelease = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    private const string FfmpegRelease = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/";
    private static readonly HttpClient Web = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.TryParseAdd("Ricochet-Download-Manager");
        return client;
    }

    public string Folder => AppPaths.Tools;
    public string YtDlp => Path.Combine(Folder, "yt-dlp.exe");
    public string Ffmpeg => Path.Combine(Folder, "ffmpeg.exe");
    public bool HasYtDlp => File.Exists(YtDlp);
    public bool HasFfmpeg => File.Exists(Ffmpeg);
    public bool Ready => HasYtDlp && HasFfmpeg;

    private static string FfmpegArchive => RuntimeInformation.OSArchitecture == Architecture.Arm64
        ? "ffmpeg-master-latest-winarm64-gpl.zip"
        : "ffmpeg-master-latest-win64-gpl.zip";

    /// <summary>Downloads whichever tools are missing (or all of them, to
    /// update). Progress is (what, 0..1).</summary>
    public async Task InstallAsync(bool update, IProgress<(string What, double Fraction)>? progress, CancellationToken cancellation)
    {
        Directory.CreateDirectory(Folder);
        if (update || !HasYtDlp)
        {
            var sums = await Web.GetStringAsync(YtDlpRelease + "SHA2-256SUMS", cancellation).ConfigureAwait(false);
            var temp = YtDlp + ".download";
            await FetchAsync(YtDlpRelease + "yt-dlp.exe", temp, "yt-dlp", progress, cancellation).ConfigureAwait(false);
            Verify(temp, sums, "yt-dlp.exe");
            File.Move(temp, YtDlp, overwrite: true);
            Log.Info("Installed yt-dlp.");
        }

        if (update || !HasFfmpeg)
        {
            var sums = await Web.GetStringAsync(FfmpegRelease + "checksums.sha256", cancellation).ConfigureAwait(false);
            var archive = Path.Combine(Folder, FfmpegArchive);
            await FetchAsync(FfmpegRelease + FfmpegArchive, archive, "ffmpeg", progress, cancellation).ConfigureAwait(false);
            Verify(archive, sums, FfmpegArchive);
            progress?.Report(("ffmpeg", 1));
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe" })
                {
                    var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/" + name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new DownloadException($"The ffmpeg download did not contain {name}.");
                    entry.ExtractToFile(Path.Combine(Folder, name), overwrite: true);
                }
            }
            File.Delete(archive);
            Log.Info("Installed ffmpeg.");
        }
    }

    private static async Task FetchAsync(string url, string path, string what, IProgress<(string, double)>? progress, CancellationToken cancellation)
    {
        using var response = await Web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        await using var target = File.Create(path);
        var buffer = new byte[1 << 17];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
            done += read;
            if (total > 0) progress?.Report((what, done / (double)total));
        }
    }

    private static void Verify(string path, string sums, string name)
    {
        var expected = sums.Split('\n')
            .Select(line => line.Trim().Split((char[])[' ', '\t', '*'], StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(parts => parts.Length >= 2 && string.Equals(parts[^1], name, StringComparison.OrdinalIgnoreCase))?[0];
        if (expected is null) throw new DownloadException($"No published checksum for {name}; not installing it.");
        using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            stream.Dispose();
            File.Delete(path);
            throw new DownloadException($"{name} did not match its published checksum, so it was thrown away.");
        }
    }

    /// <summary>The first line of a tool's version output, or null.</summary>
    public async Task<string?> VersionAsync(string exe, string argument)
    {
        if (!File.Exists(exe)) return null;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, argument)
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;
            var line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            return line?.Trim();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    public Task<string?> YtDlpVersionAsync() => VersionAsync(YtDlp, "--version");

    public async Task<string?> FfmpegVersionAsync()
    {
        var line = await VersionAsync(Ffmpeg, "-version").ConfigureAwait(false);
        // "ffmpeg version N-118xxx-g... Copyright ..." -> "N-118xxx-g..."
        var parts = line?.Split(' ');
        return parts is { Length: > 2 } ? parts[2] : line;
    }
}
