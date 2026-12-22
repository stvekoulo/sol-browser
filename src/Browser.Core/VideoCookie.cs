namespace Browser.Core;

public sealed record VideoCookie(string Domain, string Path, bool Secure, long Expires, string Name, string Value)
{
    public static System.Net.CookieContainer Container(IEnumerable<VideoCookie> cookies)
    {
        var jar = new System.Net.CookieContainer();
        foreach (var c in cookies)
        {
            try { jar.Add(new System.Net.Cookie(c.Name, c.Value, c.Path, c.Domain) { Secure = c.Secure }); }
            catch (System.Net.CookieException) { }
        }
        return jar;
    }

    /// <summary>Un arrêt brutal laisse sur disque les cookies confiés à yt-dlp, qui ne les lit qu'à son démarrage : au-delà de dix minutes, ils ne servent plus.</summary>
    public static void DeleteStaleJars(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var jar in Directory.EnumerateFiles(root, "cookies-*.txt"))
            try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(jar) > TimeSpan.FromMinutes(10)) File.Delete(jar); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static string Jar(IEnumerable<VideoCookie> cookies) => "# Netscape HTTP Cookie File\n" + string.Join("\n", cookies
        .Where(c => !(c.Domain + c.Path + c.Name + c.Value).Any(ch => ch is '\r' or '\n' or '\t'))
        .Select(c => $"{c.Domain}\t{(c.Domain.StartsWith('.') ? "TRUE" : "FALSE")}\t{c.Path}\t{(c.Secure ? "TRUE" : "FALSE")}\t{c.Expires}\t{c.Name}\t{c.Value}")) + "\n";
}
