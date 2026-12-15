using System.Diagnostics;
using System.Text.Json;

namespace Browser.Core;

public sealed partial class VideoDownload(string url, string referer, string title, string directory, string toolsRoot,
    IReadOnlyList<VideoCookie> cookies, int height = 0, bool direct = false, string? audioUrl = null, bool adaptQuality = false, string? output = null,
    string? fallbackPage = null, string? userAgent = null, bool isHls = false) : IBackgroundDownload
{
    private readonly object _gate = new();
    private string _url = url;
    private readonly string _referer = referer;
    private readonly string? _fallbackPage = fallbackPage;
    private readonly string? _userAgent = userAgent;
    private readonly bool _isHls = isHls;
    private readonly string _title = title;
    private readonly string _directory = directory;
    private readonly string _toolsRoot = toolsRoot;
    private readonly IReadOnlyList<VideoCookie> _cookies = cookies;
    private readonly int _height = height;
    private bool _direct = direct;
    private readonly string? _audioUrl = audioUrl;
    private bool _adaptQuality = adaptQuality;
    private readonly string? _output = output;
    private readonly string _key = Guid.NewGuid().ToString("N")[..10];
    private CancellationTokenSource? _cancel;
    private Task? _running;
    private bool _resuming;
    private string? _engineOutput;
    private static readonly SemaphoreSlim Slots = new(2, 2);

    public string? RetryUrl => null;
    public event Action? Changed;
    public string State { get; private set; } = "InProgress";
    public string Phase { get; private set; } = "engine.downloader";
    public long BytesReceived { get; private set; }
    public long TotalBytesToReceive { get; private set; }
    public string ResultFilePath { get; private set; } = Path.Combine(directory, VideoSources.FileStem(title) + (VideoAudioFormat.IsAudio(output) ? "." + output : ".mp4"));
    public bool Paused { get; private set; }
    public bool Canceled { get; private set; }
    public bool CanResume => State == "Interrupted" && !Canceled;

    public void Start()
    {
        lock (_gate)
        {
            if (_running is not null || Canceled) return;
            _running = Task.Run(RunAsync);
        }
    }

    public void Pause()
    {
        CancellationTokenSource? cancel;
        lock (_gate)
        {
            if (State != "InProgress" || Canceled) return;
            Paused = true;
            cancel = _cancel;
        }
        try { cancel?.Cancel(); } catch (ObjectDisposedException) { }
    }

    public void Cancel()
    {
        CancellationTokenSource? cancel;
        bool removeNow;
        lock (_gate)
        {
            if (State == "Completed" || Canceled) return;
            Canceled = true;
            Paused = false;
            State = "Interrupted";
            Phase = "canceled";
            cancel = _cancel;
            removeNow = _running is null || _running.IsCompleted;
        }
        try { cancel?.Cancel(); } catch (ObjectDisposedException) { }
        if (removeNow) RemovePartialFiles();
        Changed?.Invoke();
    }

    public async void Resume()
    {
        Task? previous;
        lock (_gate)
        {
            if (!CanResume || _resuming) return;
            _resuming = true;
            previous = _running;
        }
        try
        {
            if (previous is not null) await previous.ConfigureAwait(false);
            lock (_gate)
            {
                if (Canceled || State != "Interrupted") return;
                Paused = false;
                State = "InProgress";
                _running = Task.Run(RunAsync);
            }
        }
        catch { /* RunAsync capture déjà ses exceptions. */ }
        finally { lock (_gate) _resuming = false; }
    }

    private async Task RunAsync()
    {
        using var cancellation = new CancellationTokenSource();
        lock (_gate)
        {
            _cancel = cancellation;
            if (Canceled || Paused) cancellation.Cancel();
        }
        var ct = cancellation.Token;
        var entered = false;
        try
        {
            if (!VideoAudioFormat.IsValid(_output)) throw new ArgumentException("Unsupported output");
            if (VideoAudioFormat.IsAudio(_output) && !VideoEngine.AudioSupported)
            { lock (_gate) { Phase = "audioUnsupported"; State = "Interrupted"; } return; }
            Phase = "queued"; Changed?.Invoke();
            await Slots.WaitAsync(ct); entered = true;
            Phase = "engine.downloader"; Changed?.Invoke();
            if (_direct)
            {
                try { await DownloadDirectAsync(ct); return; }
                catch (Exception error) when (CanResolveAgain(error))
                {
                    ct.ThrowIfCancellationRequested();
                    RemovePartialFiles();
                    _url = _fallbackPage!;
                    _direct = false;
                    _adaptQuality = true;
                    BytesReceived = TotalBytesToReceive = 0;
                    Phase = "engine.downloader";
                    Changed?.Invoke();
                }
            }
            if (!_direct && (_isHls || VideoSources.Kind(_url) == "hls") && await TryDownloadHlsAsync(ct)) return;

            var tools = await VideoEngine.PrepareAsync(_toolsRoot, PublishEnginePhase, ct);
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_directory);
            var (exitCode, failure, retryAnonymous) = await RunExtractorAsync(tools, useCookies: _cookies.Count > 0, ct);
            if (exitCode != 0 && retryAnonymous)
                (exitCode, failure, _) = await RunExtractorAsync(tools, useCookies: false, ct);
            ct.ThrowIfCancellationRequested();
            if (exitCode != 0) { lock (_gate) { Phase = failure; State = "Interrupted"; } }
            else if (_engineOutput is not { } source || !File.Exists(source)) throw new IOException("Missing output");
            else
            {
                if (VideoAudioFormat.IsAudio(_output)) await EncodeAudioAsync(tools.Ffmpeg!, source, ct);
                else await SaveMp4Async(source, null, tools.Ffmpeg, ct);
                CompleteOutput();
            }
        }
        catch (UnsupportedVideoConversionException) { lock (_gate) if (!Canceled) { Paused = false; State = "Interrupted"; Phase = "videoUnsupported"; } }
        catch (MissingAudioException) { lock (_gate) if (State != "Completed") { Paused = false; State = "Interrupted"; Phase = "audioMissing"; } }
        catch (OperationCanceledException) { lock (_gate) if (State != "Completed") { State = "Interrupted"; Phase = Canceled ? "canceled" : Paused ? "paused" : "failed"; } }
        catch (Exception) { lock (_gate) if (State != "Completed") { Paused = false; State = "Interrupted"; Phase = Canceled ? "canceled" : "failed"; } }
        finally
        {
            if (entered) Slots.Release();
            bool cleanup;
            lock (_gate) { _cancel = null; cleanup = Canceled; }
            if (cleanup) RemovePartialFiles();
            Changed?.Invoke();
        }
    }

    private async Task<(int ExitCode, string Failure, bool RetryAnonymous)> RunExtractorAsync(VideoEngine.Tools tools, bool useCookies, CancellationToken ct)
    {
        if (VideoAudioFormat.IsAudio(_output) && tools.Ffmpeg is null) throw new IOException("Missing audio encoder");
        string? jar = null;
        try
        {
            var prefix = VideoSources.FileStem(_title) + " [" + _key + "].source";
            var start = new ProcessStartInfo(tools.Downloader)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8, WorkingDirectory = _directory
            };
            var args = start.ArgumentList;
            foreach (var a in new[] { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--playlist-items", "1", "--no-color", "--encoding", "utf-8", "--newline", "--windows-filenames",
                "--no-overwrites", "--continue", "--concurrent-fragments", "8", "--socket-timeout", "30", "--retries", "3", "--fragment-retries", "3",
                "--progress", "--progress-template", "download:SOL_PROGRESS:%(progress)j", "--print", "after_move:SOL_FILE:%(filepath)j",
                "--no-simulate", "--output", prefix + ".%(ext)s", "--format", VideoAudioFormat.IsAudio(_output) ? VideoAudioFormat.Selector : VideoQualitySelection.Selector(_adaptQuality ? 0 : _height, tools.Ffmpeg is not null),
                "--referer", _referer }) args.Add(a);
            if (!VideoAudioFormat.IsAudio(_output))
            {
                var sort = _adaptQuality && _height > 0 ? $"height:{_height},vcodec:h264,acodec:aac,ext:mp4:m4a" : "vcodec:h264,acodec:aac,ext:mp4:m4a";
                args.Add("--format-sort"); args.Add(sort);
                if (tools.Ffmpeg is not null) { args.Add("--merge-output-format"); args.Add("mp4"); }
            }
            args.Add("--match-filters"); args.Add("!is_live & !is_upcoming & !has_drm");
            if (!string.IsNullOrWhiteSpace(_userAgent)) { args.Add("--user-agent"); args.Add(_userAgent); }
            if (VideoSources.OriginOf(_referer) is { } origin) { args.Add("--add-header"); args.Add("Origin:" + origin); }
            if (TransferLimiter.Global.BytesPerSecond is var rate && rate > 0) { args.Add("--limit-rate"); args.Add(rate.ToString()); }
            if (tools.Ffmpeg is not null) { args.Add("--ffmpeg-location"); args.Add(Path.GetDirectoryName(tools.Ffmpeg)!); }
            if (tools.Runtime is not null) { args.Add("--js-runtimes"); args.Add("deno:" + tools.Runtime); }
            if (useCookies && _cookies.Count > 0)
            {
                jar = Path.Combine(_toolsRoot, "cookies-" + Guid.NewGuid().ToString("N") + ".txt");
                await File.WriteAllTextAsync(jar, VideoCookie.Jar(_cookies), ct);
                args.Add("--cookies"); args.Add(jar);
            }
            args.Add("--"); args.Add(_url);
            Phase = "download"; Changed?.Invoke();
            _engineOutput = null;
            using var process = Process.Start(start) ?? throw new IOException("Engine start");
            using var registration = ct.Register(() => { try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
            var errors = DrainErrorsAsync(process.StandardError, useCookies, ct);
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line) ReadProgress(line);
            await process.WaitForExitAsync(ct);
            var (failure, retryAnonymous) = await errors;
            return (process.ExitCode, failure, retryAnonymous);
        }
        finally
        {
            if (jar is not null) { try { File.Delete(jar); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        }
    }

    private void CompleteOutput()
    {
        MarkOfTheWeb.Apply(ResultFilePath);
        var length = new FileInfo(ResultFilePath).Length;
        lock (_gate)
        {
            if (Canceled) { State = "Interrupted"; Phase = "canceled"; return; }
            Paused = false;
            BytesReceived = TotalBytesToReceive = length;
            State = "Completed";
            Phase = "done";
        }
    }

    private void RemovePartialFiles()
    {
        try
        {
            if (!Directory.Exists(_directory)) return;
            foreach (var file in Directory.GetFiles(_directory, "*" + _key + "*")) File.Delete(file);
            foreach (var dir in Directory.GetDirectories(_directory, "*" + _key + "*")) Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void ReadProgress(string line)
    {
        if (line.StartsWith("SOL_FILE:"))
        {
            var path = JsonSerializer.Deserialize<string>(line[9..]);
            if (path is not null && Path.GetFullPath(path).StartsWith(Path.GetFullPath(_directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).Contains(_key) && (VideoAudioFormat.IsAudio(_output) ? VideoAudioFormat.IsMediaOutput(path) : VideoSources.Kind("https://output.invalid/" + Uri.EscapeDataString(Path.GetFileName(path))) is not null))
                _engineOutput = path;
        }
        if (!line.StartsWith("SOL_PROGRESS:")) return;
        try
        {
            using var json = JsonDocument.Parse(line[13..]);
            var root = json.RootElement;
            BytesReceived = Number(root, "downloaded_bytes");
            TotalBytesToReceive = Number(root, "total_bytes");
            if (TotalBytesToReceive == 0) TotalBytesToReceive = Number(root, "total_bytes_estimate");
            Phase = root.TryGetProperty("status", out var status) && status.GetString() == "finished" ? "merge" : "download";
            Changed?.Invoke();
        }
        catch (JsonException) { }
    }

    private static long Number(JsonElement root, string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? Math.Max(0, n) : 0;

    private async Task<(string Failure, bool RetryAnonymous)> DrainErrorsAsync(StreamReader reader, bool usedCookies, CancellationToken ct)
    {
        var failure = "failed";
        bool needsSignIn = false, sessionRefused = false;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("SOL_PROGRESS:")) { ReadProgress(line); continue; }
            if (YouTubeRetryPolicy.NeedsSignIn(line)) needsSignIn = true;
            if (YouTubeRetryPolicy.ShouldRetryWithoutCookies(_url, usedCookies, line)) sessionRefused = true;
            if (VideoAudioFormat.IsAudio(_output) && (line.Contains("matches no streams", StringComparison.OrdinalIgnoreCase)
                || line.Contains("does not contain any stream", StringComparison.OrdinalIgnoreCase)
                || line.Contains("no audio", StringComparison.OrdinalIgnoreCase))) failure = "audioMissing";
            else if (line.Contains("DRM", StringComparison.OrdinalIgnoreCase)) failure = "protected";
            else if (line.Contains("403") || line.Contains("401") || line.Contains("sign in", StringComparison.OrdinalIgnoreCase)) failure = "auth";
        }
        return (failure, sessionRefused && !needsSignIn);
    }

    private async Task<string> DrainErrorsAsync(StreamReader reader, CancellationToken ct) =>
        (await DrainErrorsAsync(reader, usedCookies: false, ct)).Failure;
}
