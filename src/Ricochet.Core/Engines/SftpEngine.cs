using Renci.SshNet;
using Renci.SshNet.Common;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// SFTP (files over SSH). Password sign-in, with the password sealed to this
/// Windows account; resumed by seeking past what is already on disk.
/// </summary>
public sealed class SftpEngine : IDownloadEngine
{
    public DownloadKind Kind => DownloadKind.Sftp;

    public bool CanHandle(Uri uri) => uri.Scheme is "sftp";

    private static SftpClient Client(Uri uri, string? sealedSecret)
    {
        var (user, password) = EngineHelpers.Credentials(uri, sealedSecret);
        if (string.IsNullOrEmpty(user))
            throw new DownloadException("An sftp link needs a user name, like sftp://name@host/path.");
        var port = uri.IsDefaultPort || uri.Port <= 0 ? 22 : uri.Port;
        var client = new SftpClient(uri.Host, port, user, password ?? string.Empty)
        {
            OperationTimeout = TimeSpan.FromSeconds(30),
        };
        client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(20);
        return client;
    }

    private static string RemotePath(Uri uri) => Uri.UnescapeDataString(uri.AbsolutePath);

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !CanHandle(uri))
            return ProbeResult.Fail(source, Kind, "That is not an sftp link.");
        try
        {
            using var client = Client(uri, null);
            await client.ConnectAsync(cancellation).ConfigureAwait(false);
            var attributes = client.GetAttributes(RemotePath(uri));
            return new ProbeResult
            {
                Source = source,
                Kind = Kind,
                FileName = FileNames.FromUri(uri),
                TotalBytes = attributes.Size,
                Resumable = true,
            };
        }
        catch (Exception error) when (error is SshException or IOException or System.Net.Sockets.SocketException or DownloadException)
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
                using var client = Client(uri, item.SealedSecret);
                await client.ConnectAsync(cancellation).ConfigureAwait(false);
                var path = RemotePath(uri);
                var size = client.GetAttributes(path).Size;
                item.TotalBytes = size;

                await using (var target = EngineHelpers.OpenAppend(item.PartPath, out var existing))
                {
                    if (existing > size)
                    {
                        target.SetLength(0);
                        existing = 0;
                    }
                    var segment = StreamCopy.SingleSegment(item, existing);
                    if (existing < size)
                    {
                        await using var remote = await client.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellation).ConfigureAwait(false);
                        remote.Seek(existing, SeekOrigin.Begin);
                        job.SetState(DownloadState.Downloading);
                        item.Connections = 1;
                        await StreamCopy.CopyAsync(remote, target, job, segment, cancellation).ConfigureAwait(false);
                    }
                }
                item.Connections = 0;
                if (item.DoneBytes < size) throw new IOException("The server closed the transfer early.");
                lock (item.Gate) item.Segments.Clear();
                EngineHelpers.Finish(item);
                return;
            }
            catch (SshAuthenticationException)
            {
                throw new DownloadException("The SFTP server refused the user name or password.");
            }
            catch (SftpPathNotFoundException)
            {
                throw new DownloadException("That file is not on the SFTP server.");
            }
            catch (Exception error) when (!cancellation.IsCancellationRequested
                && error is SshConnectionException or SshOperationTimeoutException or IOException or System.Net.Sockets.SocketException
                && ++attempt <= job.Settings.Retries)
            {
                item.Connections = 0;
                Log.Warn($"{item.FileName}: {error.Message} (retry {attempt})");
                await Task.Delay(EngineHelpers.Backoff(attempt), cancellation).ConfigureAwait(false);
            }
        }
    }
}
