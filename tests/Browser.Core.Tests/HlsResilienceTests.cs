using System.Net;
using System.Security.Cryptography;
using Browser.Core;

public sealed class HlsResilienceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sol-hls-resilience-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);
    private const string Mime = "application/vnd.apple.mpegurl";

    private Task<HlsResult> RunAsync(ScriptedServer server, double idleSeconds = 5, HostConnectionLimits? limits = null) =>
        HlsStreamDownload.RunAsync(server.Origin + "/a.m3u8", server.Origin, 0, false, Path.Combine(_dir, "work"), [], (_, _) => { },
            CancellationToken.None, limits ?? new HostConnectionLimits(), new TransferLimiter(), idleTimeout: TimeSpan.FromSeconds(idleSeconds));

    private static string Playlist(string body) => "#EXTM3U\n" + body + "\n#EXT-X-ENDLIST\n";
    private static string Segments(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i => $"#EXTINF:1,\n{i}.ts"));

    [Fact]
    public async Task Slow_segment_completes_as_long_as_bytes_keep_coming()
    {
        var data = SegmentedTransferTests.Data(8 * 1024);
        await using var server = new ScriptedServer(async c =>
        {
            if (c.Request.Url!.AbsolutePath == "/a.m3u8") { await ScriptedServer.SendText(c, Playlist(Segments(1)), Mime); return; }
            c.Response.ContentLength64 = data.Length;
            for (var i = 0; i < 8; i++)
            {
                await c.Response.OutputStream.WriteAsync(data.AsMemory(i * 1024, 1024));
                await c.Response.OutputStream.FlushAsync();
                await Task.Delay(300);
            }
        });
        var result = await RunAsync(server, idleSeconds: 1.2);
        Assert.Equal(HlsDownloadOutcome.Completed, result.Outcome);
        Assert.Equal(data, await File.ReadAllBytesAsync(result.VideoPath!));
    }

    [Fact]
    public async Task Silent_segment_is_an_error_not_a_cancellation()
    {
        await using var server = new ScriptedServer(c => c.Request.Url!.AbsolutePath == "/a.m3u8"
            ? ScriptedServer.SendText(c, Playlist(Segments(1)), Mime) : Task.Delay(2000));
        // Une annulation arrêterait la vidéo sans essayer l'autre moteur.
        await Assert.ThrowsAnyAsync<IOException>(() => RunAsync(server, idleSeconds: 0.2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Byte_range_answer_must_be_the_requested_range(bool truncated)
    {
        var data = SegmentedTransferTests.Data(8000);
        await using var server = new ScriptedServer(async c =>
        {
            if (c.Request.Url!.AbsolutePath == "/a.m3u8") { await ScriptedServer.SendText(c, Playlist("#EXTINF:1,\n#EXT-X-BYTERANGE:1000@2000\nall.ts"), Mime); return; }
            if (!truncated) { await c.Response.OutputStream.WriteAsync(data); return; }
            c.Response.StatusCode = 206;
            c.Response.Headers["Content-Range"] = "bytes 2000-2499/8000";
            await c.Response.OutputStream.WriteAsync(data.AsMemory(2000, 500));
        });
        await Assert.ThrowsAnyAsync<SystemException>(() => RunAsync(server));
    }

    [Fact]
    public async Task Server_accepting_few_connections_still_delivers_every_segment()
    {
        var active = 0;
        await using var server = new ScriptedServer(async c =>
        {
            if (c.Request.Url!.AbsolutePath == "/a.m3u8") { await ScriptedServer.SendText(c, Playlist(Segments(24)), Mime); return; }
            try
            {
                if (Interlocked.Increment(ref active) > 2) { c.Response.StatusCode = 429; return; }
                await Task.Delay(120);
                await c.Response.OutputStream.WriteAsync(new byte[] { byte.Parse(Path.GetFileNameWithoutExtension(c.Request.Url.AbsolutePath)) });
            }
            finally { Interlocked.Decrement(ref active); }
        });
        var limits = new HostConnectionLimits();
        var result = await RunAsync(server, limits: limits);
        Assert.Equal(HlsDownloadOutcome.Completed, result.Outcome);
        Assert.Equal(Enumerable.Range(0, 24).Select(i => (byte)i), await File.ReadAllBytesAsync(result.VideoPath!));
    }

    [Fact]
    public async Task Key_refused_once_is_asked_again()
    {
        var (key, plain, keyHits) = (RandomNumberGenerator.GetBytes(16), SegmentedTransferTests.Data(500), 0);
        using var aes = Aes.Create();
        aes.Key = key;
        var cipher = aes.EncryptCbc(plain, HlsPlaylistParser.SequenceIv(0));
        await using var server = new ScriptedServer(async c =>
        {
            switch (c.Request.Url!.AbsolutePath)
            {
                case "/a.m3u8": await ScriptedServer.SendText(c, Playlist("#EXT-X-KEY:METHOD=AES-128,URI=\"k\"\n" + Segments(1)), Mime); break;
                case "/k" when Interlocked.Increment(ref keyHits) == 1: c.Response.StatusCode = 502; break;
                case "/k": await c.Response.OutputStream.WriteAsync(key); break;
                default: await c.Response.OutputStream.WriteAsync(cipher); break;
            }
        });
        var result = await RunAsync(server);
        Assert.Equal(plain, await File.ReadAllBytesAsync(result.VideoPath!));
    }

    [Fact]
    public async Task Endless_manifest_is_abandoned_instead_of_filling_memory()
    {
        long sent = 0;
        await using var server = new ScriptedServer(async c =>
        {
            c.Response.SendChunked = true;
            var block = new byte[256 << 10];
            while (sent < 64 << 20) { await c.Response.OutputStream.WriteAsync(block); Interlocked.Add(ref sent, block.Length); }
        });
        Assert.Equal(HlsDownloadOutcome.UnsupportedFallback, (await RunAsync(server)).Outcome);
        Assert.True(Interlocked.Read(ref sent) < 32 << 20, $"{sent} bytes read");
    }

    [Fact]
    public void Init_segment_follows_its_key_and_a_second_one_goes_to_the_other_engine()
    {
        static (HlsParseStatus Status, HlsMediaPlaylist? Playlist) Parse(string body) => HlsPlaylistParser.ParseMedia("https://cdn.example/a.m3u8", Playlist(body));
        const string key = "#EXT-X-KEY:METHOD=AES-128,URI=\"k\",IV=0x01\n", map = "#EXT-X-MAP:URI=\"i.mp4\"\n", part = "#EXTINF:1,\ns.m4s\n";
        Assert.Equal("https://cdn.example/k", Parse(key + map + part).Playlist!.InitMap!.Key?.Uri);
        Assert.Null(Parse(map + key + part).Playlist!.InitMap!.Key);
        Assert.Equal(HlsParseStatus.Ok, Parse(map + part + map + part).Status);
        Assert.Equal(HlsParseStatus.Invalid, Parse(map + part + "#EXT-X-MAP:URI=\"other.mp4\"\n" + part).Status);
    }
}
