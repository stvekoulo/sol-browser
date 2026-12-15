using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Browser.Core;

public enum HlsDownloadOutcome { Completed, UnsupportedFallback, Protected, AuthFailed }

public sealed record HlsResult(HlsDownloadOutcome Outcome, string? VideoPath, string? AudioPath);

/// <summary>
/// Téléchargeur natif multi-connexions pour flux HLS VOD (.m3u8) : résout le master, récupère les segments en
/// parallèle avec déchiffrement AES-128 en mémoire, conserve chaque segment sur disque pour une pause/reprise
/// instantanée, puis assemble la ou les pistes pour FFmpeg.
/// </summary>
public static class HlsStreamDownload
{
    public const int MaxParallelSegments = 8;
    private static readonly TimeSpan SegmentTimeout = TimeSpan.FromSeconds(25);

    public static async Task<HlsResult> RunAsync(string manifestUrl, string referer, int targetHeight, bool audioOnly,
        string workDir, IReadOnlyList<VideoCookie> cookies, Action<long, long> progress, CancellationToken ct,
        HostConnectionLimits? hostLimits = null, TransferLimiter? limiter = null, string? userAgent = null)
    {
        hostLimits ??= HostConnectionLimits.Default;
        limiter ??= TransferLimiter.Global;
        using var http = SegmentedTransfer.Client(VideoCookie.Container(cookies));
        var (status, manifestText) = await FetchTextAsync(http, manifestUrl, referer, userAgent, ct);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new(HlsDownloadOutcome.AuthFailed, null, null);
        if (manifestText is null) return new(HlsDownloadOutcome.UnsupportedFallback, null, null);

        string videoPlaylistUrl = manifestUrl;
        string? videoPlaylistText = manifestText;
        string? audioPlaylistUrl = null;

        if (HlsPlaylistParser.IsMaster(manifestText))
        {
            var master = HlsPlaylistParser.ParseMaster(manifestUrl, manifestText);
            var (variant, audioTrack) = HlsPlaylistParser.PickVariant(master, targetHeight);
            if (variant is null) return new(HlsDownloadOutcome.UnsupportedFallback, null, null);
            videoPlaylistUrl = variant.Url;
            audioPlaylistUrl = audioTrack?.Url;
            videoPlaylistText = null;
        }

        if (audioOnly && audioPlaylistUrl is not null)
        {
            var audioRes = await DownloadTrackAsync(http, audioPlaylistUrl, null, referer, userAgent, workDir, "audio", progress, hostLimits, limiter, ct);
            return audioRes.Outcome == HlsDownloadOutcome.Completed
                ? new(HlsDownloadOutcome.Completed, audioRes.Path, null)
                : new(audioRes.Outcome, null, null);
        }

        var counts = new long[2];
        var totals = new long[2];
        void Report(int idx, long done, long total)
        {
            Interlocked.Exchange(ref counts[idx], done);
            Interlocked.Exchange(ref totals[idx], total);
            progress(Interlocked.Read(ref counts[0]) + Interlocked.Read(ref counts[1]),
                Interlocked.Read(ref totals[0]) + Interlocked.Read(ref totals[1]));
        }

        var videoTask = DownloadTrackAsync(http, videoPlaylistUrl, videoPlaylistText, referer, userAgent, workDir, "video", (d, t) => Report(0, d, t), hostLimits, limiter, ct);
        if (audioPlaylistUrl is null)
        {
            var video = await videoTask;
            return video.Outcome == HlsDownloadOutcome.Completed ? new(HlsDownloadOutcome.Completed, video.Path, null) : new(video.Outcome, null, null);
        }
        var audioTask = DownloadTrackAsync(http, audioPlaylistUrl, null, referer, userAgent, workDir, "audio", (d, t) => Report(1, d, t), hostLimits, limiter, ct);
        var results = await Task.WhenAll(videoTask, audioTask);
        if (results[0].Outcome != HlsDownloadOutcome.Completed) return new(results[0].Outcome, null, null);
        if (results[1].Outcome != HlsDownloadOutcome.Completed) return new(results[1].Outcome, null, null);
        return new(HlsDownloadOutcome.Completed, results[0].Path, results[1].Path);
    }

    private static async Task<(HlsDownloadOutcome Outcome, string? Path)> DownloadTrackAsync(
        HttpClient http, string playlistUrl, string? preloadedText, string referer, string? userAgent, string workDir, string trackName,
        Action<long, long> progress, HostConnectionLimits hostLimits, TransferLimiter limiter, CancellationToken ct)
    {
        if (preloadedText is null)
        {
            var (status, fetched) = await FetchTextAsync(http, playlistUrl, referer, userAgent, ct);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (HlsDownloadOutcome.AuthFailed, null);
            if (fetched is null) return (HlsDownloadOutcome.UnsupportedFallback, null);
            preloadedText = fetched;
        }
        var (parseStatus, playlist) = HlsPlaylistParser.ParseMedia(playlistUrl, preloadedText);
        if (parseStatus == HlsParseStatus.Protected) return (HlsDownloadOutcome.Protected, null);
        if (parseStatus != HlsParseStatus.Ok || playlist is null) return (HlsDownloadOutcome.UnsupportedFallback, null);

        var trackDir = Path.Combine(workDir, trackName);
        Directory.CreateDirectory(trackDir);
        var items = new List<HlsSegment>(playlist.Segments.Length + (playlist.InitMap is null ? 0 : 1));
        if (playlist.InitMap is { } map) items.Add(map);
        items.AddRange(playlist.Segments);

        var hostKey = Uri.TryCreate(items[0].Url, UriKind.Absolute, out var u) ? HostConnectionLimits.KeyOf(u) : "";
        var concurrency = hostLimits.GetCap(hostKey) is { } cap ? Math.Clamp(cap, 1, MaxParallelSegments) : MaxParallelSegments;
        var keys = new ConcurrentDictionary<string, byte[]>();
        var queue = new ConcurrentQueue<(int Index, HlsSegment Segment)>();
        long bytesDone = 0;
        int segmentsDone = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var segFile = SegmentPath(trackDir, i);
            if (File.Exists(segFile) && new FileInfo(segFile).Length is var len && len > 0)
            {
                bytesDone += len;
                segmentsDone++;
            }
            else queue.Enqueue((i, items[i]));
        }

        var reportClock = Stopwatch.StartNew();
        var reportGate = new Lock();
        void Notify(bool force)
        {
            lock (reportGate) { if (!force && reportClock.ElapsedMilliseconds < 120) return; reportClock.Restart(); }
            var done = Interlocked.Read(ref bytesDone);
            var completed = Volatile.Read(ref segmentsDone);
            var estimate = completed > 0 ? (long)((double)done / completed * items.Count) : 0;
            progress(done, Math.Max(done, estimate));
        }
        Notify(true);

        var workers = Math.Min(concurrency, Math.Max(1, queue.Count));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            try
            {
                while (queue.TryDequeue(out var entry))
                {
                    var data = await FetchSegmentAsync(http, entry.Segment, referer, userAgent, keys, hostLimits, hostKey, limiter, linked.Token);
                    var dest = SegmentPath(trackDir, entry.Index);
                    var tmp = dest + ".tmp";
                    await File.WriteAllBytesAsync(tmp, data, CancellationToken.None);
                    File.Move(tmp, dest, overwrite: true);
                    Interlocked.Add(ref bytesDone, data.Length);
                    Interlocked.Increment(ref segmentsDone);
                    Notify(false);
                }
            }
            catch { linked.Cancel(); throw; }
        }, linked.Token)).ToArray();

        try { await Task.WhenAll(tasks); }
        catch (HttpRequestException httpError) when (httpError.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        { return (HlsDownloadOutcome.AuthFailed, null); }

        Notify(true);
        var joinedPath = Path.Combine(workDir, trackName + ".joined.bin");
        var tempJoined = joinedPath + ".tmp";
        await using (var output = new FileStream(tempJoined, FileMode.Create, FileAccess.Write, FileShare.Read, 256 << 10, true))
        {
            for (var i = 0; i < items.Count; i++)
            {
                await using var input = new FileStream(SegmentPath(trackDir, i), FileMode.Open, FileAccess.Read, FileShare.Read, 256 << 10, true);
                await input.CopyToAsync(output, 256 << 10, ct);
            }
        }
        File.Move(tempJoined, joinedPath, overwrite: true);
        try { Directory.Delete(trackDir, recursive: true); } catch (IOException) { }
        return (HlsDownloadOutcome.Completed, joinedPath);
    }

    private static async Task<byte[]> FetchSegmentAsync(HttpClient http, HlsSegment segment, string referer, string? userAgent,
        ConcurrentDictionary<string, byte[]> keys, HostConnectionLimits hostLimits, string hostKey,
        TransferLimiter limiter, CancellationToken ct)
    {
        byte[]? aesKey = null;
        if (segment.Key is { } keyInfo)
            aesKey = keys.TryGetValue(keyInfo.Uri, out var cached) ? cached : await LoadKeyAsync(http, keyInfo.Uri, referer, userAgent, keys, ct);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var req = CreateRequest(segment.Url, referer, userAgent);
                if (segment.ByteRangeOffset is { } off && segment.ByteRangeLength is { } len)
                    req.Headers.Range = new RangeHeaderValue(off, off + len - 1);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(SegmentTimeout);
                using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!res.IsSuccessStatusCode)
                {
                    var code = res.StatusCode;
                    if (HostConnectionLimits.IsConcurrencyRefusal(code)) hostLimits.RecordRefused(hostKey, 1);
                    throw new HttpRequestException($"HTTP {(int)code}", null, code);
                }
                var bytes = await res.Content.ReadAsByteArrayAsync(timeout.Token);
                if (bytes.Length == 0) throw new IOException("Empty HLS segment");
                await limiter.WaitAsync(bytes.Length, ct);
                return aesKey is null ? bytes : DecryptAes128(bytes, aesKey, segment.Key!.ExplicitIv ?? HlsPlaylistParser.SequenceIv(segment.Sequence));
            }
            catch (HttpRequestException httpError) when (httpError.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { throw; }
            catch (Exception error) when ((error is HttpRequestException or IOException or OperationCanceledException) && !ct.IsCancellationRequested && attempt < 4)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), ct);
            }
        }
    }

    private static async Task<byte[]> LoadKeyAsync(HttpClient http, string keyUri, string referer, string? userAgent,
        ConcurrentDictionary<string, byte[]> cache, CancellationToken ct)
    {
        using var req = CreateRequest(keyUri, referer, userAgent);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(SegmentTimeout);
        using var res = await http.SendAsync(req, timeout.Token);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Key HTTP {(int)res.StatusCode}", null, res.StatusCode);
        var key = await res.Content.ReadAsByteArrayAsync(timeout.Token);
        if (key.Length != 16) throw new InvalidDataException("Invalid AES-128 key length");
        cache[keyUri] = key;
        return key;
    }

    internal static byte[] DecryptAes128(byte[] cipher, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
    }

    private static async Task<(HttpStatusCode Status, string? Text)> FetchTextAsync(HttpClient http, string url, string referer, string? userAgent, CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(url, referer, userAgent);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(SegmentTimeout);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!res.IsSuccessStatusCode) return (res.StatusCode, null);
            var bytes = await res.Content.ReadAsByteArrayAsync(timeout.Token);
            if (bytes.Length > HlsPlaylistParser.MaxManifestBytes) return (res.StatusCode, null);
            return (res.StatusCode, System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (Exception error) when ((error is HttpRequestException or IOException or OperationCanceledException) && !ct.IsCancellationRequested)
        { return (0, null); }
    }

    private static HttpRequestMessage CreateRequest(string url, string referer, string? userAgent)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (Uri.TryCreate(referer, UriKind.Absolute, out var from) && from.Scheme is "http" or "https") req.Headers.Referrer = from;
        if (VideoSources.OriginOf(referer) is { } origin) req.Headers.TryAddWithoutValidation("Origin", origin);
        if (!string.IsNullOrWhiteSpace(userAgent)) req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        return req;
    }

    private static string SegmentPath(string trackDir, int index) => Path.Combine(trackDir, $"seg-{index:D6}.bin");
}
