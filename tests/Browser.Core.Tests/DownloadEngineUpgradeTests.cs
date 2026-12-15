using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Browser.Core;

namespace Browser.Core.Tests;

public sealed class DownloadEngineUpgradeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sol-dl-upgrade-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void HostLimits_learns_cap_respects_peak_floor_and_decays()
    {
        var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var limits = new HostConnectionLimits(() => now);
        limits.RecordWorking("cdn.example:443", 3);
        Assert.Null(limits.RecordRefused("cdn.example:443", 1)); // une seule observation ne suffit pas
        Assert.Null(limits.GetCap("cdn.example:443"));
        Assert.Equal(3, limits.RecordRefused("cdn.example:443", 1)); // le plancher 3 protège contre un faux plafond à 1
        Assert.Equal(3, limits.GetCap("cdn.example:443"));
        now = now.Add(HostConnectionLimits.Decay);
        Assert.Null(limits.GetCap("cdn.example:443"));
    }

    [Fact]
    public async Task Limiter_throttles_throughput_and_allows_unlimited_at_zero()
    {
        var limiter = new TransferLimiter(0);
        var sw = Stopwatch.StartNew();
        await limiter.WaitAsync(512 << 10, CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds < 200);

        limiter.SetLimit(256 << 10); // 256 Ko/s
        sw.Restart();
        await limiter.WaitAsync(256 << 10, CancellationToken.None);
        await limiter.WaitAsync(128 << 10, CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds >= 350, $"expected throttling delay, got {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task Integrity_parses_server_hashes_and_rejects_html_error_pages()
    {
        var payload = SegmentedTransferTests.Data(64 << 10, seed: 41);
        var file = Path.Combine(_dir, "check.bin");
        await File.WriteAllBytesAsync(file, payload);

        using var shaRes = new HttpResponseMessage(HttpStatusCode.OK);
        shaRes.Headers.TryAddWithoutValidation("Repr-Digest", $"sha-256=:{Convert.ToBase64String(SHA256.HashData(payload))}:");
        var announced = DownloadIntegrity.ReadServerHash(shaRes);
        Assert.NotNull(announced);
        Assert.Equal("SHA-256", announced.Algorithm);
        Assert.Equal(HashCheckStatus.Verified, await DownloadIntegrity.VerifyFileAsync(file, announced, CancellationToken.None));

        var bad = new AnnouncedHash("SHA-256", SHA256.HashData([1, 2, 3]));
        Assert.Equal(HashCheckStatus.Mismatch, await DownloadIntegrity.VerifyFileAsync(file, bad, CancellationToken.None));

        Assert.True(DownloadIntegrity.LooksLikeHtmlError("text/html; charset=utf-8", "archive.zip"));
        Assert.True(DownloadIntegrity.LooksLikeHtmlError("application/octet-stream", "archive.zip", Encoding.ASCII.GetBytes("  <!DOCTYPE html><html>expired</html>")));
        Assert.False(DownloadIntegrity.LooksLikeHtmlError("text/html", "index.html"));
        Assert.False(DownloadIntegrity.LooksLikeHtmlError("application/octet-stream", "archive.zip", [0x50, 0x4B, 0x03, 0x04]));
    }

    [Fact]
    public async Task Sparse_file_toggles_flag_on_windows_ntfs()
    {
        var file = Path.Combine(_dir, "sparse.part");
        await using (var stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var set = SparseFile.TrySetSparse(stream.SafeFileHandle, true);
            stream.SetLength(SparseFile.MinSize);
            if (OperatingSystem.IsWindows() && set)
            {
                Assert.True(SparseFile.IsSparse(file));
                SparseFile.TrySetSparse(stream.SafeFileHandle, false);
                Assert.False(SparseFile.IsSparse(file));
            }
        }
    }

    [Fact]
    public async Task Overlap_resume_works_without_etag_and_restarts_if_remote_bytes_changed()
    {
        var original = SegmentedTransferTests.NonZeroData(10 << 20, seed: 52);
        await using var server = new FlexibleRangeServer(original) { SendValidators = false };
        var path = Path.Combine(_dir, "no-etag.part");
        using var http = SegmentedTransfer.Client();
        var options = new TransferOptions(HostLimits: new HostConnectionLimits(), Limiter: new TransferLimiter(0));

        using (var pause = new CancellationTokenSource())
        {
            server.ArmPause(3 << 20, pause.Cancel);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SegmentedTransfer.RunAsync(http, server.Request, path, (_, _) => { }, pause.Token, null, null, 8, options));
        }
        await server.SettleAsync();
        Assert.True(File.Exists(SegmentedTransfer.PlanPath(path)));

        var beforeResume = server.BytesServed;
        var resumed = await SegmentedTransfer.RunAsync(http, server.Request, path, (_, _) => { }, CancellationToken.None, null, null, 8, options);
        Assert.True(resumed.Parallel);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.True(server.BytesServed - beforeResume < original.Length - (1 << 20));

        // Même scénario mais les octets distants changent sans ETag : le chevauchement détecte la divergence et repart proprement.
        var modified = SegmentedTransferTests.NonZeroData(10 << 20, seed: 99);
        using (var pause = new CancellationTokenSource())
        {
            server.ArmPause(server.BytesServed + (3 << 20), pause.Cancel);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SegmentedTransfer.RunAsync(http, server.Request, path, (_, _) => { }, pause.Token, null, null, 8, options));
        }
        await server.SettleAsync();
        server.Replace(modified);
        await SegmentedTransfer.RunAsync(http, server.Request, path, (_, _) => { }, CancellationToken.None, null, null, 8, options);
        Assert.Equal(modified, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Adapts_to_503_concurrency_cap_and_respects_max_range_size()
    {
        var data = SegmentedTransferTests.Data(12 << 20, seed: 73);
        await using var server = new FlexibleRangeServer(data) { MaxAllowedConcurrent = 2 };
        var path = Path.Combine(_dir, "capped.part");
        using var http = SegmentedTransfer.Client();
        var limits = new HostConnectionLimits();
        var options = new TransferOptions(MaxRangeSize: 2L << 20, HostLimits: limits, Limiter: new TransferLimiter(0));

        var result = await SegmentedTransfer.RunAsync(http, server.Request, path, (_, _) => { }, CancellationToken.None, null, null, 8, options);
        Assert.True(result.Parallel);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.True(server.MaxRequestedSpan <= (2L << 20) + DownloadIntegrity.OverlapBytes);
        Assert.Equal(HashCheckStatus.Verified, result.HashStatus);
    }

    [Fact]
    public async Task FileDownload_restores_paused_transfer_across_restarts()
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 84);
        await using var server = new FlexibleRangeServer(data);
        var target = Path.Combine(_dir, "big.iso");
        var first = new FileDownload(server.Url, target, "https://site.example/dl", "SolTest/1.0", []);
        server.ArmPause(2 << 20, first.Pause);
        first.Start();

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (first.State != "Interrupted" && DateTime.UtcNow < deadline) await Task.Delay(15);
        await server.SettleAsync();
        Assert.True(FileDownload.CanRestore(target));

        var restored = FileDownload.RestorePaused(server.Url, target, first.Referer, first.UserAgent);
        Assert.NotNull(restored);
        Assert.True(restored.Paused);
        Assert.True(restored.CanResume);
        Assert.True(restored.BytesReceived > 0 && restored.TotalBytesToReceive == data.Length);

        restored.Resume();
        deadline = DateTime.UtcNow.AddSeconds(15);
        while (restored.State != "Completed" && DateTime.UtcNow < deadline) await Task.Delay(15);
        Assert.Equal("Completed", restored.State);
        Assert.Equal(data, await File.ReadAllBytesAsync(restored.ResultFilePath));
    }
}

internal sealed class FlexibleRangeServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly ConcurrentDictionary<int, Task> _inflight = new();
    private byte[] _data;
    private int _active, _seq;
    private long _pauseAt = long.MaxValue;
    private Action? _onPause;
    private TaskCompletionSource? _pauseHold;
    public bool SendValidators { get; set; } = true;
    public int MaxAllowedConcurrent { get; set; } = int.MaxValue;
    public long BytesServed, MaxRequestedSpan;
    public string Url { get; }

    public FlexibleRangeServer(byte[] data)
    {
        _data = data;
        for (var attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://localhost:{port}/");
            try { listener.Start(); _listener = listener; Url = $"http://localhost:{port}/archive.bin"; break; }
            catch (HttpListenerException) when (attempt < 15) { listener.Close(); }
        }
        _ = Task.Run(Loop);
    }

    public HttpRequestMessage Request() => new(HttpMethod.Get, Url);
    public void Replace(byte[] next) => _data = next;

    public void ArmPause(long bytesTarget, Action trigger)
    {
        _pauseHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _onPause = trigger;
        Volatile.Write(ref _pauseAt, bytesTarget);
    }

    public async Task SettleAsync()
    {
        Volatile.Write(ref _pauseAt, long.MaxValue);
        _pauseHold?.TrySetResult();
        var pending = _inflight.Values.ToArray();
        if (pending.Length > 0) await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private async Task Loop()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            var id = Interlocked.Increment(ref _seq);
            var task = Task.Run(() => Serve(ctx));
            _inflight[id] = task;
            _ = task.ContinueWith(_ => _inflight.TryRemove(KeyValuePair.Create(id, task)), TaskScheduler.Default);
        }
    }

    private async Task Serve(HttpListenerContext ctx)
    {
        var now = Interlocked.Increment(ref _active);
        var res = ctx.Response;
        try
        {
            if (now > MaxAllowedConcurrent) { res.StatusCode = 503; res.Close(); return; }
            var data = _data;
            long from = 0, to = data.Length - 1;
            var range = ctx.Request.Headers["Range"];
            if (range is not null)
            {
                var spec = range["bytes=".Length..].Split('-');
                from = long.Parse(spec[0]);
                if (spec[1].Length > 0) to = Math.Min(long.Parse(spec[1]), data.Length - 1);
                var span = to - from + 1;
                lock (this) MaxRequestedSpan = Math.Max(MaxRequestedSpan, span);
                res.StatusCode = 206;
                res.Headers["Content-Range"] = $"bytes {from}-{to}/{data.Length}";
            }
            if (SendValidators)
            {
                res.Headers["ETag"] = "\"v1\"";
                res.Headers["Repr-Digest"] = $"sha-256=:{Convert.ToBase64String(SHA256.HashData(data))}:";
            }
            res.Headers["Accept-Ranges"] = "bytes";
            res.ContentType = "application/octet-stream";
            res.ContentLength64 = to - from + 1;
            for (var off = from; off <= to; off += 64 << 10)
            {
                var count = (int)Math.Min(64 << 10, to - off + 1);
                await res.OutputStream.WriteAsync(data.AsMemory((int)off, count));
                if (MaxAllowedConcurrent < int.MaxValue) await Task.Delay(5);
                if (Interlocked.Add(ref BytesServed, count) >= Volatile.Read(ref _pauseAt))
                {
                    Interlocked.Exchange<Action?>(ref _onPause, null)?.Invoke();
                    if (_pauseHold is { } hold) await hold.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    res.Abort();
                    return;
                }
            }
            res.Close();
        }
        catch { try { res.Abort(); } catch { } }
        finally { Interlocked.Decrement(ref _active); }
    }

    public async ValueTask DisposeAsync()
    {
        _pauseHold?.TrySetResult();
        _listener.Stop();
        _listener.Close();
        await SettleAsync();
    }
}
