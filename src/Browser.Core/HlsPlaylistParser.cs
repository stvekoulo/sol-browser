using System.Globalization;
using System.Text.RegularExpressions;

namespace Browser.Core;

public enum HlsParseStatus { Ok, Live, Protected, Invalid }

public sealed record HlsMasterVariant(string Url, int Height, long Bandwidth, string? AudioGroup);
public sealed record HlsAudioTrack(string GroupId, string? Language, string? Name, bool IsDefault, bool AutoSelect, string Url);
public sealed record HlsKey(string Uri, byte[]? ExplicitIv);
public sealed record HlsSegment(string Url, long Sequence, long? ByteRangeOffset, long? ByteRangeLength, HlsKey? Key);
public sealed record HlsMasterPlaylist(HlsMasterVariant[] Variants, HlsAudioTrack[] AudioTracks);
public sealed record HlsMediaPlaylist(HlsSegment? InitMap, HlsSegment[] Segments);

/// <summary>
/// Analyseur pur (sans I/O) des playlists HLS master et média (RFC 8216) : variantes, pistes audio séparées,
/// segments d'initialisation EXT-X-MAP, plages EXT-X-BYTERANGE et chiffrement AES-128.
/// </summary>
public static class HlsPlaylistParser
{
    public const int MaxManifestBytes = 2_000_000;
    public const int MaxSegments = 20_000;

    public static bool IsMaster(string text) =>
        text.Contains("#EXT-X-STREAM-INF:", StringComparison.Ordinal);

    public static HlsMasterPlaylist ParseMaster(string baseUrl, string text)
    {
        if (!VideoSources.IsHttp(baseUrl) || text.Length > MaxManifestBytes || !text.TrimStart().StartsWith("#EXTM3U", StringComparison.Ordinal))
            return new([], []);
        var baseUri = new Uri(baseUrl);
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        var variants = new List<HlsMasterVariant>();
        var audioTracks = new List<HlsAudioTrack>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-MEDIA:".Length..]);
                if (!attrs.TryGetValue("TYPE", out var type) || !type.Equals("AUDIO", StringComparison.OrdinalIgnoreCase)) continue;
                if (!attrs.TryGetValue("GROUP-ID", out var groupId) || !attrs.TryGetValue("URI", out var rawUri)) continue;
                if (ResolveHttp(baseUri, rawUri) is not { } target) continue;
                audioTracks.Add(new(
                    groupId,
                    attrs.GetValueOrDefault("LANGUAGE"),
                    attrs.GetValueOrDefault("NAME"),
                    attrs.GetValueOrDefault("DEFAULT")?.Equals("YES", StringComparison.OrdinalIgnoreCase) == true,
                    attrs.GetValueOrDefault("AUTOSELECT")?.Equals("YES", StringComparison.OrdinalIgnoreCase) == true,
                    target));
            }
            else if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-STREAM-INF:".Length..]);
                var next = lines.Skip(i + 1).FirstOrDefault(s => s.Length > 0 && !s.StartsWith('#'));
                if (next is null || ResolveHttp(baseUri, next) is not { } target) continue;
                var height = 0;
                if (attrs.TryGetValue("RESOLUTION", out var res))
                {
                    var match = Regex.Match(res, @"^\d+x(\d+)$", RegexOptions.IgnoreCase);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var h)) height = h;
                }
                long.TryParse(attrs.GetValueOrDefault("BANDWIDTH"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bw);
                variants.Add(new(target, height, Math.Max(0, bw), attrs.GetValueOrDefault("AUDIO")));
            }
        }
        return new(variants.Take(120).ToArray(), audioTracks.Take(120).ToArray());
    }

    public static (HlsMasterVariant? Variant, HlsAudioTrack? Audio) PickVariant(HlsMasterPlaylist master, int targetHeight)
    {
        if (master.Variants.Length == 0) return (null, null);
        HlsMasterVariant chosen;
        if (targetHeight > 0)
        {
            var heights = master.Variants.Select(v => v.Height).Where(h => h > 0).Distinct().ToArray();
            var desired = heights.Length > 0 ? VideoQualitySelection.Pick(heights, targetHeight) : 0;
            chosen = master.Variants
                .Where(v => desired == 0 || v.Height == desired)
                .OrderByDescending(v => v.Bandwidth)
                .First();
        }
        else
        {
            chosen = master.Variants.OrderByDescending(v => v.Height).ThenByDescending(v => v.Bandwidth).First();
        }
        HlsAudioTrack? audio = null;
        if (!string.IsNullOrEmpty(chosen.AudioGroup))
        {
            var group = master.AudioTracks.Where(a => a.GroupId == chosen.AudioGroup).ToArray();
            audio = group.FirstOrDefault(a => a.IsDefault) ?? group.FirstOrDefault(a => a.AutoSelect) ?? group.FirstOrDefault();
        }
        return (chosen, audio);
    }

    public static (HlsParseStatus Status, HlsMediaPlaylist? Playlist) ParseMedia(string baseUrl, string text)
    {
        if (!VideoSources.IsHttp(baseUrl) || text.Length > MaxManifestBytes || !text.TrimStart().StartsWith("#EXTM3U", StringComparison.Ordinal))
            return (HlsParseStatus.Invalid, null);
        var baseUri = new Uri(baseUrl);
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        var hasEndList = lines.Any(l => l == "#EXT-X-ENDLIST");
        if (!hasEndList) return (HlsParseStatus.Live, null);

        long sequence = 0;
        HlsKey? activeKey = null;
        HlsSegment? initMap = null;
        (long? Offset, long? Length)? pendingRange = null;
        long nextSubrangeOffset = 0;
        var segments = new List<HlsSegment>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal))
            {
                long.TryParse(line["#EXT-X-MEDIA-SEQUENCE:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sequence);
            }
            else if (line.StartsWith("#EXT-X-KEY:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-KEY:".Length..]);
                var method = attrs.GetValueOrDefault("METHOD")?.ToUpperInvariant() ?? "NONE";
                if (method == "NONE") { activeKey = null; continue; }
                if (method != "AES-128") return (HlsParseStatus.Protected, null);
                if (!attrs.TryGetValue("URI", out var rawKeyUri) || ResolveHttp(baseUri, rawKeyUri) is not { } keyUri)
                    return (HlsParseStatus.Invalid, null);
                byte[]? iv = null;
                if (attrs.TryGetValue("IV", out var rawIv))
                {
                    iv = ParseIv(rawIv);
                    if (iv is null) return (HlsParseStatus.Invalid, null);
                }
                activeKey = new HlsKey(keyUri, iv);
            }
            else if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var attrs = ParseAttributes(line["#EXT-X-MAP:".Length..]);
                if (!attrs.TryGetValue("URI", out var rawMapUri) || ResolveHttp(baseUri, rawMapUri) is not { } mapUri) continue;
                var (off, len) = ParseByteRange(attrs.GetValueOrDefault("BYTERANGE"), 0);
                // Une clé déclarée avant l'en-tête le chiffre aussi (RFC 8216, 4.3.2.5).
                var map = new HlsSegment(mapUri, -1, off, len, activeKey);
                // Plusieurs en-têtes ne se recollent pas bout à bout : l'autre moteur s'en charge.
                if (initMap is not null && (initMap.Url, initMap.ByteRangeOffset, initMap.ByteRangeLength) != (map.Url, off, len)) return (HlsParseStatus.Invalid, null);
                initMap ??= map;
            }
            else if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
            {
                var (off, len) = ParseByteRange(line["#EXT-X-BYTERANGE:".Length..].Trim(), nextSubrangeOffset);
                if (len is null or <= 0 || off is null or < 0) return (HlsParseStatus.Invalid, null);
                pendingRange = (off, len);
                nextSubrangeOffset = off.Value + len.Value;
            }
            else if (!line.StartsWith('#'))
            {
                if (segments.Count >= MaxSegments) return (HlsParseStatus.Invalid, null);
                if (ResolveHttp(baseUri, line) is not { } segUrl) return (HlsParseStatus.Invalid, null);
                segments.Add(new HlsSegment(segUrl, sequence++, pendingRange?.Offset, pendingRange?.Length, activeKey));
                pendingRange = null;
            }
        }
        return segments.Count > 0 ? (HlsParseStatus.Ok, new HlsMediaPlaylist(initMap, segments.ToArray())) : (HlsParseStatus.Invalid, null);
    }

    public static byte[] SequenceIv(long sequence)
    {
        var iv = new byte[16];
        var value = (ulong)Math.Max(0, sequence);
        for (var i = 15; i >= 8; i--) { iv[i] = (byte)(value & 0xFF); value >>= 8; }
        return iv;
    }

    public static byte[]? ParseIv(string raw)
    {
        if (!raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return null;
        var hex = raw[2..];
        if (hex.Length == 0 || hex.Length > 32 || !hex.All(Uri.IsHexDigit)) return null;
        return Convert.FromHexString(hex.PadLeft(32, '0'));
    }

    private static (long? Offset, long? Length) ParseByteRange(string? spec, long fallbackOffset)
    {
        if (string.IsNullOrWhiteSpace(spec)) return (null, null);
        var parts = spec.Split('@', 2);
        if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) || length <= 0)
            return (null, null);
        if (parts.Length == 2)
            return long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) && offset >= 0
                ? (offset, length) : (null, null);
        return (fallbackOffset, length);
    }

    private static string? ResolveHttp(Uri baseUri, string relative) =>
        Uri.TryCreate(baseUri, relative.Trim(), out var resolved) && VideoSources.IsHttp(resolved.AbsoluteUri) ? resolved.AbsoluteUri : null;

    internal static Dictionary<string, string> ParseAttributes(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var span = text.AsSpan();
        var pos = 0;
        while (pos < span.Length)
        {
            while (pos < span.Length && (span[pos] == ',' || char.IsWhiteSpace(span[pos]))) pos++;
            var eq = span[pos..].IndexOf('=');
            if (eq <= 0) break;
            var name = span.Slice(pos, eq).Trim().ToString();
            pos += eq + 1;
            string value;
            if (pos < span.Length && span[pos] == '"')
            {
                pos++;
                var endQuote = span[pos..].IndexOf('"');
                if (endQuote < 0) { value = span[pos..].ToString(); pos = span.Length; }
                else { value = span.Slice(pos, endQuote).ToString(); pos += endQuote + 1; }
            }
            else
            {
                var comma = span[pos..].IndexOf(',');
                if (comma < 0) { value = span[pos..].Trim().ToString(); pos = span.Length; }
                else { value = span.Slice(pos, comma).Trim().ToString(); pos += comma + 1; }
            }
            if (name.Length > 0) result[name] = value;
        }
        return result;
    }
}
