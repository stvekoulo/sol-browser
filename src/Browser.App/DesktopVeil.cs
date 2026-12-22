namespace Browser.App;

/// <summary>
/// Voile noir du premier lancement : il assombrit le bureau dès le clic, puis le rallume derrière Sol. Il vit sur son
/// propre fil, pour rester fluide pendant que le fil de l'interface construit la fenêtre.
/// </summary>
internal sealed class DesktopVeil
{
    private const int Darkest = 230; // sur 255 : le bureau se devine encore
    private const int Popup = unchecked((int)0x80000000), BlackRectangle = 0x4;
    private const int TopMost = 0x8, ClickThrough = 0x20, ToolWindow = 0x80, Layered = 0x80000, NoActivate = 0x8000000;

    private volatile bool _lift;
    private nint _behind;

    public DesktopVeil(Win32Interop.WinRect area) => new Thread(() => Run(area)) { IsBackground = true, Name = "Voile d'ouverture" }.Start();

    /// <summary>Passe derrière cette fenêtre et rallume doucement le bureau. Sans effet après le premier appel.</summary>
    public void Lift(nint behind)
    {
        if (_lift) return;
        _behind = behind;
        _lift = true;
    }

    private void Run(Win32Interop.WinRect area)
    {
        var hwnd = Win32Interop.CreateWindowEx(TopMost | ClickThrough | ToolWindow | Layered | NoActivate, "Static", "", Popup | BlackRectangle,
            area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0, 0, 0, 0);
        if (hwnd == 0) return;
        Win32Interop.SetLayeredWindowAttributes(hwnd, 0, 0, 2);
        Win32Interop.ShowWindow(hwnd, 8 /* SW_SHOWNA */);
        Fade(hwnd, 0, Darkest, 1100);
        while (!_lift) Breathe();
        if (_behind != 0) Win32Interop.SetWindowPos(hwnd, _behind, 0, 0, 0, 0, 0x13 /* même place, même taille, sans prendre le focus */);
        Fade(hwnd, Darkest, Darkest, 800);
        Fade(hwnd, Darkest, 0, 2200);
        Win32Interop.DestroyWindow(hwnd);
    }

    private static void Fade(nint hwnd, int from, int to, double milliseconds)
    {
        var start = Environment.TickCount64;
        double share;
        do
        {
            share = Math.Min(1, (Environment.TickCount64 - start) / milliseconds);
            Win32Interop.SetLayeredWindowAttributes(hwnd, 0, (byte)(from + (to - from) * share * share * (3 - 2 * share)), 2 /* LWA_ALPHA */);
            Breathe();
        } while (share < 1);
    }

    // Répond aux messages de Windows, puis attend l'image suivante.
    private static void Breathe()
    {
        while (Win32Interop.PeekMessage(out var message, 0, 0, 0, 1)) Win32Interop.DispatchMessage(ref message);
        Thread.Sleep(12);
    }
}
