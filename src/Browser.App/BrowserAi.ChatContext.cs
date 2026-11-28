using Browser.Core;
using System.Text.Json;

namespace Browser.App;

public sealed partial class BrowserController
{
    private bool _chatUsePage = true;
    private (string Id, string Label, bool Enabled)? _publishedChatContext;

    private Tab? ChatPage() => _tabs.Tabs.FirstOrDefault(tab => tab.Id == _tabs.ActiveId && !tab.Private
        && (IsWebAddress(tab.Url) && !tab.Url.StartsWith("https://start.sol/", StringComparison.OrdinalIgnoreCase) || _pages.IsPdf(tab.Id)));

    private void PublishChatContext(bool force = false)
    {
        if (Chat?.IsOpen != true || _closingWindow) return;
        var page = AiReady ? ChatPage() : null;
        var context = (Id: page?.Id ?? "", Label: page is null ? "" : page.Title.Length > 0 ? page.Title : page.Url, Enabled: _chatUsePage);
        if (!force && context == _publishedChatContext) return;
        _publishedChatContext = context;
        Chat.Post(JsonSerializer.Serialize(new { @event = "chat.context", available = page is not null, title = context.Label, enabled = context.Enabled }));
    }
}
