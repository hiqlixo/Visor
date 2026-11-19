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

    /// <summary>
    /// Pixel físico de uma coordenada do mouse em DIPs, limitado a 0…<paramref name="size"/> − 1. O Windows
    /// manda a posição em pixels inteiros e o WPF divide pela escala; a volta (× escala) dá, por exemplo,
    /// 100,99999999999999 em vez de 101 em cerca de 15% das posições a 150% (e 175%, 225%, 300%), e o Floor
    /// puro caía no pixel de trás: as guias, a lupa e a seleção ficavam 1 px antes da ponta do ponteiro.
    /// </summary>
    public static int ToPixel(double dip, double scale, int size) =>
        Math.Clamp((int)Math.Floor(dip * scale + 1e-6), 0, size - 1);

    /// <summary>
    /// Pixel da imagem sob o pixel <paramref name="screen"/> da tela ampliada <paramref name="zoom"/> vezes em volta
    /// de <paramref name="anchor"/> (o Z segurado): cada pixel vira uma célula de <paramref name="zoom"/> ×
    /// <paramref name="zoom"/>, e a do anchor fica com o meio onde ele estava (o mouse não muda de pixel ao
    /// apertar o Z). Limitado a 0…<paramref name="size"/> − 1.
    /// </summary>
    public static int Unzoom(int screen, int anchor, int zoom, int size) =>
        Math.Clamp(anchor + (int)Math.Floor((screen - anchor + zoom / 2) / (double)zoom), 0, size - 1);

    /// <summary>Onde começa, na tela ampliada, a célula do pixel <paramref name="image"/> (o inverso de <see cref="Unzoom"/>).</summary>
    public static int Zoomed(int image, int anchor, int zoom) => anchor + (image - anchor) * zoom - zoom / 2;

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
