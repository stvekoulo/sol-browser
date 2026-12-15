using System.Diagnostics;

namespace Browser.Core;

public static class VideoProbe
{
    public static async Task<int[]> InspectAsync(string url, string referer, string toolsRoot,
        IReadOnlyList<VideoCookie> cookies, Action<string> phase, CancellationToken ct, string? userAgent = null)
    {
        var tools = await VideoEngine.PrepareAsync(toolsRoot, phase, ct, inspectOnly: true);
        phase("inspect");
        var (ok, data, failure, retryAnonymous) = await RunAsync(tools, url, referer, toolsRoot, cookies, useCookies: cookies.Count > 0, userAgent, ct);
        if (!ok && retryAnonymous)
            (ok, data, failure, _) = await RunAsync(tools, url, referer, toolsRoot, cookies, useCookies: false, userAgent, ct);
        if (!ok) throw new IOException("Video probe: " + failure);
        return VideoQualitySelection.Parse(data);
    }

    private static async Task<(bool Ok, string Data, string Failure, bool RetryAnonymous)> RunAsync(
        VideoEngine.Tools tools, string url, string referer, string toolsRoot,
        IReadOnlyList<VideoCookie> cookies, bool useCookies, string? userAgent, CancellationToken ct)
    {
        var jar = Path.Combine(toolsRoot, "cookies-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var start = new ProcessStartInfo(tools.Downloader)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            foreach (var arg in new[] { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-color", "--encoding", "utf-8", "--skip-download",
                "--dump-single-json", "--socket-timeout", "25", "--retries", "1", "--referer", referer }) start.ArgumentList.Add(arg);
            if (!string.IsNullOrWhiteSpace(userAgent)) { start.ArgumentList.Add("--user-agent"); start.ArgumentList.Add(userAgent); }
            if (VideoSources.OriginOf(referer) is { } origin) { start.ArgumentList.Add("--add-header"); start.ArgumentList.Add("Origin:" + origin); }
            if (tools.Ffmpeg is not null) { start.ArgumentList.Add("--ffmpeg-location"); start.ArgumentList.Add(Path.GetDirectoryName(tools.Ffmpeg)!); }
            if (tools.Runtime is not null) { start.ArgumentList.Add("--js-runtimes"); start.ArgumentList.Add("deno:" + tools.Runtime); }
            if (useCookies && cookies.Count > 0)
            {
                await File.WriteAllTextAsync(jar, VideoCookie.Jar(cookies), ct);
                start.ArgumentList.Add("--cookies"); start.ArgumentList.Add(jar);
            }
            start.ArgumentList.Add("--"); start.ArgumentList.Add(url);
            using var process = Process.Start(start) ?? throw new IOException("Engine start");
            using var kill = ct.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
            var errors = DrainAsync(process.StandardError, url, useCookies, ct);
            var data = new System.Text.StringBuilder();
            var buffer = new char[8192];
            while (await process.StandardOutput.ReadAsync(buffer.AsMemory(), ct) is var read && read > 0)
            {
                if (data.Length + read > 8_000_000) { process.Kill(true); throw new InvalidDataException("Metadata too large"); }
                data.Append(buffer, 0, read);
            }
            await process.WaitForExitAsync(ct);
            var (failure, retryAnonymous) = await errors;
            return (process.ExitCode == 0, data.ToString(), failure, retryAnonymous);
        }
        finally { if (File.Exists(jar)) File.Delete(jar); }
    }

    private static async Task<(string Failure, bool RetryAnonymous)> DrainAsync(StreamReader reader, string url, bool usedCookies, CancellationToken ct)
    {
        var failure = "unavailable";
        bool needsSignIn = false, sessionRefused = false;
        // Ne jamais conserver les messages bruts, qui peuvent contenir des URL signées.
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (YouTubeRetryPolicy.NeedsSignIn(line)) needsSignIn = true;
            if (YouTubeRetryPolicy.ShouldRetryWithoutCookies(url, usedCookies, line)) sessionRefused = true;
            if (line.Contains("sign in", StringComparison.OrdinalIgnoreCase) || line.Contains("bot", StringComparison.OrdinalIgnoreCase)) failure = "auth";
            else if (line.Contains("DRM", StringComparison.OrdinalIgnoreCase)) failure = "protected";
            else if (failure == "unavailable" && line.Contains("403")) failure = "http403";
            else if (failure == "unavailable" && line.Contains("challenge", StringComparison.OrdinalIgnoreCase)) failure = "challenge";
        }
        return (failure, sessionRefused && !needsSignIn);
    }
}
