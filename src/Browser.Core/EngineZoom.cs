using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Browser.Core;

/// <summary>
/// Zoom de départ des pages, inscrit dans les préférences d'un profil du moteur avant qu'il ne le charge.
/// Une page naît alors à sa taille : la régler après son arrivée la ferait grandir sous les yeux à chaque actualisation.
/// </summary>
public static class EngineZoom
{
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Les préférences avec ce zoom, ou null s'il n'y a rien à changer (ou rien de lisible).</summary>
    public static string? Seed(string preferences, double zoom)
    {
        JsonObject root;
        try { if (JsonNode.Parse(preferences) is not JsonObject read) return null; root = read; }
        catch (JsonException) { return null; }
        var partition = root["partition"] as JsonObject ?? [];
        var level = zoom == 1 ? 0 : Math.Log(zoom) / Math.Log(1.2); // l'échelle du moteur : un cran = × 1,2
        var current = (partition["default_zoom_level"] as JsonObject)?["x"] is JsonValue value && value.TryGetValue<double>(out var number) ? number : 0;
        if (current == level) return null;
        partition["default_zoom_level"] = new JsonObject { ["x"] = level }; // « x » : le stockage ordinaire du profil
        root["partition"] = partition;
        return root.ToJsonString(Plain);
    }

    /// <summary>Prépare un profil que le moteur n'a pas encore chargé, même s'il n'existe pas encore.</summary>
    public static void SeedProfile(string folder, double zoom)
    {
        var file = Path.Combine(folder, "Preferences");
        if (Seed(File.Exists(file) ? File.ReadAllText(file) : "{}", zoom) is not { } seeded) return;
        Directory.CreateDirectory(folder);
        var draft = $"{file}.{Guid.NewGuid():N}.tmp";
        try { File.WriteAllText(draft, seeded); File.Move(draft, file, overwrite: true); }
        finally { File.Delete(draft); }
    }

    /// <summary>Prépare les profils des pages. Celui de l'interface de Sol n'en fait pas partie.</summary>
    public static void SeedProfiles(string engineFolder, double zoom)
    {
        var sessions = Directory.Exists(engineFolder) ? Directory.GetDirectories(engineFolder, "WV2Profile_sol-*") : [];
        foreach (var folder in sessions.Prepend(Path.Combine(engineFolder, "Default"))) SeedProfile(folder, zoom);
    }
}
