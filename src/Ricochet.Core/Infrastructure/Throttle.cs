using System.Diagnostics;

namespace Ricochet.Core.Infrastructure;

/// <summary>
/// A token bucket. Callers spend bytes as they read them and are made to wait
/// when they have spent more than the rate allows; a rate of zero means no
/// cap. Shared by every connection that should count towards the same limit.
/// </summary>
public sealed class Throttle
{
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _rate;
    private double _tokens;
    private double _last;

    public Throttle(long bytesPerSecond = 0) => _rate = bytesPerSecond;

    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _rate);
        set
        {
            lock (_gate)
            {
                _rate = Math.Max(0, value);
                _tokens = 0;
                _last = _clock.Elapsed.TotalSeconds;
            }
        }
    }

    public bool Unlimited => BytesPerSecond <= 0;

    public ValueTask SpendAsync(int bytes, CancellationToken cancellation)
    {
        double wait;
        lock (_gate)
        {
            if (_rate <= 0) return ValueTask.CompletedTask;
            var now = _clock.Elapsed.TotalSeconds;
            // At most a quarter second of burst, so a cap feels like a cap.
            _tokens = Math.Min(_rate * 0.25, _tokens + (now - _last) * _rate);
            _last = now;
            _tokens -= bytes;
            if (_tokens >= 0) return ValueTask.CompletedTask;
            wait = -_tokens / _rate;
        }
        return new ValueTask(Task.Delay(TimeSpan.FromSeconds(wait), cancellation));
    }
}

/// <summary>Spends against several throttles at once (global, then the item's own).</summary>
public static class ThrottleExtensions
{
    public static async ValueTask SpendAsync(this IReadOnlyList<Throttle> throttles, int bytes, CancellationToken cancellation)
    {
        foreach (var t in throttles)
        {
            if (!t.Unlimited) await t.SpendAsync(bytes, cancellation).ConfigureAwait(false);
        }
    }
}
