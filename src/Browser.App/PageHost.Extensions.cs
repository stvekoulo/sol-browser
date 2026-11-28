using Microsoft.Web.WebView2.Core;
using Browser.Core;

namespace Browser.App;

public sealed partial class PageHost
{
    public event Action? ExtensionsChanged;

    public async Task SyncExtensionsAsync(string? reloadId = null)
    {
        var profiles = _views.Values.Select(view => view.CoreWebView2?.Profile).OfType<CoreWebView2Profile>()
            .DistinctBy(profile => profile.ProfileName).ToArray();
        // Une session dont tous les onglets sont en veille n'a plus de vue à synchroniser.
        // Son prochain réveil doit préparer les extensions avant de charger la page.
        var liveProfiles = profiles.Select(profile => profile.ProfileName).ToHashSet(StringComparer.Ordinal);
        foreach (var name in _profileReady.Keys.Where(name => !liveProfiles.Contains(name)).ToArray())
            _profileReady.Remove(name);
        var success = true;
        foreach (var profile in profiles) success &= await SharedExtensions.SyncAsync(profile, reloadId);
        ExtensionsChanged?.Invoke();
        if (!success) throw new InvalidOperationException(Language.Current == "fr"
            ? "Une extension n’a pas pu être synchronisée dans toutes les sessions. Rechargez-la puis réessayez."
            : "An extension could not be synchronized across all sessions. Reload it, then retry.");
    }
}
