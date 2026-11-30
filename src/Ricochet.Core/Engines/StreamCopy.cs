using System.Buffers;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Engines;

/// <summary>The read-throttle-write loop shared by the single-stream engines.</summary>
internal static class StreamCopy
{
    public static async Task CopyAsync(Stream source, Stream target, DownloadJob job, Segment segment, CancellationToken cancellation)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 17);
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false);
                if (read == 0) break;
                await job.Throttles.SpendAsync(read, cancellation).ConfigureAwait(false);
                await target.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                lock (job.Item.Gate)
                {
                    segment.Done += read;
                    job.Item.DoneBytes += read;
                }
            }
            await target.FlushAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>One segment covering the whole file, continuing from what is
    /// already on disk.</summary>
    public static Segment SingleSegment(DownloadItem item, long existing)
    {
        lock (item.Gate)
        {
            var segment = new Segment { Start = 0, End = item.TotalBytes is > 0 ? item.TotalBytes.Value - 1 : -1, Done = existing };
            item.Segments = [segment];
            item.DoneBytes = existing;
            return segment;
        }
    }
}
