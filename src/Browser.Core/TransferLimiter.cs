using System.Diagnostics;

namespace Browser.Core;

/// <summary>
/// Limiteur de débit par seau à jetons (token bucket), partagé entre toutes les connexions d'un transfert ou de
/// l'application. Une limite à 0 désactive le bridage sans aucun surcoût.
/// </summary>
public sealed class TransferLimiter
{
    public static TransferLimiter Global { get; } = new();

    private readonly Lock _gate = new();
    private long _bytesPerSecond;
    private double _tokens;
    private long _lastTicks = Stopwatch.GetTimestamp();

    public TransferLimiter(long bytesPerSecond = 0) => SetLimit(bytesPerSecond);

    public long BytesPerSecond => Volatile.Read(ref _bytesPerSecond);

    public void SetLimit(long bytesPerSecond)
    {
        var clamped = Math.Max(0, bytesPerSecond);
        lock (_gate)
        {
            _bytesPerSecond = clamped;
            _lastTicks = Stopwatch.GetTimestamp();
            _tokens = clamped > 0 ? Math.Min(clamped, 256L << 10) : 0;
        }
    }

    public async ValueTask WaitAsync(int bytes, CancellationToken ct)
    {
        if (bytes <= 0) return;
        var rate = Volatile.Read(ref _bytesPerSecond);
        if (rate <= 0) return;

        TimeSpan delay;
        lock (_gate)
        {
            rate = _bytesPerSecond;
            if (rate <= 0) return;
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(_lastTicks, now).TotalSeconds;
            _lastTicks = now;
            var burst = Math.Max(rate * 0.5, 64 * 1024);
            _tokens = Math.Min(burst, _tokens + elapsed * rate);
            _tokens -= bytes;
            if (_tokens >= 0) return;
            delay = TimeSpan.FromSeconds(-_tokens / rate);
        }
        if (delay > TimeSpan.FromMilliseconds(2))
            await Task.Delay(delay, ct).ConfigureAwait(false);
    }
}
