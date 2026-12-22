using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;

namespace Browser.Core;

public sealed record TransferResult(long Bytes, string MediaType, bool Parallel, HashCheckStatus HashStatus = HashCheckStatus.None);

public sealed record TransferOptions(
    long MaxRangeSize = 0,
    HostConnectionLimits? HostLimits = null,
    TransferLimiter? Limiter = null,
    TimeSpan? ReadTimeout = null,
    TimeSpan? StallTimeout = null,
    TimeSpan? SaveInterval = null,
    bool VerifyOverlap = true,
    bool VerifyServerHash = true,
    string? ExpectedFileName = null);

/// <summary>
/// Téléchargement multi-connexions inspiré d'IDM et de Mister Download Manager : fichiers clairsemés NTFS, plafond
/// adaptatif par hôte, détection de blocage et de connexions lentes, reprise fiable par chevauchement (même sans ETag),
/// sauvegarde atomique périodique et limiteur de débit.
/// </summary>
public static partial class SegmentedTransfer
{
    public const int Connections = 16;
    public const long MinSplit = 4L << 20;
    private const long InitialRangeSize = 2L << 20;
    private const long MinSteal = 1L << 20;
    private const int Buffer = 256 << 10;
    private const double SplitGraceSeconds = 0.15;
    private static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan DefaultSaveInterval = TimeSpan.FromSeconds(4);

    /// <summary>Client sans décompression (les plages portent sur les octets bruts) et sans HTTP/2 (une connexion par plage).</summary>
    public static HttpClient Client(CookieContainer? cookies = null) => new(new SocketsHttpHandler
    {
        CookieContainer = cookies ?? new CookieContainer(), UseCookies = true, AutomaticDecompression = DecompressionMethods.None,
        MaxConnectionsPerServer = Connections + 2, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), ConnectTimeout = TimeSpan.FromSeconds(20),
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public static string PlanPath(string path) => path + ".sol-plan";

    /// <summary>Le serveur découpe-t-il ce fichier, de cette taille, en plages ? Une requête d'un seul octet.</summary>
    public static async Task<bool> AcceptsRangesAsync(HttpClient http, HttpRequestMessage request, long expectedTotal, CancellationToken ct)
    {
        request.Headers.Range = new RangeHeaderValue(0, 0);
        try
        {
            using var response = await SendAsync(http, request, ct);
            return response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange is { From: 0, Length: { } length }
                && length == expectedTotal && length >= MinSplit;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException) { return false; }
    }

    public static Task<TransferResult> RunAsync(HttpClient http, Func<HttpRequestMessage> request, string path, Action<long, long> progress,
        CancellationToken ct, Func<string, bool>? accept = null, Action<int>? connections = null, int parts = Connections) =>
        RunAsync(http, request, path, progress, ct, accept, connections, parts, null);

    public static async Task<TransferResult> RunAsync(HttpClient http, Func<HttpRequestMessage> request, string path, Action<long, long> progress,
        CancellationToken ct, Func<string, bool>? accept, Action<int>? connections, int parts, TransferOptions? options)
    {
        options ??= new TransferOptions();
        parts = Math.Clamp(parts, 1, Connections);
        var saved = TryLoadSavedPlan(path, options.VerifyOverlap);
        try { return await RunOnceAsync(http, request, path, progress, ct, accept, connections, parts, saved, options); }
        catch (InvalidDataException) when (saved is not null)
        {
            // Le fichier a changé sur le serveur depuis la pause : on repart de zéro. L'ancien partiel n'est remplacé qu'une
            // fois la nouvelle réponse acceptée ; si elle échoue aussi, la reprise reste possible.
            return await RunOnceAsync(http, request, path, progress, ct, accept, connections, parts, null, options);
        }
    }

    private static SegmentPlan? TryLoadSavedPlan(string path, bool verifyOverlap)
    {
        var planPath = PlanPath(path);
        if (!File.Exists(path) || !File.Exists(planPath)) return null;
        try
        {
            var saved = SegmentPlan.FromJson(File.ReadAllText(planPath));
            if (saved is null || new FileInfo(path).Length != saved.Total) return null;
            if (saved.Validator is null && !verifyOverlap) return null;
            return saved;
        }
        catch (IOException) { return null; }
    }

    private static async Task<TransferResult> RunOnceAsync(HttpClient http, Func<HttpRequestMessage> request, string path, Action<long, long> progress,
        CancellationToken ct, Func<string, bool>? accept, Action<int>? connections, int parts, SegmentPlan? plan, TransferOptions options)
    {
        HttpResponseMessage? first = null;
        var resumed = plan is not null;
        var mediaType = "";
        AnnouncedHash? serverHash = null;
        var hostLimits = options.HostLimits ?? HostConnectionLimits.Default;
        var limiter = options.Limiter ?? TransferLimiter.Global;
        var hostKey = "";
        try
        {
            var probeSample = request();
            if (probeSample.RequestUri is { } sampleUri) hostKey = HostConnectionLimits.KeyOf(sampleUri);
            if (hostLimits.GetCap(hostKey) is { } learnedCap) parts = Math.Clamp(learnedCap, 1, parts);

            if (plan is null)
            {
                probeSample.Headers.Range = options.MaxRangeSize > 0 ? new RangeHeaderValue(0, options.MaxRangeSize - 1) : new RangeHeaderValue(0, null);
                first = await SendAsync(http, probeSample, ct);
                mediaType = first.Content.Headers.ContentType?.MediaType ?? "";
                if ((accept is not null && !accept(mediaType)) || DownloadIntegrity.LooksLikeHtmlError(mediaType, options.ExpectedFileName))
                    throw new InvalidDataException("Unexpected content");
                serverHash = options.VerifyServerHash ? DownloadIntegrity.ReadServerHash(first) : null;
                var total = first.Content.Headers.ContentRange?.Length ?? 0;
                if (first.StatusCode != HttpStatusCode.PartialContent || first.Content.Headers.ContentRange?.From != 0 || total < MinSplit)
                {
                    var single = first; first = null;
                    DeletePlanFiles(path);
                    return await SingleAsync(http, request, single, path, progress, mediaType, accept, limiter, serverHash, options, ct);
                }
                parts = Math.Max(1, (int)Math.Min(parts, total / InitialRangeSize));
                plan = SegmentPlan.Split(total, parts, Validator(first));
                DeletePlanFiles(path);
                await using (var create = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                {
                    if (total >= SparseFile.MinSize) SparseFile.TrySetSparse(create.SafeFileHandle, true);
                    create.SetLength(total);
                }
            }
            else
            {
                probeSample.Dispose();
            }

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var supervisorStop = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
            var received = plan.Done;
            var active = 0;
            var clock = Stopwatch.StartNew();
            var gate = new Lock();
            void Report(bool force)
            {
                lock (gate) { if (!force && clock.ElapsedMilliseconds < 120) return; clock.Restart(); }
                progress(Interlocked.Read(ref received), plan.Total);
            }

            using (var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous))
            {
                Report(true);
                var workerCancels = new ConcurrentDictionary<int, CancellationTokenSource>();
                var initial = new List<(int WorkerId, Segment Segment)>();
                var startTicks = Stopwatch.GetTimestamp();
                lock (plan)
                {
                    foreach (var s in plan.Segments) { s.Taken = false; s.OwnerId = 0; }
                    for (var i = 1; i <= parts && plan.Next(MinSteal, i, startTicks, 0) is { } segment; i++)
                        initial.Add((i, segment));
                }
                var supervisor = SuperviseAsync(plan, path, handle, workerCancels, options, supervisorStop.Token);
                Task Work(int id, Segment segment, HttpResponseMessage? response) => RunWorkerAsync(
                    id, segment, response, http, request, plan, handle, workerCancels, hostLimits, hostKey, limiter, options,
                    n => { Interlocked.Add(ref received, n); Report(false); },
                    delta => connections?.Invoke(Interlocked.Add(ref active, delta)),
                    linked);
                var workers = initial.Select((item, idx) => Work(item.WorkerId, item.Segment,
                    idx == 0 && item.Segment.Start == 0 && item.Segment.Position == 0 ? Interlocked.Exchange(ref first, null) : null)).ToList();
                first?.Dispose(); first = null;

                try
                {
                    await Task.WhenAll(workers);
                    // Une connexion refusée par le serveur peut rendre sa plage juste après le départ de la dernière.
                    while (NextLeft() is { } left) { workers.Add(Work(parts + 1, left, null)); await workers[^1]; }
                    Segment? NextLeft() { lock (plan) return plan.Next(MinSteal, parts + 1, Stopwatch.GetTimestamp(), 0); }
                }
                catch
                {
                    supervisorStop.Cancel();
                    await Task.WhenAll(workers.Select(w => w.ContinueWith(_ => { }, TaskScheduler.Default)));
                    await supervisor.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    var cause = workers.Where(w => w.IsFaulted).SelectMany(w => w.Exception!.InnerExceptions)
                        .FirstOrDefault(e => e is not OperationCanceledException);
                    SaveOrCleanPlanOnStop(plan, path, ct.IsCancellationRequested, resumed, cause);
                    ct.ThrowIfCancellationRequested();
                    if (cause is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(cause);
                    throw;
                }
                supervisorStop.Cancel();
                await supervisor.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            DeletePlanFiles(path);
            Report(true);
            var hashStatus = options.VerifyServerHash && serverHash is not null
                ? await DownloadIntegrity.VerifyFileAsync(path, serverHash, ct) : HashCheckStatus.None;
            return new TransferResult(plan.Total, mediaType, true, hashStatus);
        }
        finally { first?.Dispose(); }
    }

    private static void SaveOrCleanPlanOnStop(SegmentPlan plan, string path, bool paused, bool resumed, Exception? cause)
    {
        // Fichier distant changé pendant une reprise : l'ancien plan reste tel quel jusqu'à ce que RunAsync ait relancé la copie.
        if (!paused && resumed && cause is InvalidDataException) return;
        // Conserver le plan en pause ou sur coupure réseau après progression ; effacer si le fichier distant a changé ou 0 octet reçu.
        var keep = paused || (cause is not InvalidDataException && plan.Done > 0);
        if (keep)
        {
            try { lock (plan) plan.SaveAtomic(PlanPath(path)); }
            catch (IOException) { }
        }
        else DeletePlanFiles(path);
    }

    private static void DeletePlanFiles(string path)
    {
        foreach (var file in new[] { PlanPath(path), PlanPath(path) + ".tmp" })
            try { File.Delete(file); } catch (IOException) { }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.AcceptEncoding.Clear();
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var status = response.StatusCode;
            var retryAfter = response.Headers.RetryAfter?.Delta;
            response.Dispose();
            var error = new HttpRequestException($"HTTP {(int)status}", null, status);
            if (retryAfter is { } delta) error.Data["RetryAfter"] = delta;
            throw error;
        }
        return response;
    }

    private static string? Validator(HttpResponseMessage response) =>
        response.Headers.ETag is { IsWeak: false } etag ? etag.ToString()
        : response.Content.Headers.LastModified is { } modified ? modified.ToString("R") : null;
}
