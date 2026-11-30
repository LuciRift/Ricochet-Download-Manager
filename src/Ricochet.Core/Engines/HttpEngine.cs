using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>
/// HTTP and HTTPS, over several connections at once.
/// </summary>
/// <remarks>
/// <para>
/// The file is split into byte ranges, each fetched by its own connection
/// and written straight to its place in a preallocated part file. When one
/// connection finishes early it takes half of whatever range has the most
/// left, so a slow mirror connection does not hold up the end of a download.
/// </para>
/// <para>
/// Every range's progress lives on the item, so pausing (cancelling) and
/// starting again picks each one up where it stopped. A server that does not
/// honour ranges gets one connection and, if it drops, a fresh start.
/// </para>
/// </remarks>
public sealed class HttpEngine(HttpClientFactory clients) : IDownloadEngine
{
    internal HttpClientFactory Clients { get; } = clients;

    /// <summary>No range is split smaller than this.</summary>
    internal static long MinimumSegment { get; set; } = 1024 * 1024;

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    public DownloadKind Kind => DownloadKind.Http;

    public bool CanHandle(Uri uri) => uri.Scheme is "http" or "https";

    public Settings Settings { get; set; } = new();

    public async Task<ProbeResult> ProbeAsync(string source, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !CanHandle(uri))
            return ProbeResult.Fail(source, Kind, "That is not an http or https link.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var response = await Clients.Get(Settings).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return ProbeResult.Fail(source, Kind, $"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.");

            var final = response.RequestMessage?.RequestUri ?? uri;
            long? total;
            bool resumable;
            if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.Length is long length)
            {
                total = length;
                resumable = true;
            }
            else
            {
                total = response.Content.Headers.ContentLength;
                resumable = false;
            }

            var name = FileNames.FromContentDisposition(response.Content.Headers.ContentDisposition) ?? FileNames.FromUri(final);
            if (!Path.HasExtension(name) && response.Content.Headers.ContentType?.MediaType is string media)
            {
                name += media switch
                {
                    "text/html" => ".html",
                    "application/pdf" => ".pdf",
                    "application/zip" => ".zip",
                    "application/json" => ".json",
                    "image/png" => ".png",
                    "image/jpeg" => ".jpg",
                    "video/mp4" => ".mp4",
                    _ => string.Empty,
                };
            }

            return new ProbeResult { Source = source, Kind = Kind, FileName = name, TotalBytes = total, Resumable = resumable };
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return ProbeResult.Fail(source, Kind, "The server took too long to answer.");
        }
        catch (HttpRequestException error)
        {
            return ProbeResult.Fail(source, Kind, error.Message);
        }
    }

    /// <summary>Splits a file into ranges, or one open-ended range if it
    /// cannot be split.</summary>
    internal static List<Segment> Plan(long? total, bool resumable, int connections)
    {
        if (total is null or <= 0 || !resumable)
            return [new Segment { Start = 0, End = total is > 0 ? total.Value - 1 : -1 }];

        var count = (int)Math.Clamp(total.Value / MinimumSegment, 1, Math.Max(1, connections));
        var size = total.Value / count;
        var list = new List<Segment>(count);
        for (var i = 0; i < count; i++)
        {
            var start = i * size;
            var end = i == count - 1 ? total.Value - 1 : start + size - 1;
            list.Add(new Segment { Start = start, End = end });
        }
        return list;
    }

    public async Task RunAsync(DownloadJob job, CancellationToken cancellation)
    {
        var item = job.Item;
        Settings = job.Settings;
        job.SetState(DownloadState.Connecting);

        var fresh = item.Segments.Count == 0 || !File.Exists(item.PartPath) || (!item.Resumable && item.DoneBytes > 0);
        if (fresh)
        {
            var probe = await ProbeAsync(item.Source, cancellation).ConfigureAwait(false);
            if (!probe.Ok) throw new DownloadException(probe.Error!);
            lock (item.Gate)
            {
                item.TotalBytes = probe.TotalBytes;
                item.Resumable = probe.Resumable;
                item.DoneBytes = 0;
                item.Segments = Plan(probe.TotalBytes, probe.Resumable, job.Settings.ConnectionsPerFile);
            }
            if (File.Exists(item.PartPath)) File.Delete(item.PartPath);
        }

        Directory.CreateDirectory(item.Folder);
        using (var handle = File.OpenHandle(item.PartPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous))
        {
            if (fresh && item.TotalBytes is > 0) RandomAccess.SetLength(handle, item.TotalBytes.Value);
            job.SetState(DownloadState.Downloading);
            await new Transfer(this, job, handle, cancellation).RunAsync().ConfigureAwait(false);
        }

        lock (item.Gate)
        {
            item.Segments.Clear();
            item.TotalBytes ??= item.DoneBytes;
        }
        EngineHelpers.Finish(item);
    }

    /// <summary>One run of one download: its connections and their ranges.</summary>
    private sealed class Transfer(HttpEngine engine, DownloadJob job, SafeFileHandle handle, CancellationToken outer)
    {
        private readonly DownloadItem _item = job.Item;
        // Cancelled by a pause (outer) or by one range failing for good.
        private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        private CancellationToken cancellation => _stop.Token;
        private readonly HashSet<Segment> _busy = [];
        // How many connections this server is given; lowered when it says
        // "too many" (429 or 503) while others are still working.
        private int _limit = 1;
        private int _alive;
        // Connections the server has actually accepted and is streaming.
        private int _streaming;

        public async Task RunAsync()
        {
            _limit = Math.Max(1, _item.Resumable ? job.Settings.ConnectionsPerFile : 1);
            var running = new Dictionary<Task, Segment>();

            void StartNext()
            {
                while (running.Count < Volatile.Read(ref _limit))
                {
                    Segment? next;
                    lock (_item.Gate)
                    {
                        next = _item.Segments.FirstOrDefault(s => !s.IsFinished && !_busy.Contains(s)) ?? Split();
                        if (next is null) return;
                        _busy.Add(next);
                    }
                    Interlocked.Increment(ref _alive);
                    running.Add(WorkAsync(next), next);
                }
            }

            StartNext();
            while (running.Count > 0)
            {
                var done = await Task.WhenAny(running.Keys).ConfigureAwait(false);
                var segment = running[done];
                running.Remove(done);
                lock (_item.Gate) _busy.Remove(segment);

                if (done.IsFaulted || done.IsCanceled)
                {
                    // One range that has used up its retries fails the whole
                    // download; the others are told to stop and their
                    // progress is kept for a retry.
                    await _stop.CancelAsync().ConfigureAwait(false);
                    try { await Task.WhenAll(running.Keys).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
                    catch (Exception) { /* their own errors are not the first error */ }
                    await done.ConfigureAwait(false);
                }
                StartNext();
            }

            lock (_item.Gate)
            {
                if (_item.TotalBytes is > 0 && _item.Segments.Any(s => !s.IsFinished))
                    throw new DownloadException("The download ended with parts still missing.");
            }
        }

        /// <summary>Takes the back half of the busiest range, if it is worth
        /// another connection. Called under the item's lock.</summary>
        private Segment? Split()
        {
            if (!_item.Resumable) return null;
            var victim = _item.Segments
                .Where(s => s.End >= 0 && !s.IsFinished && _busy.Contains(s))
                .MaxBy(s => s.End - s.Position);
            if (victim is null) return null;
            var remaining = victim.End - victim.Position + 1;
            if (remaining < MinimumSegment * 2) return null;
            var middle = victim.Position + remaining / 2;
            var added = new Segment { Start = middle, End = victim.End };
            victim.End = middle - 1;
            _item.Segments.Add(added);
            _item.Segments.Sort((a, b) => a.Start.CompareTo(b.Start));
            return added;
        }

        private async Task WorkAsync(Segment segment)
        {
            var attempt = 0;
            var buffer = ArrayPool<byte>.Shared.Rent(1 << 17);
            try
            {
                while (true)
                {
                    try
                    {
                        await FetchAsync(segment, buffer).ConfigureAwait(false);
                        return;
                    }
                    catch (ServerBusyException) when (!cancellation.IsCancellationRequested && Volatile.Read(ref _streaming) > 0)
                    {
                        // Turned away while other connections are streaming: the
                        // server allows as many as it has accepted. This range
                        // goes back to be picked up when one of those finishes.
                        var allowed = Math.Max(1, Volatile.Read(ref _streaming));
                        if (Interlocked.Exchange(ref _limit, allowed) != allowed)
                            Log.Info($"{_item.FileName}: the server allows {allowed} connection{(allowed == 1 ? "" : "s")}; using that many.");
                        return;
                    }
                    catch (Exception error) when (!cancellation.IsCancellationRequested && IsTransient(error) && ++attempt <= job.Settings.Retries)
                    {
                        Log.Warn($"{_item.FileName}: {error.Message} (retry {attempt} of {job.Settings.Retries})");
                        if (!_item.Resumable)
                        {
                            lock (_item.Gate)
                            {
                                _item.DoneBytes -= segment.Done;
                                segment.Done = 0;
                            }
                        }
                        var wait = error is ServerBusyException { RetryAfter: { } after } ? after : EngineHelpers.Backoff(attempt);
                        await Task.Delay(wait, cancellation).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref _alive);
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static bool IsTransient(Exception error) =>
            error is HttpRequestException or IOException or OperationCanceledException
            || (error is DownloadException d && d.InnerException is HttpRequestException);

        private async Task FetchAsync(Segment segment, byte[] buffer)
        {
            long from, to;
            lock (_item.Gate)
            {
                if (segment.IsFinished) return;
                from = segment.Position;
                to = segment.End;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, _item.Source);
            if (_item.Resumable) request.Headers.Range = new RangeHeaderValue(from, to < 0 ? null : to);
            if (!string.IsNullOrEmpty(_item.Referrer) && Uri.TryCreate(_item.Referrer, UriKind.Absolute, out var referrer))
                request.Headers.Referrer = referrer;

            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            idle.CancelAfter(ReadTimeout);
            using var response = await engine.Clients.Get(job.Settings)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                throw new ServerBusyException((int)response.StatusCode, response.Headers.RetryAfter?.Delta);
            if ((int)response.StatusCode >= 500)
                throw new HttpRequestException($"The server answered {(int)response.StatusCode}.");
            if (!response.IsSuccessStatusCode)
                throw new DownloadException($"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            if (_item.Resumable && response.StatusCode != HttpStatusCode.PartialContent && from > 0)
                throw new DownloadException("The server stopped accepting resumed downloads. Retry to start this file again.");

            Interlocked.Increment(ref ConnectionsField(_item));
            Interlocked.Increment(ref _streaming);
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                while (true)
                {
                    var want = buffer.Length;
                    lock (_item.Gate)
                    {
                        if (segment.End >= 0)
                        {
                            var left = segment.End - segment.Position + 1;
                            if (left <= 0) return;
                            want = (int)Math.Min(want, left);
                        }
                    }

                    idle.CancelAfter(ReadTimeout);
                    var read = await stream.ReadAsync(buffer.AsMemory(0, want), idle.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    await job.Throttles.SpendAsync(read, cancellation).ConfigureAwait(false);

                    long position;
                    lock (_item.Gate)
                    {
                        position = segment.Position;
                        if (segment.End >= 0)
                        {
                            // Another connection may have taken the back half
                            // of this range while that read was in flight.
                            var left = segment.End - position + 1;
                            if (left <= 0) return;
                            read = (int)Math.Min(read, left);
                        }
                    }

                    await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), position, cancellation).ConfigureAwait(false);
                    lock (_item.Gate)
                    {
                        segment.Done += read;
                        _item.DoneBytes += read;
                    }
                }

                lock (_item.Gate)
                {
                    if (segment.End < 0)
                    {
                        // Size unknown until now: the stream ending is the end.
                        segment.End = segment.Start + segment.Done - 1;
                        _item.TotalBytes = _item.DoneBytes;
                        return;
                    }
                    if (!segment.IsFinished) throw new IOException("The connection closed early.");
                }
            }
            finally
            {
                Interlocked.Decrement(ref _streaming);
                Interlocked.Decrement(ref ConnectionsField(_item));
            }
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DownloadItem, StrongBox> Counters = new();

    private sealed class StrongBox { public int Value; }

    private static ref int ConnectionsField(DownloadItem item) => ref Counters.GetOrCreateValue(item).Value;

    /// <summary>How many connections a download has open right now.</summary>
    public static int OpenConnections(DownloadItem item) =>
        Counters.TryGetValue(item, out var box) ? Volatile.Read(ref box.Value) : 0;
}

/// <summary>The server said "too many" (429 or 503).</summary>
public sealed class ServerBusyException(int status, TimeSpan? retryAfter)
    : HttpRequestException($"The server answered {status}: too many connections.")
{
    public TimeSpan? RetryAfter { get; } = retryAfter is { } r && r > TimeSpan.Zero && r < TimeSpan.FromMinutes(2) ? r : null;
}
