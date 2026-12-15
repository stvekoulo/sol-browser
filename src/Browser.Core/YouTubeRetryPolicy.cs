namespace Browser.Core;

/// <summary>
/// Distingue les refus YouTube liés à la session connectée (anti-bot, PO token, 403 sur vidéo publique) des vidéos qui
/// exigent réellement un compte (privée, limite d'âge, membres, payante), afin de retenter automatiquement sans cookies.
/// </summary>
public static class YouTubeRetryPolicy
{
    public const long GoogleVideoChunkBytes = 10L << 20;

    private static readonly string[] SignInSignals =
    [
        "private video",
        "confirm your age",
        "members-only",
        "channel's members",
        "join this channel",
        "premium members",
        "requires payment",
    ];

    private static readonly string[] SessionRefusalSignals =
    [
        "not a bot",
        "http error 403",
        "answered 403",
        "po token",
        "link has expired",
    ];

    public static bool IsYouTube(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        return host is "youtube.com" or "youtube-nocookie.com" or "youtu.be"
            || host.EndsWith(".youtube.com", StringComparison.Ordinal)
            || host.EndsWith(".youtube-nocookie.com", StringComparison.Ordinal);
    }

    public static bool IsGoogleVideo(string? url) =>
        !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Host.EndsWith(".googlevideo.com", StringComparison.OrdinalIgnoreCase);

    public static bool NeedsSignIn(string errorText) =>
        SignInSignals.Any(signal => errorText.Contains(signal, StringComparison.OrdinalIgnoreCase));

    public static bool ShouldRetryWithoutCookies(string? url, bool usedCookies, string errorText) =>
        usedCookies && IsYouTube(url) && !NeedsSignIn(errorText)
        && SessionRefusalSignals.Any(signal => errorText.Contains(signal, StringComparison.OrdinalIgnoreCase));
}
