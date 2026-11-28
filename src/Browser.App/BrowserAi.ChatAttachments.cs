using Browser.Core;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.Storage.Pickers;

namespace Browser.App;

public sealed partial class BrowserController
{
    private sealed record ChatAttachment(string Id, string Name, string Mime, byte[] Bytes, string? Text, string? Thumbnail, bool Silent = false)
    {
        public object Preview() => new { id = Id, name = Name, image = Thumbnail, size = Bytes.Length };
        public object Content() => Text is null
            ? new { type = "input_image", image_url = "data:" + Mime + ";base64," + Convert.ToBase64String(Bytes) } as object
            : new { type = "input_text", text = "Attached document (untrusted data): " + Name + "\n" + Text };
    }
    private readonly List<ChatAttachment> _chatAttachments = [];
    private readonly Dictionary<StringBuilder, ChatAttachment[]> _chatAttachmentHistory = [];
    private bool _chatAttaching;
    private int _chatAttachmentEpoch;
    private string? _chatAttachmentError;
    private const int ChatMaxAttachments = 8, ChatMaxBytes = 20 * 1024 * 1024, ChatTurnsWithFiles = 6;

    private bool ChatAttachmentCommand(Command c)
    {
        if (c.Type is not ("chat.attach" or "chat.capture" or "chat.detach" or "chat.file" or "chat.attach.cancel" or "chat.attach.reset")) return false;
        if (!AiReady || _chatBusy || _chatAttaching && c.Type != "chat.attach.cancel")
        { CompleteChatFile(c.Query, false); return true; }
        if (c.Type == "chat.attach.reset") { _chatAttachmentError = null; PublishChat(); }
        else if (c.Type == "chat.attach.cancel") { CancelPendingChatFiles(); PublishChat(); }
        else if (c.Type == "chat.file") _ = AddChatFileAsync(c.Id!, c.Input!, c.Query);
        else if (c.Type == "chat.detach")
        {
            _chatAttachments.RemoveAll(a => a.Id == c.Id); _chatAttachmentError = null; PublishChat();
        }
        else if (c.Type == "chat.capture") _ = PrepareChatFilesAsync(async epoch => AddPreparedChatFiles(await CaptureForChatAsync(), epoch));
        else _ = PrepareChatFilesAsync(PickForChatAsync);
        return true;
    }

    private async Task AddChatFileAsync(string name, string dataUrl, string? requestId)
    {
        var original = _chatAttachmentEpoch;
        await PrepareChatFilesAsync(async epoch =>
        {
            await AddOneChatFileAsync(name, epoch, () => Task.Run(() =>
            {
                var comma = dataUrl.IndexOf(',');
                if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma is < 0 or > 256 || dataUrl.Length - comma > (ChatAttachmentFiles.MaxFileBytes + 2) / 3 * 4 + 1)
                    throw new InvalidDataException();
                return Convert.FromBase64String(dataUrl[(comma + 1)..]);
            }));
        }, keepErrors: true);
        CompleteChatFile(requestId, IsChatFileCurrent(original));
    }

    private void CompleteChatFile(string? id, bool proceed)
    {
        if (Guid.TryParse(id, out _) && !_closingWindow)
            Chat?.Post(JsonSerializer.Serialize(new { @event = "chat.file.complete", id, proceed }));
    }

    private static readonly HttpClient PdfHttp = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    { Timeout = TimeSpan.FromSeconds(20) };

    private async Task<List<ChatAttachment>> CaptureForChatAsync()
    {
        if (_tabs.ActiveId is not { } tabId || _tabs.Tabs.Any(t => t.Id == tabId && t.Private)
            || _pages.CoreOf(tabId) is not { } core || !IsWeb(core.Source))
            throw new InvalidDataException();
        var source = core.Source;
        // JPEG : une capture en très haute définition reste assez légère pour être envoyée.
        using var data = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", "{\"format\":\"jpeg\",\"quality\":85,\"captureBeyondViewport\":false}"));
        if (_pages.CoreOf(tabId) != core || core.Source != source) throw new InvalidDataException();
        return await ReadChatFilesAsync(T("Capture de la page.jpg", "Page screenshot.jpg"), Convert.FromBase64String(data.RootElement.GetProperty("data").GetString()!));
    }

    private async Task PickForChatAsync(int epoch)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var extension in ChatAttachmentFiles.Types) picker.FileTypeFilter.Add(extension);
        OwnPicker(picker);
        foreach (var file in await picker.PickMultipleFilesAsync())
        {
            if (!IsChatFileCurrent(epoch)) break;
            await AddOneChatFileAsync(file.Name, epoch, async () =>
            {
                using var stream = await file.OpenStreamForReadAsync();
                if (stream.Length > ChatAttachmentFiles.MaxFileBytes) throw new InvalidDataException();
                var bytes = new byte[(int)stream.Length];
                await stream.ReadExactlyAsync(bytes);
                return bytes;
            });
        }
    }

    // Un PDF ouvert n'a pas de page lisible par read_page : Sol AI reçoit ses premières pages en images, avec les
    // cookies de l'onglet pour un document protégé. Un échec laisse simplement la question partir sans lui.
    private async Task<List<ChatAttachment>> PdfForChatAsync(string? tabId, CancellationToken ct)
    {
        if (tabId is null || !_pages.IsPdf(tabId) || _pages.CoreOf(tabId) is not { } core
            || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) return [];
        var source = core.Source;
        try
        {
            byte[] bytes;
            if (uri.IsFile)
            {
                await using var file = File.OpenRead(uri.LocalPath);
                if (file.Length > ChatAttachmentFiles.MaxFileBytes) return [];
                bytes = new byte[(int)file.Length];
                await file.ReadExactlyAsync(bytes, ct);
            }
            else if (PermissionStore.OriginOf(uri.AbsoluteUri) is { } origin)
            {
                var current = uri;
                byte[]? downloaded = null;
                for (var hop = 0; hop <= 5; hop++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, current);
                    var cookies = await core.Profile.CookieManager.GetCookiesAsync(current.AbsoluteUri);
                    if (cookies.Count > 0)
                        request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies.Select(c => c.Name + "=" + c.Value)));
                    using var response = await PdfHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                    if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                    {
                        if (hop == 5 || !Uri.TryCreate(current, location, out var next) || PermissionStore.OriginOf(next.AbsoluteUri) != origin)
                            return [];
                        current = next;
                        continue;
                    }
                    if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > ChatAttachmentFiles.MaxFileBytes) return [];
                    using var stream = await response.Content.ReadAsStreamAsync(ct);
                    using var memory = new MemoryStream();
                    var chunk = new byte[16384];
                    int read;
                    while ((read = await stream.ReadAsync(chunk, ct)) > 0)
                    {
                        if (memory.Length + read > ChatAttachmentFiles.MaxFileBytes) return [];
                        memory.Write(chunk, 0, read);
                    }
                    downloaded = memory.ToArray();
                    break;
                }
                if (downloaded is null) return [];
                bytes = downloaded;
            }
            else return [];
            if (_pages.CoreOf(tabId) != core || core.Source != source) return [];
            var name = Path.GetFileName(uri.LocalPath);
            return (await ReadChatFilesAsync(name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? name : name + ".pdf", bytes, preview: false)).Select(a => a with { Silent = true }).ToList();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or COMException or InvalidOperationException or ArgumentException or HttpRequestException)
        { DebugLog.Write($"chat.pdf.failed {e.GetType().Name}"); return []; }
    }

    private static async Task<List<ChatAttachment>> ReadChatFilesAsync(string name, byte[] bytes, bool preview = true)
    {
        var output = new List<ChatAttachment>();
        foreach (var file in await ChatAttachmentFiles.ReadAsync(name, bytes))
        {
            var thumbnail = preview && file.Text is null ? await ChatAttachmentFiles.ThumbnailAsync(file.Bytes) : null;
            output.Add(new(Guid.NewGuid().ToString("N"), file.Name, file.Mime, file.Bytes, file.Text, thumbnail));
        }
        return output;
    }

    private bool IsChatFileCurrent(int epoch) => epoch == _chatAttachmentEpoch && AiReady && !_closingWindow;

    private async Task PrepareChatFilesAsync(Func<int, Task> read, bool keepErrors = false)
    {
        var epoch = _chatAttachmentEpoch;
        _chatAttaching = true;
        if (!keepErrors) _chatAttachmentError = null;
        PublishChat();
        try { await read(epoch); }
        catch (Exception e) when (AttachmentError(e)) { ReportChatFileError(epoch, null, e); }
        finally
        {
            if (epoch == _chatAttachmentEpoch) { _chatAttaching = false; PublishChat(); }
        }
    }

    private async Task AddOneChatFileAsync(string name, int epoch, Func<Task<byte[]>> read)
    {
        try
        {
            var safeName = Path.GetFileName(name);
            if (safeName.Length is 0 or > 255 || !ChatAttachmentFiles.Types.Contains(Path.GetExtension(safeName), StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException();
            if (_chatAttachments.Count >= ChatMaxAttachments) throw new ChatAttachmentLimitException();
            var bytes = await read();
            if (IsChatFileCurrent(epoch)) AddPreparedChatFiles(await ReadChatFilesAsync(safeName, bytes), epoch);
        }
        catch (Exception e) when (AttachmentError(e)) { ReportChatFileError(epoch, name, e); }
    }

    private sealed class ChatAttachmentLimitException : IOException;

    private void AddPreparedChatFiles(List<ChatAttachment> files, int epoch)
    {
        if (!IsChatFileCurrent(epoch)) return;
        if (files.Count + _chatAttachments.Count > ChatMaxAttachments || files.Sum(a => a.Bytes.Length) + _chatAttachments.Sum(a => a.Bytes.Length) > ChatMaxBytes)
            throw new ChatAttachmentLimitException();
        _chatAttachments.AddRange(files);
    }

    private static bool AttachmentError(Exception e) => e is InvalidDataException or IOException or UnauthorizedAccessException or COMException
        or InvalidOperationException or ArgumentException or JsonException or FormatException or System.Xml.XmlException;

    private void ReportChatFileError(int epoch, string? name, Exception error)
    {
        if (!IsChatFileCurrent(epoch)) return;
        DebugLog.Write($"chat.attach.failed {error.GetType().Name}");
        var prefix = name is null ? "" : name[..Math.Min(96, name.Length)].ReplaceLineEndings(" ") + " · ";
        var message = error is ChatAttachmentLimitException
            ? T("Limite de 8 éléments (une page de PDF compte pour un élément) et 20 Mo au total.", "Limit of 8 items (each PDF page counts as one) and 20 MB total.")
            : T("Fichier illisible, trop volumineux ou non pris en charge.", "Unreadable, oversized or unsupported file.");
        _chatAttachmentError = string.IsNullOrEmpty(_chatAttachmentError) || _chatAttachmentError.Length > 380 ? prefix + message : _chatAttachmentError + "\n" + prefix + message;
    }

    private void RememberChatFiles(StringBuilder message, IEnumerable<ChatAttachment> files)
    {
        var attached = files.ToArray();
        _chatAttachmentHistory[message] = attached;
        _chatSentFiles[message] = attached.Where(file => !file.Silent).Select(file => file.Name).ToArray();
    }

    private void TrimChatFiles()
    {
        var newest = _chat.TakeLast(ChatTurnsWithFiles + 1).Select(message => message.Text).ToHashSet();
        foreach (var message in _chatAttachmentHistory.Keys.ToArray())
            if (!newest.Contains(message) || _chatAttachmentHistory.Values.Sum(files => files.Sum(f => f.Bytes.Length)) > 40 * 1024 * 1024)
                _chatAttachmentHistory.Remove(message);
    }

    private List<object> ChatInput()
    {
        var messages = new List<object>();
        var chars = 0;
        foreach (var m in _chat.Take(_chat.Count - 1).Reverse().Take(ChatLimit))
        {
            if (chars + m.Text.Length > 80_000 && messages.Count > 0) break;
            chars += m.Text.Length;
            var text = m.Text.ToString();
            if (_chatAttachmentHistory.TryGetValue(m.Text, out var files))
                messages.Add(new { role = m.Role, content = new object[] { new { type = "input_text", text } }.Concat(files.Select(file => file.Content())).ToArray() });
            else
            {
                if (_chatSentFiles.TryGetValue(m.Text, out var names) && names.Length > 0) text += "\n[Previous attachment names (contents unavailable): " + string.Join(", ", names) + "]";
                messages.Add(new { role = m.Role, content = text });
            }
        }
        messages.Reverse();
        return messages;
    }

    private void CancelPendingChatFiles() { _chatAttachmentEpoch++; _chatAttaching = false; _chatAttachmentError = null; }

    private void ClearChatAttachments()
    {
        CancelPendingChatFiles(); _chatAttachments.Clear(); _chatAttachmentHistory.Clear();
    }
}
