using System.Net.Http;
using System.Text.Json;

namespace Browser.Core;

public static partial class VideoEngine
{
    private static readonly TimeSpan DownloaderCheckInterval = TimeSpan.FromDays(1);

    private static void CheckDownloaderRelease(string root, string assetName, Receipt current)
    {
        var receipt = Path.Combine(root, "yt-dlp.json");
        var check = Path.Combine(root, "yt-dlp.last-check");
        if (!DownloaderCheckDue(receipt, check)) return;
        _ = Task.Run(() => RefreshDownloaderAsync(root, assetName, current, receipt, check));
    }

    private static bool DownloaderCheckDue(string receipt, string check) =>
        DateTime.UtcNow - File.GetLastWriteTimeUtc(receipt) >= DownloaderCheckInterval
        && DateTime.UtcNow - File.GetLastWriteTimeUtc(check) >= DownloaderCheckInterval;

    private static async Task RefreshDownloaderAsync(string root, string assetName, Receipt current, string receipt, string check)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var folder = Path.Combine(root, "yt-dlp");
        var staging = Path.Combine(root, "yt-dlp-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using var updateLock = await LockAsync(Path.Combine(root, "yt-dlp.update.lock"), ct);
            if (!DownloaderCheckDue(receipt, check)) return;
            await File.WriteAllTextAsync(check, "", ct);
            var asset = await LatestAssetAsync("yt-dlp/yt-dlp", assetName, ct);
            if (asset.Hash == current.Hash) return;

            Directory.CreateDirectory(staging);
            var verified = Path.Combine(staging, "yt-dlp.exe");
            await DownloadVerifiedAsync(asset, verified, ct);

            await using var installLock = await LockAsync(Path.Combine(root, "yt-dlp.install.lock"), ct);
            var path = Path.Combine("release-" + asset.Hash, "yt-dlp.exe");
            var destination = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!File.Exists(destination) || Hash(destination) != asset.Hash) File.Move(verified, destination, true);
            var next = Path.Combine(staging, "receipt.json");
            await File.WriteAllTextAsync(next, JsonSerializer.Serialize(new[] { new Receipt(path, asset.Hash) }), ct);
            // Les jobs déjà démarrés peuvent continuer à utiliser leur exécutable.
            File.Move(next, receipt, true);
            foreach (var old in Directory.EnumerateFiles(folder, "yt-dlp.exe", SearchOption.AllDirectories))
            {
                if (old == destination || old == SafeChild(folder, current.File) || DateTime.UtcNow - File.GetLastWriteTimeUtc(old) < TimeSpan.FromDays(2)) continue;
                try { File.Delete(old); } catch (IOException) { }
            }
        }
        catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or JsonException
            or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or KeyNotFoundException)
        {
            // L'exécutable déjà vérifié reste utilisable si GitHub ou la mise à jour est indisponible.
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
