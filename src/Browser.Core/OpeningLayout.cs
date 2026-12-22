namespace Browser.Core;

/// <summary>Place de la fenêtre au tout premier lancement : centrée, le bureau reste visible autour.</summary>
public static class OpeningLayout
{
    /// <summary>Dans l'espace de travail donné, en pixels de l'écran ; <paramref name="scale"/> est l'échelle de Windows.</summary>
    public static (int X, int Y, int Width, int Height) Window(int x, int y, int width, int height, double scale)
    {
        // Assez grande pour les étapes de configuration (1000 × 680), jamais plus de 90 % de l'écran.
        var w = (int)Math.Round(Math.Min(width * .9, Math.Max(width * .71, 1000 * scale)));
        var h = (int)Math.Round(Math.Min(height * .9, Math.Max(height * .68, 680 * scale)));
        return (x + (width - w) / 2, y + (height - h) / 2, w, h);
    }
}
