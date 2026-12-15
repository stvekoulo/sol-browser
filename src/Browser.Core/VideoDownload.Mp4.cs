using System.Diagnostics;
using System.Text.Json;

namespace Browser.Core;

public sealed partial class VideoDownload
{
    private const string LocalMedia = "mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,ogg,mpeg,mpegts,avi,flv,asf";
    private static readonly string[] LocalInput = ["-protocol_whitelist", "file,pipe", "-format_whitelist", LocalMedia];
    private static readonly (string Name, string[] Args)[] HardwareEncoders =
    [
        ("h264_nvenc", ["-c:v", "h264_nvenc", "-preset", "p4", "-cq", "23"]),
        ("h264_qsv", ["-c:v", "h264_qsv", "-global_quality", "23"]),
        ("h264_amf", ["-c:v", "h264_amf", "-quality", "speed"]),
    ];
    private static string? s_workingHardwareEncoder;
    private sealed class UnsupportedVideoConversionException : IOException;

    private async Task SaveMp4Async(string source, string? audio, string? ffmpeg, CancellationToken ct)
    {
        var stem = Path.Combine(_directory, VideoSources.FileStem(_title) + " [" + _key + "]");
        var target = stem + ".mp4";
        if (audio is null && Mp4Playback.CanKeep(source))
        {
            ct.ThrowIfCancellationRequested();
            File.Move(source, target, false);
            ResultFilePath = target;
            return;
        }
        if (!VideoEngine.AudioSupported) throw new UnsupportedVideoConversionException();
        Phase = "merge"; TotalBytesToReceive = 0; Changed?.Invoke();
        ffmpeg ??= await VideoEngine.PrepareFfmpegAsync(_toolsRoot, PublishEnginePhase, ct);
        Phase = "merge"; Changed?.Invoke();

        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
        var tracks = await InspectMediaAsync(ffprobe, source, ct);
        var videoTrack = tracks.FirstOrDefault(track => track.Type == "video" && !track.AttachedPicture)
            ?? throw new InvalidDataException("Missing video stream");
        var audioTracks = audio is null ? tracks : await InspectMediaAsync(ffprobe, audio, ct);
        var audioTrack = audioTracks.FirstOrDefault(track => track.Type == "audio");
        if (audio is not null && audioTrack is null) throw new InvalidDataException("Missing separate audio stream");
        var copyVideo = videoTrack.Codec == "h264" && videoTrack.PixelFormat is "yuv420p" or "yuvj420p"
            && videoTrack.Profile is "Constrained Baseline" or "Baseline" or "Main" or "High" or "Constrained High";
        var copyAudio = audioTrack is { Codec: "aac", Profile: "LC", Channels: 1 or 2 };
        var pending = stem + ".encoding.mp4";
        try
        {
            File.Delete(pending);
            List<string> input = ["-nostdin", "-v", "error", "-n", .. LocalInput, "-i", source];
            if (audio is not null) input.AddRange([.. LocalInput, "-i", audio]);
            input.AddRange(["-map", "0:V:0", "-sn", "-dn"]);
            if (audioTrack is not null)
            {
                input.AddRange(["-map", audio is null ? "0:a:0" : "1:a:0"]);
                if (copyAudio) input.AddRange(["-c:a", "copy"]);
                else input.AddRange(["-c:a", "aac", "-profile:a", "aac_low", "-b:a", "160k", "-ac", audioTrack.Channels == 1 ? "1" : "2"]);
            }
            else input.Add("-an");

            string[] output = ["-tag:v", "avc1", "-movflags", "+faststart", "-f", "mp4", pending];
            string[] pixelFormat = ["-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-pix_fmt", "yuv420p"];
            if (!copyVideo || (audioTrack is not null && !copyAudio)) { Phase = "encodeVideo"; Changed?.Invoke(); }
            var encoded = copyVideo
                ? await RunMediaToolAsync(ffmpeg, [.. input, "-c:v", "copy", .. output], ct)
                : await EncodeVideoHardwareOrSoftwareAsync(ffmpeg, input, pixelFormat, output, videoTrack, pending, ct);
            ct.ThrowIfCancellationRequested();
            if (encoded.ExitCode != 0 || !File.Exists(pending) || new FileInfo(pending).Length == 0)
                throw new IOException("MP4 conversion failed");
            File.Move(pending, target, false);
            ResultFilePath = target;
            DeleteVideoTemporaryFile(source);
            if (audio is not null) DeleteVideoTemporaryFile(audio);
        }
        finally { DeleteVideoTemporaryFile(pending); }
    }

    private static async Task<(int ExitCode, string Output)> EncodeVideoHardwareOrSoftwareAsync(
        string ffmpeg, List<string> input, string[] pixelFormat, string[] output, MediaTrack videoTrack, string pending, CancellationToken ct)
    {
        var preferred = Volatile.Read(ref s_workingHardwareEncoder);
        var candidates = preferred is null ? HardwareEncoders
            : HardwareEncoders.Where(e => e.Name == preferred).Concat(HardwareEncoders.Where(e => e.Name != preferred));
        foreach (var (name, encoderArgs) in candidates)
        {
            DeleteVideoTemporaryFile(pending);
            var attempt = await RunMediaToolAsync(ffmpeg, [.. input, .. encoderArgs, .. pixelFormat, .. output], ct);
            if (attempt.ExitCode == 0 && File.Exists(pending) && new FileInfo(pending).Length > 0)
            {
                Volatile.Write(ref s_workingHardwareEncoder, name);
                return attempt;
            }
        }
        DeleteVideoTemporaryFile(pending);
        var mf = await RunMediaToolAsync(ffmpeg, [.. input, "-c:v", "h264_mf", "-rate_control", "quality", "-quality", "78", .. pixelFormat, .. output], ct);
        if (mf.ExitCode == 0 && File.Exists(pending) && new FileInfo(pending).Length > 0) return mf;
        DeleteVideoTemporaryFile(pending);
        var bitrate = (int)Math.Clamp((long)videoTrack.Width * videoTrack.Height * 5, 300_000, 45_000_000);
        return await RunMediaToolAsync(ffmpeg, [.. input, "-c:v", "libopenh264", "-b:v", $"{bitrate}", .. pixelFormat, .. output], ct);
    }

    private static void DeleteVideoTemporaryFile(string path)
    {
        try { File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private void PublishEnginePhase(string phase) { Phase = phase; Changed?.Invoke(); }

    private sealed record MediaTrack(string? Type, string? Codec, string? Profile, string? PixelFormat, int Channels, int Width, int Height, bool AttachedPicture);

    private static async Task<MediaTrack[]> InspectMediaAsync(string ffprobe, string source, CancellationToken ct)
    {
        var result = await RunMediaToolAsync(ffprobe, ["-v", "error", .. LocalInput, "-show_entries",
            "stream=codec_type,codec_name,profile,pix_fmt,channels,width,height:stream_disposition=attached_pic", "-of", "json", "-i", source], ct);
        if (result.ExitCode != 0) throw new InvalidDataException("Unreadable media");
        using var media = JsonDocument.Parse(result.Output);
        static string? ReadString(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return media.RootElement.GetProperty("streams").EnumerateArray().Select(stream => new MediaTrack(
            ReadString(stream, "codec_type"), ReadString(stream, "codec_name"), ReadString(stream, "profile"), ReadString(stream, "pix_fmt"),
            (int)Number(stream, "channels"), (int)Number(stream, "width"), (int)Number(stream, "height"),
            stream.TryGetProperty("disposition", out var disposition) && Number(disposition, "attached_pic") != 0)).ToArray();
    }

    private static async Task<(int ExitCode, string Output)> RunMediaToolAsync(string executable, string[] arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Media tool start failed");
        using var kill = ct.Register(() => { try { process.Kill(); } catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await process.WaitForExitAsync(CancellationToken.None);
        await errors;
        var text = await output;
        ct.ThrowIfCancellationRequested();
        return (process.ExitCode, text);
    }
}
