using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Browser.Core;

namespace Browser.Core.Tests;

public sealed class HlsAndYouTubeUpgradeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sol-hls-upgrade-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void YouTubePolicy_distinguishes_signed_in_refusal_from_private_video()
    {
        Assert.True(YouTubeRetryPolicy.IsYouTube("https://www.youtube.com/watch?v=abc"));
        Assert.True(YouTubeRetryPolicy.IsYouTube("https://youtu.be/abc"));
        Assert.False(YouTubeRetryPolicy.IsYouTube("https://vimeo.com/123"));
        Assert.True(YouTubeRetryPolicy.IsGoogleVideo("https://rr1---sn.googlevideo.com/videoplayback?itag=137"));

        Assert.True(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", true, "ERROR: Sign in to confirm you're not a bot"));
        Assert.True(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", true, "ERROR: unable to download video data: HTTP Error 403: Forbidden"));
        Assert.True(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", true, "WARNING: PO Token required"));
        Assert.False(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", false, "ERROR: HTTP Error 403"));
        Assert.False(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", true, "ERROR: Private video. Sign in if you've been granted access"));
        Assert.False(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://www.youtube.com/watch?v=abc", true, "ERROR: Join this channel to get access to members-only content"));
        Assert.False(YouTubeRetryPolicy.ShouldRetryWithoutCookies("https://vimeo.com/123", true, "ERROR: HTTP Error 403"));
    }

    [Fact]
    public void HlsParser_handles_master_audio_groups_byteranges_aes128_live_and_drm()
    {
        const string masterText = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud",NAME="English",LANGUAGE="en",DEFAULT=YES,URI="audio_en.m3u8"
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aud",NAME="Français",LANGUAGE="fr",URI="audio_fr.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=1200000,RESOLUTION=1280x720,AUDIO="aud"
            720.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=4500000,RESOLUTION=1920x1080,AUDIO="aud"
            1080.m3u8
            """;
        var master = HlsPlaylistParser.ParseMaster("https://cdn.example/live/master.m3u8", masterText);
        Assert.Equal(2, master.Variants.Length);
        Assert.Equal(2, master.AudioTracks.Length);
        var (variant, audio) = HlsPlaylistParser.PickVariant(master, 720);
        Assert.Equal("https://cdn.example/live/720.m3u8", variant?.Url);
        Assert.Equal("https://cdn.example/live/audio_en.m3u8", audio?.Url);

        const string mediaText = """
            #EXTM3U
            #EXT-X-MEDIA-SEQUENCE:10
            #EXT-X-MAP:URI="init.mp4",BYTERANGE="512@0"
            #EXT-X-KEY:METHOD=AES-128,URI="key.bin",IV=0x0102030405060708090a0b0c0d0e0f10
            #EXTINF:2.0,
            #EXT-X-BYTERANGE:1000@512
            media.m4s
            #EXTINF:2.0,
            #EXT-X-BYTERANGE:2000
            media.m4s
            #EXT-X-ENDLIST
            """;
        var (status, media) = HlsPlaylistParser.ParseMedia("https://cdn.example/live/720.m3u8", mediaText);
        Assert.Equal(HlsParseStatus.Ok, status);
        Assert.NotNull(media);
        Assert.Equal("https://cdn.example/live/init.mp4", media.InitMap?.Url);
        Assert.Equal(2, media.Segments.Length);
        Assert.Equal(10, media.Segments[0].Sequence);
        Assert.Equal((512L, 1000L), (media.Segments[0].ByteRangeOffset, media.Segments[0].ByteRangeLength));
        Assert.Equal((1512L, 2000L), (media.Segments[1].ByteRangeOffset, media.Segments[1].ByteRangeLength));
        Assert.Equal("https://cdn.example/live/key.bin", media.Segments[0].Key?.Uri);

        Assert.Equal(HlsParseStatus.Live, HlsPlaylistParser.ParseMedia("https://cdn.example/a.m3u8", "#EXTM3U\n#EXTINF:2,\nseg.ts\n").Status);
        Assert.Equal(HlsParseStatus.Protected, HlsPlaylistParser.ParseMedia("https://cdn.example/a.m3u8", "#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"k\"\n#EXTINF:2,\nseg.ts\n#EXT-X-ENDLIST\n").Status);
    }

    [Fact]
    public async Task HlsStreamDownload_decrypts_aes128_resumes_cached_segments_and_joins_video_and_audio()
    {
        var key = RandomNumberGenerator.GetBytes(16);
        var videoPlain = Enumerable.Range(0, 6).Select(i => SegmentedTransferTests.Data(48 << 10, seed: 100 + i)).ToArray();
        var audioPlain = Enumerable.Range(0, 4).Select(i => SegmentedTransferTests.Data(24 << 10, seed: 200 + i)).ToArray();
        var hits = new ConcurrentDictionary<string, int>();

        static byte[] Encrypt(byte[] plain, byte[] k, byte[] iv)
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = k;
            aes.IV = iv;
            using var enc = aes.CreateEncryptor();
            return enc.TransformFinalBlock(plain, 0, plain.Length);
        }

        var routes = new Dictionary<string, (string Mime, byte[] Body)>
        {
            ["/master.m3u8"] = ("application/vnd.apple.mpegurl", Encoding.UTF8.GetBytes(
                "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",DEFAULT=YES,URI=\"audio.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=2000000,RESOLUTION=1280x720,AUDIO=\"a\"\n720.m3u8\n")),
            ["/720.m3u8"] = ("application/vnd.apple.mpegurl", Encoding.UTF8.GetBytes(
                "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:5\n#EXT-X-KEY:METHOD=AES-128,URI=\"key.bin\"\n"
                + string.Join("\n", Enumerable.Range(0, videoPlain.Length).Select(i => $"#EXTINF:1.0,\nv{i}.ts")) + "\n#EXT-X-ENDLIST\n")),
            ["/audio.m3u8"] = ("application/vnd.apple.mpegurl", Encoding.UTF8.GetBytes(
                "#EXTM3U\n" + string.Join("\n", Enumerable.Range(0, audioPlain.Length).Select(i => $"#EXTINF:1.0,\na{i}.aac")) + "\n#EXT-X-ENDLIST\n")),
            ["/key.bin"] = ("application/octet-stream", key),
        };
        for (var i = 0; i < videoPlain.Length; i++)
            routes[$"/v{i}.ts"] = ("video/mp2t", Encrypt(videoPlain[i], key, HlsPlaylistParser.SequenceIv(5 + i)));
        for (var i = 0; i < audioPlain.Length; i++)
            routes[$"/a{i}.aac"] = ("audio/aac", audioPlain[i]);

        using var listener = StartListener(out var origin);
        var serve = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var path = ctx.Request.Url!.AbsolutePath;
                        hits.AddOrUpdate(path, 1, (_, n) => n + 1);
                        if (!(ctx.Request.Headers["Cookie"] ?? "").Contains("hls_ok=1")) { ctx.Response.StatusCode = 403; ctx.Response.Close(); return; }
                        if (!routes.TryGetValue(path, out var entry)) { ctx.Response.StatusCode = 404; ctx.Response.Close(); return; }
                        ctx.Response.ContentType = entry.Mime;
                        ctx.Response.ContentLength64 = entry.Body.Length;
                        await ctx.Response.OutputStream.WriteAsync(entry.Body);
                        ctx.Response.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                });
            }
        });

        try
        {
            var work = Path.Combine(_dir, "work");
            // Pré-peupler le segment 0 comme après une pause : il doit être réutilisé sans requête réseau.
            Directory.CreateDirectory(Path.Combine(work, "video"));
            await File.WriteAllBytesAsync(Path.Combine(work, "video", "seg-000000.bin"), videoPlain[0]);

            var cookies = new VideoCookie[] { new("localhost", "/", false, 0, "hls_ok", "1") };
            var result = await HlsStreamDownload.RunAsync(origin + "/master.m3u8", origin + "/watch", 720, audioOnly: false,
                work, cookies, (_, _) => { }, CancellationToken.None, new HostConnectionLimits(), new TransferLimiter(0));

            Assert.Equal(HlsDownloadOutcome.Completed, result.Outcome);
            Assert.NotNull(result.VideoPath);
            Assert.NotNull(result.AudioPath);
            Assert.Equal(videoPlain.SelectMany(b => b).ToArray(), await File.ReadAllBytesAsync(result.VideoPath));
            Assert.Equal(audioPlain.SelectMany(b => b).ToArray(), await File.ReadAllBytesAsync(result.AudioPath));
            Assert.False(hits.ContainsKey("/v0.ts"), "cached segment 0 should not be downloaded again");

            // Sans cookie -> AuthFailed.
            var denied = await HlsStreamDownload.RunAsync(origin + "/master.m3u8", origin + "/watch", 720, false,
                Path.Combine(_dir, "denied"), [], (_, _) => { }, CancellationToken.None, new HostConnectionLimits(), new TransferLimiter(0));
            Assert.Equal(HlsDownloadOutcome.AuthFailed, denied.Outcome);
        }
        finally
        {
            listener.Stop();
            listener.Close();
            await serve;
        }
    }

    private static HttpListener StartListener(out string origin)
    {
        for (var attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://localhost:{port}/");
            try { listener.Start(); origin = $"http://localhost:{port}"; return listener; }
            catch (HttpListenerException) when (attempt < 15) { listener.Close(); }
        }
    }
}
