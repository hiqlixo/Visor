using Captura.Capture;

namespace Captura.Editor;

/// <summary>
/// Ctrl + clique com uma ferramenta de caixa (como o Cmd + clique do Shottr): acha a área de uma cor só em volta
/// do clique (um botão, um campo, o fundo de um cartão) e devolve o retângulo que a contém. É um preenchimento
/// por linhas a partir do pixel clicado, comparando com a cor dele (não com o vizinho, senão um degradê vazava
/// para a tela toda); o que fica dentro dela com outra cor (o texto do botão) não atrapalha. Sem limite de
/// tamanho, como no Shottr 1.10: um fundo de 4K leva uns 50 ms. Pixels em BGRA.
/// </summary>
internal static class SolidArea
{
    /// <summary>Soma das diferenças de B, G e R até a qual o pixel conta como da mesma cor (como na régua e na borracha).</summary>
    public const int Tolerance = 24;

    /// <summary>O retângulo da área de uma cor que contém (x, y), dentro de <paramref name="within"/>; null se o ponto está fora.</summary>
    public static PixelRect? Find(ImagePixels pixels, int x, int y, PixelRect within)
    {
        within = within.Intersect(pixels.Full);
        if (within.IsEmpty || !within.Contains(x, y))
            return null;
        var bgra = pixels.Bgra;
        var stride = pixels.Width;
        var seed = (y * stride + x) * 4;
        int b0 = bgra[seed], g0 = bgra[seed + 1], r0 = bgra[seed + 2], a0 = bgra[seed + 3];
        var alpha = pixels.HasAlpha;

        bool Same(int px, int py)
        {
            var i = (py * stride + px) * 4;
            return Math.Abs(bgra[i] - b0) + Math.Abs(bgra[i + 1] - g0) + Math.Abs(bgra[i + 2] - r0) <= Tolerance
                && (!alpha || Math.Abs(bgra[i + 3] - a0) <= Tolerance);
        }

        int w = within.Width, h = within.Height;
        var seen = new bool[w * h];
        int left = x, right = x, top = y, bottom = y;
        var pending = new Stack<(int X, int Y)>();
        pending.Push((x, y));
        while (pending.Count > 0)
        {
            var (px, py) = pending.Pop();
            if (seen[(py - within.Y) * w + px - within.X] || !Same(px, py))
                continue;
            // A faixa inteira da linha, para os dois lados.
            var x0 = px;
            while (x0 > within.X && !seen[(py - within.Y) * w + x0 - 1 - within.X] && Same(x0 - 1, py))
                x0--;
            var x1 = px;
            while (x1 < within.Right - 1 && !seen[(py - within.Y) * w + x1 + 1 - within.X] && Same(x1 + 1, py))
                x1++;
            for (var i = x0; i <= x1; i++)
                seen[(py - within.Y) * w + i - within.X] = true;
            left = Math.Min(left, x0);
            right = Math.Max(right, x1);
            top = Math.Min(top, py);
            bottom = Math.Max(bottom, py);
            // As linhas de cima e de baixo: um ponto de partida por trecho que ainda pode ser da área.
            foreach (var ny in (ReadOnlySpan<int>)[py - 1, py + 1])
            {
                if (ny < within.Y || ny >= within.Bottom)
                    continue;
                var inside = false;
                for (var i = x0; i <= x1; i++)
                {
                    var open = !seen[(ny - within.Y) * w + i - within.X] && Same(i, ny);
                    if (open && !inside)
                        pending.Push((i, ny));
                    inside = open;
                }
            }
        }
        return PixelRect.FromEdges(left, top, right + 1, bottom + 1);
    }
}
