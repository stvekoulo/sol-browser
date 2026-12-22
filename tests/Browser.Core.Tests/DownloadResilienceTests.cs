using System.Net;
using System.Net.Http.Headers;
using Browser.Core;

public sealed class DownloadResilienceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sol-resilience-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("text/html", "<html>login</html>")]
    [InlineData("application/json", "{\"error\":\"login\"}")]
    public async Task Login_answer_on_resume_keeps_the_received_data(string mime, string body)
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 31);
        await using var server = new ScriptedServer(c => ScriptedServer.SendFile(c, data));
        var job = await PausedAsync(server, data, "archive.zip");
        var kept = job.BytesReceived;

        server.Reply = c => ScriptedServer.SendText(c, body, mime);
        job.Resume();
        await WaitAsync(() => job.State == "Interrupted" && !job.Paused);
        Assert.Equal("auth", job.Phase);
        Assert.True(job.CanResume);
        Assert.True(File.Exists(Path.Combine(_dir, "archive.zip.part")));

        server.Reply = c => ScriptedServer.SendFile(c, data);
        job.Resume();
        await WaitAsync(() => job.State == "Completed");
        Assert.Equal(data, await File.ReadAllBytesAsync(job.ResultFilePath));
        Assert.True(kept > 0);
    }

    [Fact]
    public async Task Resume_uses_the_current_session_cookies()
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 32);
        await using var server = new ScriptedServer(c => ScriptedServer.SendFile(c, data));
        await PausedAsync(server, data, "private.bin");
        server.Reply = c => (c.Request.Headers["Cookie"] ?? "").Contains("session=fresh")
            ? ScriptedServer.SendFile(c, data) : ScriptedServer.SendText(c, "<html>login</html>");

        var restored = FileDownload.RestorePaused(server.Origin + "/f", Path.Combine(_dir, "private.bin"), null, "")!;
        restored.CookieSource = () => Task.FromResult<IReadOnlyList<VideoCookie>?>([new("localhost", "/", false, 0, "session", "fresh")]);
        restored.Resume();
        await WaitAsync(() => restored.State != "InProgress" && !restored.Paused);
        Assert.Equal("Completed", restored.State);
        Assert.Equal(data, await File.ReadAllBytesAsync(restored.ResultFilePath));
    }

    [Fact]
    public async Task Changed_file_keeps_old_data_until_the_new_copy_really_starts()
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 33);
        await using var server = new ScriptedServer(c => ScriptedServer.SendFile(c, data));
        var job = await PausedAsync(server, data, "changed.bin");

        // Les plages répondent « fichier changé », puis la relance complète échoue : rien ne doit être perdu.
        server.Reply = c => c.Request.Headers["If-Range"] is not null
            ? ScriptedServer.SendFile(c, data, etag: "\"v2\"") : ScriptedServer.SendText(c, "down", "text/plain", 500);
        job.Resume();
        await WaitAsync(() => job.State == "Interrupted" && !job.Paused);
        Assert.True(job.CanResume);
        Assert.True(File.Exists(Path.Combine(_dir, "changed.bin.part")));
    }

    [Fact]
    public async Task Repeated_drops_do_not_fail_a_transfer_that_keeps_progressing()
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 34);
        await using var server = new ScriptedServer(c => ScriptedServer.SendFile(c, data, cutAfter: 256 << 10));
        var path = Path.Combine(_dir, "drops.part");
        using var http = SegmentedTransfer.Client();
        await SegmentedTransfer.RunAsync(http, () => new(HttpMethod.Get, server.Origin + "/f"), path, (_, _) => { }, CancellationToken.None,
            null, null, 4, new TransferOptions(HostLimits: new HostConnectionLimits(), Limiter: new TransferLimiter()));
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Connection_retiring_while_the_last_one_finishes_leaves_no_hole()
    {
        var data = SegmentedTransferTests.NonZeroData(8 << 20, seed: 35);
        using var handler = new RetireRace(data);
        using var http = new HttpClient(handler);
        var path = Path.Combine(_dir, "race.part");
        await SegmentedTransfer.RunAsync(http, () => new(HttpMethod.Get, "http://race.test/f"), path, (_, _) => { }, CancellationToken.None,
            null, handler.Connections, 2, new TransferOptions(HostLimits: new HostConnectionLimits(handler.Clock), Limiter: new TransferLimiter()));
        Assert.True(handler.Raced);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public void Saved_plan_never_counts_bytes_still_being_written()
    {
        var plan = SegmentPlan.Split(100, 1, null);
        var segment = plan.Next(10)!;
        SegmentPlan.Reserve(segment, 40);
        segment.Unwritten = 15;
        Assert.Equal(25, SegmentPlan.FromJson(plan.ToJson())!.Done);
    }

    [Fact]
    public async Task Wrong_server_hash_is_reported_on_the_finished_file()
    {
        await using var server = new ScriptedServer(async c =>
        {
            c.Response.Headers["Content-MD5"] = Convert.ToBase64String(new byte[16]);
            await ScriptedServer.SendFile(c, SegmentedTransferTests.Data(4096));
        });
        var job = new FileDownload(server.Origin + "/f", Path.Combine(_dir, "hash.bin"), null, "", []);
        job.Start();
        await WaitAsync(() => job.State != "InProgress");
        Assert.Equal("Completed", job.State);
        Assert.Equal("hashMismatch", job.Phase);
    }

    [Fact]
    public void Hash_of_something_else_than_the_whole_file_is_ignored()
    {
        var md5 = new byte[16];
        using var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([1]) };
        partial.Content.Headers.ContentMD5 = md5;
        partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 0, 10);
        Assert.Null(DownloadIntegrity.ReadServerHash(partial));
        partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 9, 10);
        Assert.NotNull(DownloadIntegrity.ReadServerHash(partial));

        using var gunzipped = new HttpResponseMessage { Content = new ByteArrayContent([1]) };
        gunzipped.Headers.Add("x-goog-hash", "md5=" + Convert.ToBase64String(md5));
        Assert.NotNull(DownloadIntegrity.ReadServerHash(gunzipped));
        gunzipped.Headers.Add("x-goog-stored-content-encoding", "identity");
        Assert.NotNull(DownloadIntegrity.ReadServerHash(gunzipped));
        gunzipped.Headers.Remove("x-goog-stored-content-encoding");
        gunzipped.Headers.Add("x-goog-stored-content-encoding", "gzip");
        Assert.Null(DownloadIntegrity.ReadServerHash(gunzipped));
    }

    [Fact]
    public async Task Cancelled_video_leaves_no_partial_file_once_stopped()
    {
        var stalled = new TaskCompletionSource();
        await using var server = new ScriptedServer(async c =>
        {
            c.Response.ContentType = "video/mp4"; c.Response.ContentLength64 = 1 << 20;
            await c.Response.OutputStream.WriteAsync(new byte[64 << 10]); await c.Response.OutputStream.FlushAsync();
            await stalled.Task;
        });
        var job = new VideoDownload(server.Origin + "/v.mp4", server.Origin, "video", _dir, _dir, [], direct: true);
        job.Start();
        await WaitAsync(() => Directory.GetFiles(_dir, "*.part").Length > 0);
        job.Cancel();
        job.WaitStopped(TimeSpan.FromSeconds(5));
        Assert.Empty(Directory.GetFiles(_dir));
        stalled.SetResult();
    }

    [Fact]
    public void Cookies_left_by_a_crash_are_deleted_but_not_those_in_use()
    {
        var (old, current, other) = (Path.Combine(_dir, "cookies-a.txt"), Path.Combine(_dir, "cookies-b.txt"), Path.Combine(_dir, "yt-dlp.json"));
        foreach (var file in new[] { old, current, other }) File.WriteAllText(file, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddHours(-1));
        VideoCookie.DeleteStaleJars(_dir);
        VideoCookie.DeleteStaleJars(Path.Combine(_dir, "missing"));
        Assert.Equal([current, other], Directory.GetFiles(_dir).Order());
    }

    private async Task<FileDownload> PausedAsync(ScriptedServer server, byte[] data, string name)
    {
        var job = new FileDownload(server.Origin + "/f", Path.Combine(_dir, name), null, "", []);
        var reply = server.Reply;
        server.Reply = c => ScriptedServer.SendFile(c, data, paceMs: 40); // le temps de mettre en pause
        void PauseOnce() { if (job.BytesReceived >= 512 << 10) job.Pause(); }
        job.Changed += PauseOnce;
        job.Start();
        await WaitAsync(() => job.State == "Interrupted");
        job.Changed -= PauseOnce;
        Assert.True(job.CanResume);
        server.Reply = reply;
        return job;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(15, timeout.Token);
    }

    /// <summary>La connexion 2 est refusée (429) pendant que la 1 reçoit ; la 1 se termine avant que la 2 rende sa plage.</summary>
    private sealed class RetireRace(byte[] data) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _firstWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _firstLeft = new();
        private int _requests, _armed;
        public bool Raced { get; private set; }

        public void Connections(int active) { if (Volatile.Read(ref _armed) == 2 && active == 1) _firstLeft.Set(); }

        // HostConnectionLimits lit l'heure entre la décision de se retirer et la restitution de la plage.
        public DateTime Clock()
        {
            if (Interlocked.CompareExchange(ref _armed, 2, 1) == 1)
            {
                _go.TrySetResult();
                Raced = _firstLeft.Wait(TimeSpan.FromSeconds(10));
            }
            return DateTime.UtcNow;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var range = request.Headers.Range!.Ranges.First();
            var (number, from, to) = (Interlocked.Increment(ref _requests), range.From!.Value, range.To ?? data.Length - 1);
            if (number == 2)
            {
                await _firstWaiting.Task.WaitAsync(ct);
                Volatile.Write(ref _armed, 1);
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            }
            var body = new MemoryStream(data, (int)from, (int)(to - from + 1));
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            { Content = new StreamContent(number == 1 ? new Held(body, _firstWaiting, _go.Task) : body) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
            response.Content.Headers.ContentType = new("application/octet-stream");
            return response;
        }

        private sealed class Held(Stream inner, TaskCompletionSource waiting, Task go) : Stream
        {
            private int _reads;
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (++_reads == 2) { waiting.TrySetResult(); await go.WaitAsync(ct); }
                return await inner.ReadAsync(buffer, ct);
            }
            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
