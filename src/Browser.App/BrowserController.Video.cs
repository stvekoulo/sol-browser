using System.Runtime.InteropServices;
using System.Text.Json;
using Browser.Core;

namespace Browser.App;

public sealed partial class BrowserController
{
    private (string Id, string Url)? _videoPicker;
    private readonly List<IBackgroundDownload> _videoJobs = [];
    private bool _startingVideo;
    private CancellationTokenSource? _videoProbeCancel;
    private (string SourceId, int[] Heights)? _videoQualities;

    private void OpenVideos(string id, string? selectedMedia = null)
    {
        if (!_settings.VideoDownloads || _pages.CoreOf(id) is not { } core) return;
        var picked = selectedMedia is not null ? _pages.UseSelectedVideo(id, core, selectedMedia) : null;
        if (_pages.VideosOf(id).Count == 0) return;
        HidePopup();
        _videoProbeCancel?.Cancel(); _videoProbeCancel = null; _videoQualities = null;
        _videoPicker = (id, core.Source);
        var title = _tabs.Tabs.FirstOrDefault(t => t.Id == id)?.Title ?? "Vidéo";
        var protectedMedia = _pages.VideoProtected(id);
        // Depuis l'éventail sur un fichier vidéo précis : ouverture instantanée prête au téléchargement, sans choisir dans toute la page.
        if (picked is { Kind: "file" } && !protectedMedia)
        {
            _videoQualities = (picked.Id, [0]);
            _popup.ShowCentered(520, JsonSerializer.Serialize(new
            {
                popup = "videos", id, audioAvailable = VideoEngine.AudioSupported, title, protectedMedia = false,
                phase = "ready", sourceId = picked.Id, qualities = new[] { 0 }, preferred = _settings.VideoQuality, selected = 0,
                items = Array.Empty<object>(),
            }));
            return;
        }
        var specificEmbed = picked is { Kind: "page" } && !string.Equals(picked.Url, core.Source, StringComparison.Ordinal);
        if (PublishVideoCatalog(id, true)) return;
        var ordered = _pages.VideosOf(id).OrderBy(s => s.Kind == "page" ? 0 : s.Kind == "hls" || s.Kind == "dash" ? 1 : 2).ToList();
        _popup.ShowCentered(520, JsonSerializer.Serialize(new
        {
            popup = "videos", id, audioAvailable = VideoEngine.AudioSupported, title,
            protectedMedia, phase = "", sourceId = "", qualities = Array.Empty<int>(), preferred = _settings.VideoQuality, selected = 0,
            items = ordered.Select(s => new { id = s.Id, label = s.Label, kind = s.Kind, host = new Uri(s.Url).Host }),
        }));
        if (selectedMedia is not null && !protectedMedia)
        {
            var autoTarget = specificEmbed ? picked : ordered.FirstOrDefault(s => s.Kind is "hls" or "dash") ?? picked ?? ordered.FirstOrDefault();
            if (autoTarget is not null) _ = InspectVideoAsync(id, autoTarget.Id);
        }
    }

    private async Task InspectVideoAsync(string id, string sourceId)
    {
        if (_videoPicker is not { } picker || picker.Id != id || _pages.CoreOf(id)?.Source != picker.Url || _pages.VideoProtected(id)
            || _pages.VideosOf(id).FirstOrDefault(s => s.Id == sourceId) is not { } source) return;
        _videoProbeCancel?.Cancel();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        _videoProbeCancel = cancel; _videoQualities = null;
        var title = _tabs.Tabs.FirstOrDefault(t => t.Id == id)?.Title ?? "Vidéo";
        void Publish(string phase, int[]? heights = null)
        {
            if (_closingWindow || _videoProbeCancel != cancel || _videoPicker != picker || !_popup.IsOpen || _pages.CoreOf(id)?.Source != picker.Url) return;
            _popup.Post(JsonSerializer.Serialize(new { popup = "videos", id, audioAvailable = VideoEngine.AudioSupported, title, phase, sourceId, protectedMedia = _pages.VideoProtected(id),
                items = Array.Empty<object>(), qualities = heights ?? [], preferred = _settings.VideoQuality,
                selected = VideoQualitySelection.Pick(heights ?? [], _settings.VideoQuality) }));
        }
        try
        {
            Publish("inspect");
            var cookies = await _pages.VideoCookiesAsync(id, source.Url, source.Referer);
            var userAgent = _pages.CoreOf(id)?.Settings.UserAgent;
            var heights = await Task.Run(() => VideoProbe.InspectAsync(source.Url, source.Referer ?? picker.Url, Path.Combine(AppPaths.BaseDir, "tools", "video"), cookies,
                phase => _window.DispatcherQueue.TryEnqueue(() => Publish(phase)), cancel.Token, userAgent));
            if (_videoProbeCancel != cancel || _pages.CoreOf(id)?.Source != picker.Url) return;
            _videoQualities = (sourceId, heights.Length == 0 ? [0] : heights);
            Publish("ready", _videoQualities.Value.Heights);
        }
        catch (OperationCanceledException) { Publish("failed"); }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Net.Http.HttpRequestException or JsonException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Publish("failed"); }
        finally { if (_videoProbeCancel == cancel) _videoProbeCancel = null; }
    }

    private async Task DownloadVideoAsync(string id, string sourceId, int height, string? output = null)
    {
        if (!VideoAudioFormat.IsValid(output) || VideoAudioFormat.IsAudio(output) && !VideoEngine.AudioSupported || _startingVideo || !_settings.VideoDownloads || _videoPicker is not { } picker || picker.Id != id
            || _pages.CoreOf(id) is not { } core || core.Source != picker.Url || _pages.VideoProtected(id)
            || _videoQualities is not { } qualities || qualities.SourceId != sourceId || !qualities.Heights.Contains(height)) return;
        var audioOnly = VideoAudioFormat.IsAudio(output);
        var variants = _pages.VideoVariantsOf(id);
        var variant = sourceId == "catalog" ? (audioOnly
            ? variants.OrderByDescending(v => v.AudioUrl is not null).ThenByDescending(v => v.Height).FirstOrDefault()
            : variants.FirstOrDefault(v => v.Height == height)) : null;
        var source = _pages.VideosOf(id).FirstOrDefault(s => s.Id == sourceId);
        if (variant is null && source is null) return;
        // Player audio candidates are not ranked in the live catalogue; let the resolver choose ba/b.
        var resolveAudio = audioOnly && variant?.FormatId is not null;
        var url = resolveAudio ? picker.Url : variant is { NeedsResolver: false } ? variant.Url : variant is not null ? picker.Url : source!.Url;
        _startingVideo = true;
        try
        {
            var cookies = (await _pages.VideoCookiesAsync(id, url)).ToList();
            if (variant?.AudioUrl is { } audio) cookies.AddRange(await _pages.VideoCookiesAsync(id, audio));
            if (_closingWindow || _videoPicker != picker || core.Source != picker.Url || _pages.VideoProtected(id)) return;
            var folder = Environment.GetEnvironmentVariable("NAVIGATEUR_TEST_DOWNLOAD_DIR");
            if (string.IsNullOrEmpty(folder)) folder = core.Profile.DefaultDownloadFolderPath;
            var title = _tabs.Tabs.FirstOrDefault(t => t.Id == id)?.Title ?? "Video";
            var direct = !resolveAudio && (variant is { Kind: "file", NeedsResolver: false } || (variant is null && source is { Kind: "file" }));
            var isHls = variant?.Kind == "hls" || source?.Kind == "hls";
            var referer = source?.Referer ?? _pages.VideosOf(id).FirstOrDefault(s => s.Url == url)?.Referer ?? picker.Url;
            var userAgent = core.Settings.UserAgent;
            cookies.AddRange(await _pages.VideoCookiesAsync(id, url, referer));
            if (_closingWindow || _videoPicker != picker || core.Source != picker.Url || _pages.VideoProtected(id)) return;
            var job = new VideoDownload(url, referer, title, folder, Path.Combine(AppPaths.BaseDir, "tools", "video"), cookies.DistinctBy(c => (c.Domain,c.Path,c.Name)).ToArray(), height,
                direct, direct ? variant?.AudioUrl : null, output: output, fallbackPage: picker.Url, userAgent: userAgent, isHls: isHls);
            HidePopup(); _videoPicker = null;
            AddVideoDownload(id, job); DownloadsChanged(throttle: false);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { Notice(T("Téléchargement vidéo", "Video download"), T("Impossible de démarrer le téléchargement. Réessayez sur cette page.", "Unable to start the download. Try again on this page.")); }
        finally { _startingVideo = false; }
    }
}
