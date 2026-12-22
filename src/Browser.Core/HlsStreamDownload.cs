using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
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
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(25);

    public static async Task<HlsResult> RunAsync(string manifestUrl, string referer, int targetHeight, bool audioOnly,
        string workDir, IReadOnlyList<VideoCookie> cookies, Action<long, long> progress, CancellationToken ct,
        HostConnectionLimits? hostLimits = null, TransferLimiter? limiter = null, string? userAgent = null, TimeSpan? idleTimeout = null)
    {
        hostLimits ??= HostConnectionLimits.Default;
        limiter ??= TransferLimiter.Global;
        var idle = idleTimeout ?? IdleTimeout;
        using var http = SegmentedTransfer.Client(VideoCookie.Container(cookies));
        var (status, manifestText) = await FetchTextAsync(http, manifestUrl, referer, userAgent, idle, ct);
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
            var audioRes = await DownloadTrackAsync(http, audioPlaylistUrl, null, referer, userAgent, workDir, "audio", progress, hostLimits, limiter, idle, ct);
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

        // Une piste en échec arrête l'autre : inutile de finir l'audio d'une vidéo perdue.
        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var videoTask = DownloadTrackAsync(http, videoPlaylistUrl, videoPlaylistText, referer, userAgent, workDir, "video", (d, t) => Report(0, d, t), hostLimits, limiter, idle, either.Token);
        if (audioPlaylistUrl is null)
        {
            var video = await videoTask;
            return video.Outcome == HlsDownloadOutcome.Completed ? new(HlsDownloadOutcome.Completed, video.Path, null) : new(video.Outcome, null, null);
        }
        var audioTask = DownloadTrackAsync(http, audioPlaylistUrl, null, referer, userAgent, workDir, "audio", (d, t) => Report(1, d, t), hostLimits, limiter, idle, either.Token);
        var tracks = new[] { videoTask, audioTask };
        await foreach (var ended in Task.WhenEach(tracks))
            if (!ended.IsCompletedSuccessfully || ended.Result.Outcome != HlsDownloadOutcome.Completed) either.Cancel();
        ct.ThrowIfCancellationRequested();
        if (tracks.FirstOrDefault(t => t.IsFaulted) is { } lost) await lost;
        if (tracks.FirstOrDefault(t => t.IsCompletedSuccessfully && t.Result.Outcome != HlsDownloadOutcome.Completed) is { } refused)
            return new(refused.Result.Outcome, null, null);
        var results = await Task.WhenAll(tracks);
        return new(HlsDownloadOutcome.Completed, results[0].Path, results[1].Path);
    }

    private static async Task<(HlsDownloadOutcome Outcome, string? Path)> DownloadTrackAsync(
        HttpClient http, string playlistUrl, string? preloadedText, string referer, string? userAgent, string workDir, string trackName,
        Action<long, long> progress, HostConnectionLimits hostLimits, TransferLimiter limiter, TimeSpan idle, CancellationToken ct)
    {
        if (preloadedText is null)
        {
            var (status, fetched) = await FetchTextAsync(http, playlistUrl, referer, userAgent, idle, ct);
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
        var fetcher = new HlsSegmentFetcher(http, referer, userAgent, hostLimits, hostKey, limiter, idle);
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
        var working = 0;
        async Task WorkAsync()
        {
            Interlocked.Increment(ref working);
            try
            {
                while (queue.TryDequeue(out var entry))
                {
                    byte[] data;
                    try { data = await fetcher.FetchAsync(entry.Segment, () => Volatile.Read(ref working) > 1, linked.Token); }
                    catch (HttpRequestException refused) when (HostConnectionLimits.IsConcurrencyRefusal(refused.StatusCode) && Volatile.Read(ref working) > 1)
                    { queue.Enqueue(entry); return; }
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
            finally { Interlocked.Decrement(ref working); }
        }

        try
        {
            await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(WorkAsync, linked.Token)));
            await WorkAsync(); // segments rendus par des connexions refusées, s'il en reste
        }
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

    private static async Task<(HttpStatusCode Status, string? Text)> FetchTextAsync(HttpClient http, string url, string referer, string? userAgent, TimeSpan idle, CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(url, referer, userAgent);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(idle);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!res.IsSuccessStatusCode) return (res.StatusCode, null);
            await res.Content.LoadIntoBufferAsync(HlsPlaylistParser.MaxManifestBytes, timeout.Token);
            return (res.StatusCode, System.Text.Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync(timeout.Token)));
        }
        catch (Exception error) when ((error is HttpRequestException or IOException or OperationCanceledException) && !ct.IsCancellationRequested)
        { return (0, null); }
    }

    internal static HttpRequestMessage CreateRequest(string url, string referer, string? userAgent)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (Uri.TryCreate(referer, UriKind.Absolute, out var from) && from.Scheme is "http" or "https") req.Headers.Referrer = from;
        if (VideoSources.OriginOf(referer) is { } origin) req.Headers.TryAddWithoutValidation("Origin", origin);
        if (!string.IsNullOrWhiteSpace(userAgent)) req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        return req;
    }

    private static string SegmentPath(string trackDir, int index) => Path.Combine(trackDir, $"seg-{index:D6}.bin");
}
