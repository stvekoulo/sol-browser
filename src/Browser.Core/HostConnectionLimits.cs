using System.Net;

namespace Browser.Core;

/// <summary>
/// Apprend automatiquement la limite de connexions simultanées acceptée par un serveur : quand un hôte refuse des
/// connexions supplémentaires (429, 503, 509) alors que d'autres reçoivent activement, on retient un plafond temporaire
/// pour éviter les bannissements et l'échec du téléchargement.
/// </summary>
public sealed class HostConnectionLimits
{
    public static HostConnectionLimits Default { get; } = new();
    public static readonly TimeSpan Decay = TimeSpan.FromMinutes(10);
    private const int NeededObservations = 2;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTime> _clock;

    public HostConnectionLimits(Func<DateTime>? clock = null) => _clock = clock ?? (() => DateTime.UtcNow);

    private sealed class Entry
    {
        public int Cap;
        public int Refusals;
        public int PeakWorking;
        public DateTime UpdatedUtc;
    }

    public static string KeyOf(Uri uri) => $"{uri.Host.ToLowerInvariant()}:{uri.Port}";

    public static bool IsConcurrencyRefusal(HttpStatusCode? status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or (HttpStatusCode)509;

    public int? GetCap(string hostKey)
    {
        if (string.IsNullOrEmpty(hostKey)) return null;
        var now = _clock();
        lock (_gate)
        {
            if (!_entries.TryGetValue(hostKey, out var entry)) return null;
            if (now - entry.UpdatedUtc >= Decay) { _entries.Remove(hostKey); return null; }
            return entry.Refusals >= NeededObservations ? entry.Cap : null;
        }
    }

    public void RecordWorking(string hostKey, int working)
    {
        if (string.IsNullOrEmpty(hostKey) || working <= 0) return;
        var now = _clock();
        lock (_gate)
        {
            var entry = GetOrReset(hostKey, now);
            if (working > entry.PeakWorking) { entry.PeakWorking = working; entry.UpdatedUtc = now; }
            if (entry.Cap > 0 && working > entry.Cap) { entry.Cap = working; entry.UpdatedUtc = now; }
        }
    }

    public int? RecordRefused(string hostKey, int working)
    {
        if (string.IsNullOrEmpty(hostKey)) return null;
        var now = _clock();
        lock (_gate)
        {
            var entry = GetOrReset(hostKey, now);
            var observed = Math.Max(1, Math.Max(working, entry.PeakWorking));
            entry.Cap = entry.Cap == 0 ? observed : Math.Max(entry.Cap, observed);
            entry.Refusals++;
            entry.UpdatedUtc = now;
            return entry.Refusals >= NeededObservations ? entry.Cap : null;
        }
    }

    public void Reset()
    {
        lock (_gate) _entries.Clear();
    }

    private Entry GetOrReset(string hostKey, DateTime now)
    {
        if (!_entries.TryGetValue(hostKey, out var entry) || now - entry.UpdatedUtc >= Decay)
        {
            entry = new Entry { UpdatedUtc = now };
            _entries[hostKey] = entry;
        }
        return entry;
    }
}
