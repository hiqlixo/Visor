using Captura.Capture;

namespace Captura.Editor;

/// <summary>
/// Borracha inteligente: apaga uma região preenchendo com o fundo em volta dela. Se a borda
/// for quase toda de uma cor (texto sobre fundo liso, o caso comum), usa essa cor; se não,
/// mistura as cores das bordas opostas, o que acompanha degradês. Pixels em BGRA.
/// </summary>
internal static class Eraser
{
    /// <summary>Soma das diferenças de R, G e B até a qual uma cor da borda conta como "a mesma".</summary>
    public const int Tolerance = 24;

    /// <summary>Fração da borda que precisa ser da mesma cor para preencher liso.</summary>
    public const double SolidShare = 0.6;

    public static byte[] Fill(byte[] source, int width, int height, PixelRect region)
    {
        int w = region.Width, h = region.Height;
        uint At(int x, int y)
        {
            var i = (y * width + x) * 4;
            return (uint)(source[i] | source[i + 1] << 8 | source[i + 2] << 16);
        }

        // A borda é a linha/coluna logo fora da região; lados encostados na imagem não têm.
        var top = region.Y > 0 ? Enumerable.Range(0, w).Select(x => At(region.X + x, region.Y - 1)).ToArray() : null;
        var bottom = region.Bottom < height ? Enumerable.Range(0, w).Select(x => At(region.X + x, region.Bottom)).ToArray() : null;
        var left = region.X > 0 ? Enumerable.Range(0, h).Select(y => At(region.X - 1, region.Y + y)).ToArray() : null;
        var right = region.Right < width ? Enumerable.Range(0, h).Select(y => At(region.Right, region.Y + y)).ToArray() : null;

        uint[] ring = [.. top ?? [], .. bottom ?? [], .. left ?? [], .. right ?? []];
        if (ring.Length == 0)
        {
            // A região é a imagem inteira: sem borda, usa a cor mais comum dela mesma.
            ring = [.. Enumerable.Range(0, w * h).Select(i => At(region.X + i % w, region.Y + i / w))];
        }
        var median = Median(ring);
        var solid = ring.Count(c => Close(c, median)) >= ring.Length * SolidShare;
        var horizontal = left is not null && right is not null;
        var vertical = top is not null && bottom is not null;

        var output = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                uint color;
                if (solid || !(horizontal || vertical))
                {
                    color = median;
                }
                else
                {
                    var across = horizontal ? Mix(left![y], right![y], (x + 0.5) / w) : (uint?)null;
                    var down = vertical ? Mix(top![x], bottom![x], (y + 0.5) / h) : (uint?)null;
                    color = across is uint a && down is uint d ? Mix(a, d, 0.5) : across ?? down!.Value;
                }
                var o = (y * w + x) * 4;
                output[o] = (byte)color;
                output[o + 1] = (byte)(color >> 8);
                output[o + 2] = (byte)(color >> 16);
                output[o + 3] = 255;
            }
        }
        return output;
    }

    internal static uint Median(uint[] colors)
    {
        static byte Channel(uint[] colors, int shift)
        {
            var values = colors.Select(c => (byte)(c >> shift)).ToArray();
            Array.Sort(values);
            return values[values.Length / 2];
        }
        return Channel(colors, 0) | (uint)Channel(colors, 8) << 8 | (uint)Channel(colors, 16) << 16;
    }

    internal static bool Close(uint a, uint b) =>
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) +
        Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) +
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= Tolerance;

    private static uint Mix(uint a, uint b, double t)
    {
        uint Channel(int shift) => (uint)Math.Round(((a >> shift) & 0xFF) * (1 - t) + ((b >> shift) & 0xFF) * t) << shift;
        return Channel(0) | Channel(8) | Channel(16);
    }
}
