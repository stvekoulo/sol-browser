using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Browser.Core;

/// <summary>
/// Récupère les segments et les clés d'une piste HLS : délai d'inactivité (et non de durée totale), plages vérifiées,
/// nouvelles tentatives et respect du nombre de connexions que le serveur accepte.
/// </summary>
internal sealed class HlsSegmentFetcher(HttpClient http, string referer, string? userAgent, HostConnectionLimits hostLimits,
    string hostKey, TransferLimiter limiter, TimeSpan idleTimeout)
{
    private const int MaxAttempts = 4;
    private readonly ConcurrentDictionary<string, byte[]> _keys = new();
    private int _receiving;

    public async Task<byte[]> FetchAsync(HlsSegment segment, Func<bool> othersWorking, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var bytes = await DownloadAsync(segment.Url, segment.ByteRangeOffset, segment.ByteRangeLength, ct);
                if (segment.Key is not { } key) return bytes;
                if (!_keys.TryGetValue(key.Uri, out var secret))
                {
                    secret = await DownloadAsync(key.Uri, null, null, ct);
                    if (secret.Length != 16) throw new InvalidDataException("Invalid AES-128 key length");
                    _keys[key.Uri] = secret;
                }
                return HlsStreamDownload.DecryptAes128(bytes, secret, key.ExplicitIv ?? HlsPlaylistParser.SequenceIv(segment.Sequence));
            }
            catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { throw; }
            // Trop de connexions pour ce serveur : celle-ci laisse la place aux autres, son segment sera repris.
            catch (HttpRequestException error) when (HostConnectionLimits.IsConcurrencyRefusal(error.StatusCode) && othersWorking()) { throw; }
            catch (Exception error) when (error is HttpRequestException or IOException or TimeoutException && attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(400 * attempt), ct);
            }
            catch (TimeoutException error) { throw new IOException("HLS server stopped answering", error); }
        }
    }

    private async Task<byte[]> DownloadAsync(string url, long? offset, long? length, CancellationToken ct)
    {
        using var request = HlsStreamDownload.CreateRequest(url, referer, userAgent);
        var ranged = offset is not null && length is not null;
        if (ranged) request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);
        using var response = await SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            if (HostConnectionLimits.IsConcurrencyRefusal(response.StatusCode) && Volatile.Read(ref _receiving) is var others and > 0)
                hostLimits.RecordRefused(hostKey, others);
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
        }
        // Un serveur qui ignore la plage envoie le fichier entier : l'autre moteur prend le relais.
        if (ranged && !(response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == offset)
            && !(offset == 0 && response.Content.Headers.ContentLength == length))
            throw new InvalidDataException("HLS byte range refused");
        hostLimits.RecordWorking(hostKey, Interlocked.Increment(ref _receiving));
        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            using var body = new MemoryStream();
            var buffer = new byte[64 << 10];
            while (await SegmentedTransfer.ReadWithTimeoutAsync(input, buffer, idleTimeout, ct) is var read and > 0)
            {
                await limiter.WaitAsync(read, ct);
                body.Write(buffer, 0, read);
            }
            if (body.Length == 0 || (ranged && body.Length != length)) throw new IOException("Incomplete HLS segment");
            return body.ToArray();
        }
        finally { Interlocked.Decrement(ref _receiving); }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(idleTimeout);
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timer.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("No HLS answer"); }
    }
}
