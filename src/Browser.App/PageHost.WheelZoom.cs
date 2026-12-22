using Microsoft.Web.WebView2.Core;

namespace Browser.App;

public sealed partial class PageHost
{
    public event Action<string, bool>? WheelZoomRequested;

    private readonly Dictionary<string, string> _birthScripts = new(); // par onglet : voir PageZoom.BirthScript

    private async Task SetBirthZoomAsync(string id, CoreWebView2 core)
    {
        try
        {
            void Forget() { if (_birthScripts.Remove(id, out var previous)) core.RemoveScriptToExecuteOnDocumentCreated(previous); }
            // Un appareil simulé a déjà ses dimensions exactes.
            if (_mode.ContainsKey(id) || PageZoom.BirthScript(container.XamlRoot?.RasterizationScale ?? 1) is not { } script) { Forget(); return; }
            var added = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            Forget(); // après l'attente : deux réglages rapprochés ne laissent qu'un script
            _birthScripts[id] = added;
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { /* vue fermée ou en veille : reposé à son retour */ }
    }

    private async Task WireWheelZoomAsync(CoreWebView2 core)
    {
        var prefix = "sol.wheel:" + FanKey + ":";
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "inject", "page-wheel.js"));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(script.Replace("__SOL_WHEEL_KEY__", FanKey));
        void Handle(CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.WebMessageAsJson.StartsWith('"')) return;
            var signal = e.TryGetWebMessageAsString();
            if (signal != prefix + "in" && signal != prefix + "out") return;
            var id = _views.FirstOrDefault(pair => pair.Value.CoreWebView2 == core).Key;
            if (id is null || !_visible.Contains(id) || IsPdf(id)) return;
            WheelZoomRequested?.Invoke(id, signal == prefix + "in");
        }
        core.WebMessageReceived += (_, e) => { if (e.Source == core.Source) Handle(e); };
        core.FrameCreated += (_, e) => e.Frame.WebMessageReceived += (_, message) => Handle(message);
    }
}
