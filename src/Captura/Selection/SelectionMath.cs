using Captura.Capture;

namespace Captura.Selection;

/// <summary>Contas da seleção, separadas da interface para poderem ser testadas.</summary>
internal static class SelectionMath
{
    /// <summary>
    /// Retângulo que inclui os dois pixels (o do clique e o atual): arrastar do pixel 100 ao
    /// 199 dá exatamente 100 px. Com <paramref name="square"/>, o lado menor acompanha o maior.
    /// </summary>
    public static PixelRect FromPixels(int x0, int y0, int x1, int y1, bool square = false)
    {
        if (square)
        {
            var side = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            x1 = x1 >= x0 ? x0 + side : x0 - side;
            y1 = y1 >= y0 ? y0 + side : y0 - side;
        }
        return PixelRect.FromEdges(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1) + 1, Math.Max(y0, y1) + 1);
    }

    /// <summary>Quanto dá para deslocar o retângulo sem sair dos limites (que precisam contê-lo).</summary>
    public static (int Dx, int Dy) ClampMove(PixelRect rect, int dx, int dy, PixelRect bounds) =>
        (Math.Clamp(dx, bounds.X - rect.X, bounds.Right - rect.Right),
         Math.Clamp(dy, bounds.Y - rect.Y, bounds.Bottom - rect.Bottom));

    /// <summary>Posição de um painel ao lado do cursor (abaixo e à direita), virando de lado perto das bordas.</summary>
    public static (int X, int Y) PlaceBeside(int x, int y, int width, int height, int gap, PixelRect bounds)
    {
        var left = x + gap + width <= bounds.Right ? x + gap : x - gap - width;
        var top = y + gap + height <= bounds.Bottom ? y + gap : y - gap - height;
        return (Math.Max(bounds.X, left), Math.Max(bounds.Y, top));
    }

    /// <summary>A janela mais acima que contém o ponto, ou null.</summary>
    public static WindowInfo? WindowAt(IReadOnlyList<WindowInfo> windows, int x, int y) =>
        windows.FirstOrDefault(w => w.Bounds.Contains(x, y));
}
