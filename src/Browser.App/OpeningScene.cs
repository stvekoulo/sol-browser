using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Browser.App;

/// <summary>
/// Scène du premier lancement (ui/opening.html) : une fenêtre transparente posée sur le bureau, le temps de l'ouverture.
/// Elle montre la goutte de couleur pendant que Sol se prépare, l'ouvre à la place exacte de la fenêtre, joue le son,
/// puis disparaît. Elle a son propre processus de rendu : Sol peut démarrer sans la faire saccader.
/// </summary>
internal sealed class OpeningScene : IDisposable
{
    private const string Origin = "https://opening.navigateur/";
    private const int Popup = unchecked((int)0x80000000), TopMost = 0x8, ToolWindow = 0x80, NoRedirectionBitmap = 0x200000;

    private readonly Dictionary<string, TaskCompletionSource> _words = new();
    private nint _hwnd;
    private CoreWebView2Controller? _view;
    private CoreWebView2? _core; // gardé en champ : libéré par le ramasse-miettes, il n'entendrait plus la page

    /// <summary>Prépare la scène, encore invisible. <paramref name="area"/> : la surface couverte, en pixels de l'écran.</summary>
    public static async Task<OpeningScene> CreateAsync(string uiFolder, Win32Interop.WinRect area)
    {
        var scene = new OpeningScene();
        try { await scene.LoadAsync(uiFolder, area); return scene; }
        catch { scene.Dispose(); throw; }
    }

    private async Task LoadAsync(string uiFolder, Win32Interop.WinRect area)
    {
        int width = area.Right - area.Left, height = area.Bottom - area.Top;
        // Sans surface propre, la fenêtre ne montre que ce que la page dessine : le bureau reste visible dessous.
        _hwnd = Win32Interop.CreateWindowEx(TopMost | ToolWindow | NoRedirectionBitmap, "Static", "Sol", Popup, area.Left, area.Top, width, height, 0, 0, 0, 0);
        if (_hwnd == 0) throw new InvalidOperationException("Fenêtre d'ouverture refusée par Windows.");
        var environment = await AdBlock.EnvironmentAsync();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = "SolInterface";
        _view = await environment.CreateCoreWebView2ControllerAsync(CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)_hwnd), options);
        _view.DefaultBackgroundColor = Microsoft.UI.Colors.Transparent;
        _view.Bounds = new Windows.Foundation.Rect(0, 0, width, height);
        var core = _core = _view.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping("opening.navigateur", uiFolder, CoreWebView2HostResourceAccessKind.Deny);
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.Ordinal)) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += (_, e) =>
        {
            DebugLog.Write($"opening.word {e.TryGetWebMessageAsString()}");
            Word(e.TryGetWebMessageAsString()).TrySetResult();
        };
        core.Navigate(Origin + "opening.html");
        // « failed » : pas d'accélération graphique, donc pas de dégradé vivant.
        if (await Task.WhenAny(Word("ready").Task, Word("failed").Task, Task.Delay(5000)) != Word("ready").Task)
            throw new TimeoutException("La scène d'ouverture ne s'est pas préparée.");
    }

    /// <summary>La goutte apparaît au centre de la future fenêtre.</summary>
    public async Task ShowAsync(Win32Interop.WinRect area, Win32Interop.WinRect window, bool takeFocus)
    {
        _view!.IsVisible = false;
        Win32Interop.ShowWindow(_hwnd, 8 /* SW_SHOWNA */);
        _view.IsVisible = true; // créée dans une fenêtre cachée, la page ne s'animerait pas sans ce signal
        if (takeFocus)
        {
            Win32Interop.SetForegroundWindow(_hwnd);
            _view.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); // Échap abrège l'attente
        }
        Post(new
        {
            opening = "place", x = window.Left - area.Left, y = window.Top - area.Top,
            width = window.Right - window.Left, height = window.Bottom - window.Top,
            radius = Environment.OSVersion.Version.Build >= 22000 ? 8 : 0, // coins arrondis de Windows 11
        });
        await HeardAsync("live", 2000);
        await _core!.CallDevToolsProtocolMethodAsync("Runtime.evaluate", """{"expression":"solSound()","userGesture":true}""");
    }

    /// <summary>La goutte s'ouvre jusqu'aux bords de la fenêtre. Rend la main quand elle la couvre exactement.</summary>
    public Task OpenAsync() { Post(new { opening = "open" }); return HeardAsync("opened", 8000); }

    public nint Handle => _hwnd;

    /// <summary>Laisse la fenêtre de Sol passer devant : elle montre la même image au même instant.</summary>
    public void StepBehind(nint window) => Win32Interop.SetWindowPos(_hwnd, window, 0, 0, 0, 0, 0x13 /* même place, même taille, sans prendre le focus */);

    /// <summary>La lueur s'éteint, la scène disparaît, et le son finit seul.</summary>
    public async Task EndAsync()
    {
        await Task.Delay(1000);
        Post(new { opening = "leave" });
        Win32Interop.ShowWindow(_hwnd, 0);
        await HeardAsync("silent", 20000);
    }

    private TaskCompletionSource Word(string word)
    {
        if (!_words.TryGetValue(word, out var heard)) _words[word] = heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return heard;
    }

    private Task HeardAsync(string word, int milliseconds) => Task.WhenAny(Word(word).Task, Task.Delay(milliseconds));

    private void Post(object order) => _core?.PostWebMessageAsJson(JsonSerializer.Serialize(order));

    public void Dispose()
    {
        _core = null;
        _view?.Close();
        _view = null;
        if (_hwnd != 0) Win32Interop.DestroyWindow(_hwnd);
        _hwnd = 0;
    }
}
