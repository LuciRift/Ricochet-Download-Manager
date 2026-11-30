using FluentFTP;
using FluentFTP.Exceptions;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// FTP and FTPS. One connection per file, resumed with REST from the length
/// of the part file. Anonymous unless the link carries a user.
/// </summary>
public sealed class FtpEngine : IDownloadEngine
{
    public DownloadKind Kind => DownloadKind.Ftp;

    public bool CanHandle(Uri uri) => uri.Scheme is "ftp" or "ftps";

    private static AsyncFtpClient Client(Uri uri, string? sealedSecret)
    {
        var (user, password) = EngineHelpers.Credentials(uri, sealedSecret);
        var client = new AsyncFtpClient(uri.Host, user ?? "anonymous", password ?? "anonymous@", uri.IsDefaultPort ? 0 : uri.Port);
        client.Config.EncryptionMode = uri.Scheme == "ftps" ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None;
        client.Config.ConnectTimeout = 20_000;
        client.Config.ReadTimeout = 30_000;
        client.Config.DataConnectionConnectTimeout = 20_000;
        client.Config.DataConnectionReadTimeout = 30_000;
        return client;
    }

    private static string RemotePath(Uri uri) => Uri.UnescapeDataString(uri.AbsolutePath);

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !CanHandle(uri))
            return ProbeResult.Fail(source, Kind, "That is not an ftp link.");
        try
        {
            await using var client = Client(uri, null);
            await client.Connect(cancellation).ConfigureAwait(false);
            var size = await client.GetFileSize(RemotePath(uri), -1, cancellation).ConfigureAwait(false);
            return new ProbeResult
            {
                Source = source,
                Kind = Kind,
                FileName = FileNames.FromUri(uri),
                TotalBytes = size >= 0 ? size : null,
                Resumable = true,
            };
        }
        catch (Exception error) when (error is FtpException or IOException or TimeoutException or System.Net.Sockets.SocketException)
        {
            return ProbeResult.Fail(source, Kind, error.Message);
        }
    }

    public async Task RunAsync(DownloadJob job, CancellationToken cancellation)
    {
        var item = job.Item;
        var uri = new Uri(item.Source);
        var attempt = 0;
        while (true)
        {
            job.SetState(DownloadState.Connecting);
            try
            {
                await using var client = Client(uri, item.SealedSecret);
                await client.Connect(cancellation).ConfigureAwait(false);
                var path = RemotePath(uri);
                var size = await client.GetFileSize(path, -1, cancellation).ConfigureAwait(false);
                if (size >= 0) item.TotalBytes = size;

                await using (var target = EngineHelpers.OpenAppend(item.PartPath, out var existing))
                {
                    if (size >= 0 && existing > size)
                    {
                        target.SetLength(0);
                        existing = 0;
                    }
                    var segment = StreamCopy.SingleSegment(item, existing);
                    if (size < 0 || existing < size)
                    {
                        await using var remote = await client.OpenRead(path, FtpDataType.Binary, existing, true, cancellation).ConfigureAwait(false);
                        job.SetState(DownloadState.Downloading);
                        item.Connections = 1;
                        await StreamCopy.CopyAsync(remote, target, job, segment, cancellation).ConfigureAwait(false);
                    }
                }
                item.Connections = 0;
                if (size >= 0 && item.DoneBytes < size) throw new IOException("The server closed the transfer early.");
                lock (item.Gate) item.Segments.Clear();
                EngineHelpers.Finish(item);
                return;
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested
                && error is IOException or TimeoutException or System.Net.Sockets.SocketException or FtpCommandException { CompletionCode: ['4', ..] }
                && ++attempt <= job.Settings.Retries)
            {
                item.Connections = 0;
                Log.Warn($"{item.FileName}: {error.Message} (retry {attempt})");
                await Task.Delay(EngineHelpers.Backoff(attempt), cancellation).ConfigureAwait(false);
            }
            catch (FtpAuthenticationException)
            {
                throw new DownloadException("The FTP server refused the user name or password.");
            }
            catch (FtpCommandException error)
            {
                throw new DownloadException($"The FTP server said: {error.Message}");
            }
        }
    }
}
