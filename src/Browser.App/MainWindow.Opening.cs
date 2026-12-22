using Browser.Core;
using Microsoft.UI.Windowing;

namespace Browser.App;

// Premier lancement : Sol se prépare caché, centré sur le bureau, pendant que la scène d'ouverture joue au-dessus.
// Quoi qu'il arrive à la scène, la fenêtre finit toujours par s'afficher.
public sealed partial class MainWindow
{
    private readonly bool _playOpening = !App.StartupSettings.Onboarded && !AppPaths.Private && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private readonly TaskCompletionSource _interfaceShown = new(), _welcomeDrawn = new();
    private readonly TaskCompletionSource<bool> _sceneRaised = new();
    private Win32Interop.WinRect _openingArea;
    private bool _openingOnScreen, _openedCentered, _openingPlayed;
    private DesktopVeil? _veil;
    private OpeningScene? _scene;
    private WelcomeHost? _welcome;

    private void CenterForOpening()
    {
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var scale = Win32Interop.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var (x, y, width, height) = OpeningLayout.Window(work.X, work.Y, work.Width, work.Height, scale);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
        _openedCentered = true;
    }

    // Une fenêtre « cloaked » existe et se dessine, mais Windows ne la montre pas.
    private void Cloak(bool on)
    {
        var value = on ? 1 : 0;
        Win32Interop.DwmSetWindowAttribute(_hwnd, 13 /* DWMWA_CLOAK */, ref value, sizeof(int));
    }

    private void PrepareOpening()
    {
        Cloak(true);
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.None)?.WorkArea;
        // Hors de tout écran (bancs d'essai), la scène reste autour de la fenêtre au lieu de couvrir celui de l'utilisateur.
        var (corner, size) = (AppWindow.Position, AppWindow.Size);
        var (x, y, width, height) = work is { } w ? (w.X, w.Y, w.Width, w.Height) : (corner.X - 160, corner.Y - 60, size.Width + 320, size.Height + 120);
        _openingArea = new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
        _openingOnScreen = work is not null;
        _veil = new DesktopVeil(_openingArea);
    }

    private async Task PlayOpeningAsync()
    {
        try
        {
            await AdBlock.EnvironmentAsync().WaitAsync(TimeSpan.FromSeconds(15));
            _scene = await OpeningScene.CreateAsync(Path.Combine(AppContext.BaseDirectory, "ui"), _openingArea);
            Win32Interop.DwmGetWindowAttribute(_hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var window, 16);
            await _scene.ShowAsync(_openingArea, window, _openingOnScreen);
            _sceneRaised.TrySetResult(true);
            await Task.WhenAny(Task.WhenAll(_interfaceShown.Task, _welcomeDrawn.Task), Task.Delay(12000));
            DebugLog.Write($"opening.open shown={_interfaceShown.Task.IsCompleted} drawn={_welcomeDrawn.Task.IsCompleted}");
            await _scene.OpenAsync();
            Cloak(false);
            await Task.Delay(50); // Windows compose Sol sous la scène avant qu'il ne passe devant
            Win32Interop.SetForegroundWindow(_hwnd);
            _scene.StepBehind(_hwnd);
            _veil!.Lift(_scene.Handle);
            StartWelcome();
            await _scene.EndAsync();
        }
        catch (Exception error) { DebugLog.Write($"opening.failed {error.GetType().Name} {error.Message}"); }
        finally
        {
            _sceneRaised.TrySetResult(false);
            Cloak(false);
            _veil?.Lift(_hwnd);
            _scene?.Dispose();
            _scene = null;
            StartWelcome();
        }
    }

    private void StartWelcome()
    {
        _openingPlayed = true;
        if (_welcome is not { Opening: true } welcome) return;
        welcome.Opening = false;
        welcome.Post("""{"welcome":"open"}""");
    }

    // Configuration terminée : la fenêtre prend la place qu'elle aura à chaque lancement (plein écran ou agrandie).
    private void LeaveOpeningPlace()
    {
        if (!_openedCentered) return;
        _openedCentered = false;
        SetBrowserFullScreen(_settings.FullScreen, maximize: true);
    }
}
