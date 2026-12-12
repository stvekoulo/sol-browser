using System.Net.Http;

namespace Browser.Core;

public sealed partial class VideoDownload
{
    private bool CanResolveAgain(Exception error) => _fallbackPage is { } page && page != _url && VideoSources.IsHttp(page)
        && error is HttpRequestException or HttpIOException or InvalidDataException;

    private async Task DownloadDirectAsync(CancellationToken ct)
    {
        if (VideoAudioFormat.IsAudio(_output)) { await DownloadDirectAudioAsync(ct); return; }
        Directory.CreateDirectory(_directory);
        var stem = Path.Combine(_directory, VideoSources.FileStem(_title) + " [" + _key + "]");
        var video = stem + ".video.part";
        var audio = stem + ".audio.part";
        Phase = "download"; BytesReceived = 0; TotalBytesToReceive = 0; Changed?.Invoke();
        var counts = new long[2]; var totals = new long[2];
        void Progress(int index, long bytes, long total)
        {
            Interlocked.Exchange(ref counts[index], bytes); Interlocked.Exchange(ref totals[index], total);
            BytesReceived = Interlocked.Read(ref counts[0]) + Interlocked.Read(ref counts[1]);
            TotalBytesToReceive = Interlocked.Read(ref totals[0]) + Interlocked.Read(ref totals[1]);
            Changed?.Invoke();
        }
        // Le transfert démarre tout de suite et les pistes restent réutilisables après une pause pendant la conversion.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        async Task Transfer(string source, string path, int index)
        {
            try
            {
                if (TryReuseCompletedTrack(path, out var savedLength))
                {
                    Progress(index, savedLength, savedLength);
                    return;
                }
                await TransferAsync(source, path, (bytes, total) => Progress(index, bytes, total), linked.Token);
                var finalLength = new FileInfo(path).Length;
                Progress(index, finalLength, finalLength);
                await File.WriteAllTextAsync(path + ".done", $"{finalLength}", CancellationToken.None);
            }
            catch { linked.Cancel(); throw; }
        }
        var videoTask = Transfer(_url, video, 0);
        if (_audioUrl is null) await videoTask;
        else await Task.WhenAll(videoTask, Transfer(_audioUrl, audio, 1));
        try { await SaveMp4Async(video, _audioUrl is null ? null : audio, null, ct); }
        catch (InvalidDataException)
        {
            RemovePartialFiles();
            throw;
        }
        DeleteVideoTemporaryFile(video + ".done");
        if (_audioUrl is not null) DeleteVideoTemporaryFile(audio + ".done");
        CompleteOutput();
    }

    private static bool TryReuseCompletedTrack(string path, out long length)
    {
        length = 0;
        if (!File.Exists(path) || !File.Exists(path + ".done")) return false;
        try
        {
            if (long.TryParse(File.ReadAllText(path + ".done"), out var expected) && expected > 0
                && new FileInfo(path).Length == expected)
            {
                length = expected; return true;
            }
        }
        catch (IOException) { }
        return false;
    }

    // Plusieurs connexions par piste, comme IDM : les serveurs vidéo limitent souvent le débit de chacune.
    private async Task TransferAsync(string source, string path, Action<long, long> progress, CancellationToken ct)
    {
        using var http = SegmentedTransfer.Client(VideoCookie.Container(_cookies));
        HttpRequestMessage Request()
        {
            var r = new HttpRequestMessage(HttpMethod.Get, source);
            if (Uri.TryCreate(_referer, UriKind.Absolute, out var from) && from.Scheme is "http" or "https") r.Headers.Referrer = from;
            return r;
        }
        var result = await SegmentedTransfer.RunAsync(http, Request, path, progress, ct,
            accept: mime => !(mime.Contains("html") || mime.Contains("json") || mime.Contains("xml")),
            parts: _audioUrl is null ? SegmentedTransfer.Connections : SegmentedTransfer.Connections / 2);
        if (result.Bytes == 0) throw new InvalidDataException("Empty media");
    }
}
