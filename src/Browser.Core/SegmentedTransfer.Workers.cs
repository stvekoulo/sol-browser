using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;

namespace Browser.Core;

public static partial class SegmentedTransfer
{
    private sealed class WorkerRetiredException : Exception;

    // Une connexion qui a livré au moins cela a servi : ses coupures ne comptent plus comme des échecs d'affilée.
    private const long ProgressBytes = 64 << 10;

    private static async Task SuperviseAsync(SegmentPlan plan, string path, SafeFileHandle handle, ConcurrentDictionary<int, CancellationTokenSource> workerCancels,
        TransferOptions options, CancellationToken ct)
    {
        var stallSeconds = (options.StallTimeout ?? DefaultStallTimeout).TotalSeconds;
        var readSeconds = (options.ReadTimeout ?? DefaultReadTimeout).TotalSeconds;
        var saveEvery = options.SaveInterval ?? DefaultSaveInterval;
        var lastSave = Stopwatch.GetTimestamp();
        var lastSavedDone = plan.Done;
        var lastShed = 0L;
        var saving = Task.CompletedTask;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { await saving; return; }
            var now = Stopwatch.GetTimestamp();
            int cancelOwner = 0;
            string? toSave = null;
            lock (plan)
            {
                if (saving.IsCompleted && plan.Done > lastSavedDone && Stopwatch.GetElapsedTime(lastSave, now) >= saveEvery)
                {
                    toSave = plan.ToJson();
                    lastSavedDone = plan.Done;
                    lastSave = now;
                }
                if (plan.FindStalled(now, stallSeconds, readSeconds) is { } stalled)
                    cancelOwner = stalled.OwnerId;
                else if ((lastShed == 0 || Stopwatch.GetElapsedTime(lastShed, now).TotalSeconds >= 4)
                    && plan.FindSlow(now, minAgeSeconds: 3, slowRatio: 4, minRemainingSeconds: 4) is { } slow)
                {
                    cancelOwner = slow.OwnerId;
                    lastShed = now;
                }
            }
            if (cancelOwner != 0 && workerCancels.TryGetValue(cancelOwner, out var victim))
                try { victim.Cancel(); } catch (ObjectDisposedException) { }
            // Les octets d'abord, le plan ensuite : après une coupure de courant il ne promet rien d'absent du disque.
            if (toSave is not null) saving = Task.Run(() =>
            {
                try { RandomAccess.FlushToDisk(handle); SegmentPlan.WriteAtomic(PlanPath(path), toSave); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            });
        }
        await saving;
    }

    private static async Task RunWorkerAsync(int workerId, Segment? segment, HttpResponseMessage? response,
        HttpClient http, Func<HttpRequestMessage> request, SegmentPlan plan, SafeFileHandle handle,
        ConcurrentDictionary<int, CancellationTokenSource> workerCancels, HostConnectionLimits hostLimits,
        string hostKey, TransferLimiter limiter, TransferOptions options, Action<long> wrote,
        Action<int> connectionDelta, CancellationTokenSource linked)
    {
        var rented = ArrayPool<byte>.Shared.Rent(Buffer);
        connectionDelta(1);
        try
        {
            while (segment is not null)
            {
                var current = response; response = null;
                try
                {
                    await FetchSegmentAsync(workerId, http, request, plan, segment, current, rented, handle,
                        workerCancels, hostLimits, hostKey, limiter, options, wrote, linked.Token);
                }
                catch (WorkerRetiredException)
                {
                    lock (plan) plan.Release(segment, Stopwatch.GetTimestamp());
                    return;
                }
                var now = Stopwatch.GetTimestamp();
                lock (plan)
                {
                    plan.Release(segment, now);
                    if (hostLimits.GetCap(hostKey) is { } cap && plan.ActiveReceivingCount >= cap) return;
                    segment = plan.Next(MinSteal, workerId, now, SplitGraceSeconds);
                }
            }
        }
        catch { linked.Cancel(); throw; }
        finally
        {
            workerCancels.TryRemove(workerId, out _);
            response?.Dispose();
            ArrayPool<byte>.Shared.Return(rented);
            connectionDelta(-1);
        }
    }

    private static async Task FetchSegmentAsync(int workerId, HttpClient http, Func<HttpRequestMessage> request, SegmentPlan plan,
        Segment segment, HttpResponseMessage? response, byte[] buffer, SafeFileHandle handle,
        ConcurrentDictionary<int, CancellationTokenSource> workerCancels, HostConnectionLimits hostLimits,
        string hostKey, TransferLimiter limiter, TransferOptions options, Action<long> wrote, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var startedAt = segment.Position;
            int Failures() => segment.Position - startedAt >= ProgressBytes ? 1 : attempt;
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            workerCancels[workerId] = attemptCts;
            var token = attemptCts.Token;
            try
            {
                long from, to, requestEnd;
                int overlap = 0;
                lock (plan)
                {
                    from = segment.Position; to = segment.End;
                    if (from > to) return;
                    if (response is null && options.VerifyOverlap && from > segment.Start)
                        overlap = DownloadIntegrity.OverlapLength(segment.Start, from);
                    requestEnd = options.MaxRangeSize > 0 ? Math.Min(to, from - overlap + options.MaxRangeSize - 1) : to;
                }
                byte[]? expectedOverlap = overlap > 0
                    ? await DownloadIntegrity.ReadDiskOverlapAsync(handle, from, overlap, token) : null;

                if (response is null)
                {
                    var next = request();
                    next.Headers.Range = new RangeHeaderValue(from - overlap, requestEnd);
                    if (plan.Validator is { } validator) next.Headers.TryAddWithoutValidation("If-Range", validator);
                    response = await SendAsync(http, next, token);
                    var mime = response.Content.Headers.ContentType?.MediaType ?? "";
                    // Page de connexion ou d'erreur à la place du fichier : la session a expiré, le fichier n'a pas changé.
                    if (DownloadIntegrity.LooksLikeHtmlError(mime, options.ExpectedFileName)
                        || (response.StatusCode != HttpStatusCode.PartialContent && DownloadIntegrity.LooksLikeJsonError(mime, options.ExpectedFileName)))
                        throw new HttpRequestException("Page returned instead of the file", null, HttpStatusCode.Unauthorized);
                    if (response.StatusCode != HttpStatusCode.PartialContent
                        || response.Content.Headers.ContentRange is not { From: var f, Length: var l }
                        || f != from - overlap || l != plan.Total)
                        throw new InvalidDataException("Range refused or file changed");
                }

                var responseEnd = response.Content.Headers.ContentRange?.To ?? requestEnd;
                using (response)
                {
                    await using var input = await response.Content.ReadAsStreamAsync(token);
                    if (expectedOverlap is not null)
                        await DownloadIntegrity.VerifyStreamOverlapAsync(input, expectedOverlap, token);
                    while (true)
                    {
                        lock (plan) if (segment.Remaining == 0) return;
                        var read = await input.ReadAsync(buffer.AsMemory(0, Buffer), token);
                        if (read == 0) break;
                        await limiter.WaitAsync(read, token);
                        (long Offset, int Count) slot;
                        int receiving;
                        lock (plan)
                        {
                            slot = SegmentPlan.Reserve(segment, read);
                            segment.Unwritten = slot.Count;
                            plan.NoteBytes(segment, slot.Count, Stopwatch.GetTimestamp());
                            receiving = plan.ActiveReceivingCount;
                        }
                        hostLimits.RecordWorking(hostKey, receiving);
                        if (slot.Count > 0)
                        {
                            try { await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, slot.Count), slot.Offset, CancellationToken.None); }
                            catch { lock (plan) { segment.Position = slot.Offset; segment.Unwritten = 0; } throw; }
                            lock (plan) segment.Unwritten = 0;
                            wrote(slot.Count);
                        }
                        if (slot.Count < read) return;
                    }
                }
                response = null;
                lock (plan)
                {
                    if (segment.Remaining == 0) return;
                    if (segment.Position > responseEnd) { attempt = 0; continue; }
                }
                throw new IOException("Connection closed early");
            }
            catch (HttpRequestException httpError) when (HostConnectionLimits.IsConcurrencyRefusal(httpError.StatusCode) && !ct.IsCancellationRequested)
            {
                response?.Dispose(); response = null;
                int othersReceiving;
                lock (plan) othersReceiving = plan.Segments.Count(s => s.Taken && s.OwnerId != workerId && s.Receiving && s.Remaining > 0);
                if (othersReceiving > 0)
                {
                    hostLimits.RecordRefused(hostKey, othersReceiving);
                    throw new WorkerRetiredException();
                }
                attempt = Failures();
                if (attempt >= 5) throw;
                var wait = httpError.Data["RetryAfter"] is TimeSpan retryAfter && retryAfter > TimeSpan.Zero && retryAfter <= TimeSpan.FromSeconds(15)
                    ? retryAfter : TimeSpan.FromMilliseconds(500 * attempt);
                await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && attemptCts.IsCancellationRequested)
            {
                // Le superviseur a détecté un blocage ou une connexion trop lente : reconnexion immédiate sur ce segment.
                response?.Dispose(); response = null;
                attempt = Failures();
                if (attempt >= 8) throw new IOException("Connection stalled repeatedly");
            }
            catch (Exception e) when ((e is HttpRequestException or IOException or TimeoutException) && e is not InvalidDataException and not HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } && Failures() < 5 && !ct.IsCancellationRequested)
            {
                response?.Dispose(); response = null;
                attempt = Failures();
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), ct);
            }
            catch
            {
                response?.Dispose(); response = null;
                throw;
            }
        }
    }

    internal static async Task<int> ReadWithTimeoutAsync(Stream input, Memory<byte> destination, TimeSpan timeout, CancellationToken ct)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(timeout);
        try { return await input.ReadAsync(destination, timer.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("Read timed out"); }
    }

    private static async Task<TransferResult> SingleAsync(HttpClient http, Func<HttpRequestMessage> request, HttpResponseMessage response,
        string path, Action<long, long> progress, string mediaType, Func<string, bool>? accept, TransferLimiter limiter,
        AnnouncedHash? serverHash, TransferOptions options, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.PartialContent
            && response.Content.Headers.ContentRange is { To: var end, Length: var full } && end < full - 1)
        {
            response.Dispose();
            var plain = request();
            plain.Headers.Range = null;
            response = await SendAsync(http, plain, ct);
            mediaType = response.Content.Headers.ContentType?.MediaType ?? mediaType;
            if ((accept is not null && !accept(mediaType)) || DownloadIntegrity.LooksLikeHtmlError(mediaType, options.ExpectedFileName))
            { response.Dispose(); throw new InvalidDataException("Unexpected content"); }
            serverHash ??= options.VerifyServerHash ? DownloadIntegrity.ReadServerHash(response) : null;
        }
        using (response)
        {
            var rented = ArrayPool<byte>.Shared.Rent(Buffer);
            var readTimeout = options.ReadTimeout ?? DefaultReadTimeout;
            try
            {
                var total = response.Content.Headers.ContentRange?.Length ?? response.Content.Headers.ContentLength ?? 0;
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, true);
                long received = 0; var clock = Stopwatch.StartNew(); var firstChunk = true;
                progress(0, total);
                while (await ReadWithTimeoutAsync(input, rented.AsMemory(0, Buffer), readTimeout, ct) is var read && read > 0)
                {
                    if (firstChunk)
                    {
                        firstChunk = false;
                        if (DownloadIntegrity.LooksLikeHtmlError(mediaType, options.ExpectedFileName, rented.AsSpan(0, read)))
                            throw new InvalidDataException("HTML error page received");
                    }
                    await limiter.WaitAsync(read, ct);
                    await output.WriteAsync(rented.AsMemory(0, read), ct); received += read;
                    if (clock.ElapsedMilliseconds >= 120) { progress(received, total); clock.Restart(); }
                }
                if (total > 0 && received != total) throw new InvalidDataException("Truncated transfer");
                progress(received, total);
                var hashStatus = options.VerifyServerHash && serverHash is not null
                    ? await DownloadIntegrity.VerifyFileAsync(path, serverHash, ct) : HashCheckStatus.None;
                return new TransferResult(received, mediaType, false, hashStatus);
            }
            finally { ArrayPool<byte>.Shared.Return(rented); }
        }
    }
}
