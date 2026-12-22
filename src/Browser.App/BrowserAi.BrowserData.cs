using System.Text.Json;

namespace Browser.App;

// Hors de BrowserAi.BrowserTools.cs : ce fichier-là est aussi compilé par les tests, sans la base _db.
public sealed partial class BrowserController
{
    // Lecture seule, à la demande de l'utilisateur : seuls les résultats trouvés partent chez OpenAI avec sa question (voir store/privacy-fr.md).
    private string SearchBrowserDataTool(string query, string source)
    {
        if (query.Length > 200 || source is not ("all" or "history" or "bookmarks")) return ToolError("invalid query or source");
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Match(string title, string url) => words.All(w => title.Contains(w, StringComparison.OrdinalIgnoreCase) || url.Contains(w, StringComparison.OrdinalIgnoreCase));
        var visits = source == "bookmarks" ? [] : words.Length == 0 ? _db.RecentHistory(40) : _db.History(words[0], 400, 0);
        var history = visits.Where(v => Match(v.Title, v.Url)).Take(40).Select(v => new { v.Title, v.Url, visits = v.Count, last = v.Last.ToLocalTime().ToString("yyyy-MM-dd HH:mm") });
        var saved = source == "history" ? [] : _db.Bookmarks();
        var bookmarks = saved.Where(b => Match(b.Title, b.Url)).Take(40).Select(b => new { b.Title, b.Url });
        return JsonSerializer.Serialize(new { ok = true, history, bookmarks });
    }
}
