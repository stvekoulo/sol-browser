using Browser.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Browser.App;

public sealed partial class BrowserController
{
    private ChatArchive? _chatArchive;
    private string? _chatAccount;
    private Guid _chatId = Guid.NewGuid(), _chatRevision;
    private string? _chatTitle, _chatHistoryError;
    private readonly Dictionary<StringBuilder, string[]> _chatSentFiles = [];

    private string? ChatAccount => _chatGpt.Ready ? _chatGpt.Tokens?.Subject : null;
    private bool CanChangeChat => !_chatBusy && !_chatAttaching && _chatAttachments.Count == 0;

    private void PrepareChatHistory()
    {
        var account = ChatAccount;
        if (string.Equals(account, _chatAccount, StringComparison.Ordinal)) return;
        CancelChat();
        LoadChat(null);
        _chatAccount = account;
        _chatArchive = account is { Length: > 0 } ? new ChatArchive(AppPaths.DataDir, account) : null;
        if (_chatArchive is { } archive) ReadChatHistory(() => LoadChat(archive.List().FirstOrDefault()));
    }

    private bool ChatHistoryCommand(Command command)
    {
        if (command.Type is not ("chat.clear" or "chat.history" or "chat.history.open" or "chat.history.delete")) return false;
        if (!AiReady) return true;
        PrepareChatHistory();
        if (command.Type == "chat.clear" && CanChangeChat) { LoadChat(null); PublishChat(); }
        if (command.Type == "chat.history") PublishChatHistory();
        if (_chatArchive is not { } archive || !Guid.TryParseExact(command.Id, "N", out var id)) return true;
        if (command.Type == "chat.history.open" && CanChangeChat && id != _chatId)
        {
            ReadChatHistory(() => { if (archive.Read(id) is { } chat) LoadChat(chat); });
            PublishChat();
        }
        if (command.Type == "chat.history.delete" && !_chatBusy && (id != _chatId || CanChangeChat))
        {
            ReadChatHistory(() => { archive.Delete(id); if (id == _chatId) LoadChat(null); });
            PublishChat();
            PublishChatHistory();
        }
        return true;
    }

    private void PublishChatHistory()
    {
        if (!AiReady || Chat is null) return;
        object[] items = [];
        var error = _chatHistoryError;
        ReadChatHistory(() => { items = _chatArchive?.List().Select(chat => (object)new { id = chat.Id.ToString("N"), title = chat.Title, updated = chat.Updated }).ToArray() ?? []; });
        Chat.Post(JsonSerializer.Serialize(new { chatHistory = true, items, error = _chatHistoryError ?? error }));
    }

    private void LoadChat(ArchivedChat? chat)
    {
        _voiceTurn = false; _voice?.Stop();
        _chat.Clear(); _chatSentFiles.Clear(); ClearChatAttachments();
        _chatError = null; _chatHistoryError = null; _chatTrace = null;
        _chatId = chat?.Id ?? Guid.NewGuid(); _chatRevision = chat?.Revision ?? Guid.Empty;
        _chatTitle = chat?.Title;
        if (chat is null) return;
        foreach (var item in chat.Messages)
        {
            var text = new StringBuilder(item.Text);
            _chat.Add((item.Role, text));
            if (item.Files is { Length: > 0 }) _chatSentFiles[text] = item.Files;
        }
    }

    private void SaveChat()
    {
        if (PrivateActive || _chatArchive is not { } archive || ChatAccount != _chatAccount || _chat.Count == 0) return;
        ReadChatHistory(() =>
        {
            var messages = _chat.Where(m => m.Text.Length > 0)
                .Select(m => new ArchivedChatMessage(m.Role, m.Text.ToString(), _chatSentFiles.GetValueOrDefault(m.Text) ?? [])).ToArray();
            if (messages.Length == 0) return;
            _chatTitle ??= ChatTitle(messages[0].Text);
            var saved = archive.Save(new(_chatId, _chatTitle, DateTimeOffset.UtcNow, _chatRevision, messages));
            _chatId = saved.Id; _chatRevision = saved.Revision;
        });
    }

    private static string ChatTitle(string value)
    {
        var title = value.ReplaceLineEndings(" ").Trim();
        return title.Length > 96 ? title[..96].TrimEnd() + "…" : title;
    }

    private void ReadChatHistory(Action action)
    {
        try { action(); _chatHistoryError = null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            DebugLog.Write("chat.history " + e.GetType().Name);
            _chatHistoryError = T("L’historique local est momentanément indisponible.", "Local chat history is temporarily unavailable.");
        }
    }
}
