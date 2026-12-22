using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Browser.Core;

/// <summary>Une plage d'octets d'un fichier : <see cref="Position"/> avance de <see cref="Start"/> vers <see cref="End"/> (inclus).</summary>
public sealed class Segment
{
    public long Start { get; set; }
    public long End { get; set; }
    public long Position { get; set; }
    public bool Taken { get; set; }
    public long Remaining => Math.Max(0, End - Position + 1);

    /// <summary>Octets réservés dont l'écriture sur disque n'est pas finie : le plan enregistré ne les compte pas.</summary>
    [JsonIgnore] public int Unwritten { get; set; }
    [JsonIgnore] public int OwnerId { get; set; }
    [JsonIgnore] public bool Receiving { get; set; }
    [JsonIgnore] public long AssignedTicks { get; set; }
    [JsonIgnore] public long FirstByteTicks { get; set; }
    [JsonIgnore] public long LastHeardTicks { get; set; }
    [JsonIgnore] public double LongestGapSeconds { get; set; }
    [JsonIgnore] public long RunBytes { get; set; }
}

/// <summary>
/// Découpage dynamique d'un fichier en plages téléchargées en parallèle : alignement 4 Ko, évitement des coupes inutiles
/// en fin de transfert, détection des connexions bloquées ou lentes et sauvegarde atomique sur disque.
/// Non thread-safe : l'appelant verrouille l'instance.
/// </summary>
public sealed class SegmentPlan
{
    public const long Align = 4096;
    private const long ShownMinBytes = 64 << 10;
    private const double ShownMinSeconds = 0.25;

    public long Total { get; init; }
    public string? Validator { get; init; }
    public List<Segment> Segments { get; init; } = [];
    [JsonIgnore] public double? PaceBytesPerSecond { get; private set; }
    [JsonIgnore] public long LastAnyByteTicks { get; private set; }

    public long Done => Segments.Sum(s => Math.Min(s.Position, s.End + 1) - s.Start);

    public static SegmentPlan Split(long total, int parts, string? validator)
    {
        if (total <= 0) throw new ArgumentOutOfRangeException(nameof(total));
        parts = (int)Math.Clamp(parts, 1, Math.Max(1, total));
        var plan = new SegmentPlan { Total = total, Validator = validator };
        var align = total >= Align * 4 && parts > 1;
        var size = total / parts;
        var cursor = 0L;
        for (var i = 0; i < parts; i++)
        {
            var start = cursor;
            long end;
            if (i == parts - 1) end = total - 1;
            else
            {
                var nextStart = (i + 1) * size;
                if (align)
                {
                    var aligned = nextStart - (nextStart % Align);
                    if (aligned > start) nextStart = aligned;
                }
                end = Math.Max(start, nextStart - 1);
            }
            plan.Segments.Add(new Segment { Start = start, End = end, Position = start });
            cursor = end + 1;
            if (cursor >= total) break;
        }
        return plan;
    }

    public Segment? Next(long minimum) => Next(minimum, ownerId: 0, nowTicks: 0, graceSeconds: 0);

    public Segment? Next(long minimum, int ownerId, long nowTicks, double graceSeconds)
    {
        if (Segments.FirstOrDefault(s => !s.Taken && s.Remaining > 0) is { } waiting)
        {
            Assign(waiting, ownerId, nowTicks);
            return waiting;
        }
        var largest = Segments
            .Where(s => s.Taken && s.Remaining >= 2 * minimum && WorthSplitting(s, nowTicks, graceSeconds))
            .MaxBy(s => s.Remaining);
        if (largest is null) return null;
        var middle = largest.Position + largest.Remaining / 2;
        if (largest.Remaining >= Align * 4)
        {
            var aligned = middle - (middle % Align);
            if (aligned >= largest.Position + minimum && largest.End - aligned + 1 >= minimum) middle = aligned;
        }
        var stolen = new Segment { Start = middle, End = largest.End, Position = middle };
        largest.End = middle - 1;
        Segments.Add(stolen);
        Assign(stolen, ownerId, nowTicks);
        return stolen;
    }

    public void Assign(Segment segment, int ownerId, long nowTicks)
    {
        segment.Taken = true;
        segment.OwnerId = ownerId;
        segment.Receiving = false;
        segment.AssignedTicks = nowTicks;
        segment.FirstByteTicks = 0;
        segment.LastHeardTicks = nowTicks;
        segment.LongestGapSeconds = 0;
        segment.RunBytes = 0;
    }

    public void Release(Segment segment, long nowTicks)
    {
        if (segment.Receiving && nowTicks > 0 && ShownSpeed(segment, nowTicks) is { } speed)
            PaceBytesPerSecond = PaceBytesPerSecond is { } current ? current * 0.7 + speed * 0.3 : speed;
        segment.Taken = false;
        segment.OwnerId = 0;
        segment.Receiving = false;
    }

    public void NoteBytes(Segment segment, int count, long nowTicks)
    {
        if (count <= 0) return;
        if (nowTicks > 0)
        {
            if (segment.LastHeardTicks > 0)
            {
                var gap = Stopwatch.GetElapsedTime(segment.LastHeardTicks, nowTicks).TotalSeconds;
                if (gap > segment.LongestGapSeconds) segment.LongestGapSeconds = gap;
            }
            if (!segment.Receiving) { segment.Receiving = true; segment.FirstByteTicks = nowTicks; }
            segment.LastHeardTicks = nowTicks;
            LastAnyByteTicks = nowTicks;
        }
        segment.RunBytes += count;
    }

    public int ActiveReceivingCount => Segments.Count(s => s.Taken && s.Receiving && s.Remaining > 0);

    public Segment? FindStalled(long nowTicks, double stallSeconds, double absoluteSilenceSeconds)
    {
        if (nowTicks <= 0) return null;
        var othersActive = LastAnyByteTicks > 0 && Stopwatch.GetElapsedTime(LastAnyByteTicks, nowTicks).TotalSeconds < stallSeconds;
        foreach (var s in Segments)
        {
            if (!s.Taken || s.OwnerId == 0 || s.Remaining == 0 || s.LastHeardTicks == 0) continue;
            var silent = Stopwatch.GetElapsedTime(s.LastHeardTicks, nowTicks).TotalSeconds;
            if (silent >= absoluteSilenceSeconds) return s;
            if (othersActive && silent >= Math.Max(stallSeconds, s.LongestGapSeconds * 4)) return s;
        }
        return null;
    }

    public Segment? FindSlow(long nowTicks, double minAgeSeconds, double slowRatio, double minRemainingSeconds)
    {
        if (nowTicks <= 0) return null;
        var speeds = Segments
            .Where(s => s.Taken && s.Receiving && s.Remaining > 0)
            .Select(s => (Segment: s, Speed: ShownSpeed(s, nowTicks)))
            .Where(x => x.Speed is > 0)
            .ToArray();
        if (speeds.Length < 2) return null;
        var avg = speeds.Average(x => x.Speed!.Value);
        var threshold = avg / slowRatio;
        foreach (var (seg, speed) in speeds)
        {
            var age = Stopwatch.GetElapsedTime(seg.AssignedTicks, nowTicks).TotalSeconds;
            if (age < minAgeSeconds || speed!.Value >= threshold) continue;
            if (seg.Remaining / speed.Value >= minRemainingSeconds) return seg;
        }
        return null;
    }

    public bool WorthSplitting(Segment segment, long nowTicks, double graceSeconds)
    {
        if (nowTicks <= 0 || graceSeconds <= 0) return true;
        var speed = ShownSpeed(segment, nowTicks) ?? PaceBytesPerSecond;
        if (speed is null or <= 0) return true;
        return segment.Remaining / speed.Value >= graceSeconds * 2;
    }

    private static double? ShownSpeed(Segment segment, long nowTicks)
    {
        if (!segment.Taken || !segment.Receiving || segment.RunBytes < ShownMinBytes || segment.FirstByteTicks <= 0) return null;
        var elapsed = Stopwatch.GetElapsedTime(segment.FirstByteTicks, nowTicks).TotalSeconds;
        return elapsed >= ShownMinSeconds ? segment.RunBytes / elapsed : null;
    }

    /// <summary>Réserve jusqu'à <paramref name="count"/> octets de la plage : la position d'écriture et le nombre accordé.</summary>
    public static (long Offset, int Count) Reserve(Segment segment, int count)
    {
        var granted = (int)Math.Min(count, segment.Remaining);
        var offset = segment.Position;
        segment.Position += granted;
        return (offset, granted);
    }

    public string ToJson() => JsonSerializer.Serialize(new Saved(Total, Validator, Segments.Select(s => new[] { s.Start, s.End, s.Position - s.Unwritten }).ToArray()));

    public void SaveAtomic(string path) => WriteAtomic(path, ToJson());

    public static void WriteAtomic(string path, string json)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Plan enregistré lors d'une pause ou d'une sauvegarde périodique ; null s'il est illisible ou incohérent.</summary>
    public static SegmentPlan? FromJson(string json)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(json);
            if (saved is null || saved.Total <= 0 || saved.Ranges is null) return null;
            var plan = new SegmentPlan { Total = saved.Total, Validator = saved.Validator };
            foreach (var r in saved.Ranges)
            {
                if (r.Length != 3 || r[0] < 0 || r[1] >= saved.Total || r[0] > r[1] + 1 || r[2] < r[0] || r[2] > r[1] + 1) return null;
                plan.Segments.Add(new Segment { Start = r[0], End = r[1], Position = r[2] });
            }
            return plan.Segments.Count > 0 ? plan : null;
        }
        catch (JsonException) { return null; }
    }

    private sealed record Saved(long Total, string? Validator, long[][] Ranges);
}
