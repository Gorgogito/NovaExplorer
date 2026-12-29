using System.Globalization;

namespace NovaExplorer.Core.Services;

/// <summary>Tamaño y posición de la ventana (unidades de WPF), guardados como texto en ajustes; no se sincronizan.</summary>
public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized)
{
    public const string Key = "window";

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Left};{Top};{Width};{Height};{(Maximized ? 1 : 0)}");

    public static WindowPlacement? Parse(string? text)
    {
        var p = (text ?? "").Split(';');
        var v = new double[4];
        if (p.Length != 5) return null;
        for (var i = 0; i < 4; i++)
            if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i])) return null;
        return v[2] > 0 && v[3] > 0 ? new(v[0], v[1], v[2], v[3], p[4] == "1") : null;
    }

    /// <summary>¿Queda a la vista una parte agarrable de la barra de título? (pudo desconectarse un monitor).</summary>
    public bool IsReachable(double screenLeft, double screenTop, double screenWidth, double screenHeight) =>
        Math.Min(Left + Width, screenLeft + screenWidth) - Math.Max(Left, screenLeft) >= 120
        && Top >= screenTop - 10 && Top <= screenTop + screenHeight - 60;
}
