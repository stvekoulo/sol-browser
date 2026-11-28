using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Browser.App;

internal sealed record ArchivedChatMessage(string Role, string Text, string[] Files);
internal sealed record ArchivedChat(Guid Id, string Title, DateTimeOffset Updated, Guid Revision, ArchivedChatMessage[] Messages);

[SupportedOSPlatform("windows")]
internal sealed class ChatArchive(string dataDir, string subject)
{
    private static readonly byte[] Entropy = "Sol.ChatArchive.v1"u8.ToArray();
    private readonly string _folder = Path.Combine(dataDir, "chat-history", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject))));

    public ArchivedChat? Read(Guid id)
    {
        var path = FileOf(id);
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            var chat = JsonSerializer.Deserialize<ArchivedChat>(bytes);
            return chat?.Id == id ? chat : null;
        }
        catch (Exception e) when (e is CryptographicException or JsonException or FileNotFoundException) { return null; }
    }

    public IEnumerable<ArchivedChat> List()
    {
        if (!Directory.Exists(_folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(_folder, "*.bin").OrderByDescending(File.GetLastWriteTimeUtc))
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id) && Read(id) is { Messages.Length: > 0 } chat)
                yield return chat;
    }

    public ArchivedChat Save(ArchivedChat chat) => Locked(() =>
    {
        Directory.CreateDirectory(_folder);
        var current = Read(chat.Id);
        if (current is null && chat.Revision != Guid.Empty) throw new IOException("Conversation no longer exists");
        // Une autre fenêtre a ajouté des messages. Conserver les deux versions.
        if (current?.Revision != (chat.Revision == Guid.Empty ? (Guid?)null : chat.Revision)) chat = chat with { Id = Guid.NewGuid() };
        var next = chat with { Revision = Guid.NewGuid(), Updated = DateTimeOffset.UtcNow };
        var target = FileOf(next.Id);
        var temporary = target + "." + next.Revision.ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(next), Entropy, DataProtectionScope.CurrentUser));
            File.Move(temporary, target, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return next;
    });

    public void Delete(Guid id) => Locked(() =>
    {
        var path = FileOf(id);
        if (File.Exists(path)) File.Delete(path);
        return true;
    });

    private string FileOf(Guid id) => Path.Combine(_folder, id.ToString("N") + ".bin");

    private T Locked<T>(Func<T> work)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_folder.ToUpperInvariant())));
        using var mutex = new Mutex(false, "Local\\Sol.ChatArchive." + key);
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Chat archive is in use"); }
        catch (AbandonedMutexException) { }
        try { return work(); }
        finally { mutex.ReleaseMutex(); }
    }
}
