using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace Browser.App;

public sealed partial class PageHost
{
    // Clé écrite dans inject/fan.js : un message d'éventail sans elle vient de la page, pas d'un clic sur l'éventail.
    private static readonly string FanKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    private void ReportFan(string tabId, WebView2 view, string json, string? frameUrl = null, bool fromFrame = false)
    {
        try
        {
            using var data = JsonDocument.Parse(json);
            var root = data.RootElement;
            if (!settings.FanEnabled || root.GetProperty("key").GetString() != FanKey || view.XamlRoot is null) return;
            var kind = root.GetProperty("kind").GetString() ?? "";
            var action = root.GetProperty("action").GetString() ?? "";
            var value = root.GetProperty("value").GetString() ?? "";
            if (fromFrame && (kind != "video" || action is not ("download" or "link" or "more"))) return;
            if (kind is not ("selection" or "link" or "image" or "code" or "video") || value.Length is 0 or > 50_000) return;
            if (fromFrame && !Browser.Core.VideoSources.IsHttp(value) && Browser.Core.VideoSources.IsHttp(frameUrl ?? ""))
                value = frameUrl!;
            if (kind == "video" && settings.VideoDownloads && root.TryGetProperty("protectedMedia", out var drm) && drm.ValueKind == JsonValueKind.True
                && view.CoreWebView2 is { } core && Browser.Core.VideoSources.IsHttp(core.Source))
            {
                if (!_videos.TryGetValue(tabId, out var page) || page.Url != core.Source) _videos[tabId] = page = new(core.Source);
                page.Protected = true;
            }
            var ratio = root.GetProperty("ratio").GetDouble() / view.XamlRoot.RasterizationScale;
            if (!double.IsFinite(ratio) || ratio <= 0) ratio = 1;
            var origin = view.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            var x = origin.X + root.GetProperty("x").GetDouble() * ratio;
            var y = origin.Y + root.GetProperty("y").GetDouble() * ratio;
            if (fromFrame)
            {
                x = Math.Clamp(x, origin.X + 24, origin.X + Math.Max(48, view.ActualWidth - 24));
                y = Math.Clamp(y, origin.Y + 24, origin.Y + Math.Max(48, view.ActualHeight - 24));
            }
            FanAction?.Invoke(tabId, kind, action, x, y,
                new(value, false, "", root.GetProperty("language").GetString() ?? "", root.GetProperty("title").GetString() ?? ""));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException) { }
    }
}
