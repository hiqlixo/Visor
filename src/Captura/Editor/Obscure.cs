using Captura.Capture;

namespace Captura.Editor;

/// <summary>
/// O desfoque e o "só o texto" da ferramenta de esconder dados (P). Pixels em BGRA, linha a linha.
/// </summary>
internal static class Obscure
{
    /// <summary>Soma das diferenças de R, G e B a partir da qual um pixel deixa de contar como fundo.</summary>
    private const int ForegroundTolerance = 60;

    /// <summary>Fração da região que a cor do fundo precisa ocupar para o "só o texto" valer; abaixo disso, tudo conta.</summary>
    private const double BackgroundShare = 0.3;

    /// <summary>
    /// Desfoque da região: três passadas de média em cada direção, quase um gaussiano. Os pixels em
    /// volta entram na conta, então a borda não fica dura. Com <paramref name="textOnly"/>, só o que
    /// não é fundo (e um pouco em volta, com transição suave) fica borrado.
    /// </summary>
    /// <param name="blurred">A imagem inteira já desfocada com este raio (do cache), ou null para desfocar só em volta da região.</param>
    public static byte[] Blur(byte[] source, int width, int height, PixelRect region, int radius, bool textOnly, byte[]? blurred = null)
    {
        radius = Math.Max(1, radius);
        PixelRect work;
        if (blurred is null)
        {
            var reach = radius * 3;
            work = PixelRect.FromEdges(region.X - reach, region.Y - reach, region.Right + reach, region.Bottom + reach)
                .Intersect(new PixelRect(0, 0, width, height));
            blurred = BlurAll(source, width, work, radius);
        }
        else
        {
            work = new PixelRect(0, 0, width, height);
        }

        var alpha = textOnly && Foreground(source, width, region) is { } mask ? Feather(mask, region.Width, region.Height, radius) : null;
        var output = new byte[region.Width * region.Height * 4];
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var o = (y * region.Width + x) * 4;
                var b = ((region.Y - work.Y + y) * work.Width + region.X - work.X + x) * 4;
                var original = ((region.Y + y) * width + region.X + x) * 4;
                var a = alpha?[y * region.Width + x] ?? 1f;
                for (var c = 0; c < 3; c++)
                    output[o + c] = (byte)Math.Round(source[original + c] * (1 - a) + blurred[b + c] * a);
                output[o + 3] = 255;
            }
        }
        return output;
    }

    /// <summary>A parte <paramref name="work"/> da imagem desfocada (BGRA, do tamanho dela).</summary>
    public static byte[] BlurAll(byte[] source, int width, PixelRect work, int radius)
    {
        int ww = work.Width, wh = work.Height;
        var output = new byte[ww * wh * 4];
        var plane = new int[ww * wh];
        for (var c = 0; c < 3; c++)
        {
            for (var y = 0; y < wh; y++)
            {
                var row = ((work.Y + y) * width + work.X) * 4 + c;
                for (var x = 0; x < ww; x++)
                    plane[y * ww + x] = source[row + x * 4];
            }
            for (var pass = 0; pass < 3; pass++)
            {
                BoxRows(plane, ww, wh, radius);
                BoxColumns(plane, ww, wh, radius);
            }
            for (var i = 0; i < plane.Length; i++)
                output[i * 4 + c] = (byte)plane[i];
        }
        return output;
    }

    /// <summary>
    /// Os pixels da região que não são o fundo (a cor mais comum nela): letras, ícones, traços. Null
    /// quando nenhuma cor domina (foto, degradê): aí não dá para separar, e a região inteira conta.
    /// </summary>
    public static bool[]? Foreground(byte[] source, int width, PixelRect region)
    {
        int w = region.Width, h = region.Height;
        static int Key(byte[] s, int i) => s[i] >> 3 | (s[i + 1] >> 3) << 5 | (s[i + 2] >> 3) << 10;
        var counts = new int[1 << 15];
        for (var y = 0; y < h; y++)
        {
            var row = ((region.Y + y) * width + region.X) * 4;
            for (var x = 0; x < w; x++)
                counts[Key(source, row + x * 4)]++;
        }
        var top = 0;
        for (var k = 1; k < counts.Length; k++)
        {
            if (counts[k] > counts[top])
                top = k;
        }
        if (counts[top] < w * h * BackgroundShare)
            return null;

        long b = 0, g = 0, r = 0;
        for (var y = 0; y < h; y++)
        {
            var row = ((region.Y + y) * width + region.X) * 4;
            for (var x = 0; x < w; x++)
            {
                var i = row + x * 4;
                if (Key(source, i) != top)
                    continue;
                b += source[i];
                g += source[i + 1];
                r += source[i + 2];
            }
        }
        var n = counts[top];
        int bb = (int)(b / n), bg = (int)(g / n), br = (int)(r / n);
        var mask = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            var row = ((region.Y + y) * width + region.X) * 4;
            for (var x = 0; x < w; x++)
            {
                var i = row + x * 4;
                mask[y * w + x] = Math.Abs(source[i] - bb) + Math.Abs(source[i + 1] - bg) + Math.Abs(source[i + 2] - br) > ForegroundTolerance;
            }
        }
        return mask;
    }

    /// <summary>
    /// A máscara espalhada por <paramref name="radius"/> e com a borda suave (0 a 1 por pixel). Basta
    /// um traço fino de letra por perto para o pixel ficar todo borrado: só a beirada da mancha é parcial.
    /// Antes a mancha era a média da máscara (vezes 16): um traço de 1 px ou um "1" sozinho cobria pouco
    /// da janela e continuava com metade ou mais do contraste, legível.
    /// </summary>
    private static float[] Feather(bool[] mask, int w, int h, int radius)
    {
        // Engorda: qualquer pixel de letra a até radius pixels conta (a média da janela passa de zero).
        var plane = new int[w * h];
        for (var i = 0; i < plane.Length; i++)
            plane[i] = mask[i] ? 1 << 20 : 0;
        BoxRows(plane, w, h, radius);
        BoxColumns(plane, w, h, radius);
        // Borda suave por fora: até metade do raio da letra fica tudo borrado; depois vai sumindo.
        for (var i = 0; i < plane.Length; i++)
            plane[i] = plane[i] > 0 ? 255 : 0;
        var soft = Math.Max(1, radius / 2);
        BoxRows(plane, w, h, soft);
        BoxColumns(plane, w, h, soft);
        var alpha = new float[w * h];
        for (var i = 0; i < alpha.Length; i++)
            alpha[i] = plane[i] / 255f;
        return alpha;
    }

    /// <summary>Média de cada pixel com os <paramref name="r"/> de cada lado na linha (a borda se repete).</summary>
    private static void BoxRows(int[] plane, int w, int h, int r)
    {
        var line = new int[w];
        var size = 2 * r + 1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            Array.Copy(plane, row, line, 0, w);
            long sum = 0;
            for (var i = -r; i <= r; i++)
                sum += line[Math.Clamp(i, 0, w - 1)];
            for (var x = 0; x < w; x++)
            {
                plane[row + x] = (int)((sum + size / 2) / size);
                sum += line[Math.Min(x + r + 1, w - 1)] - line[Math.Max(x - r, 0)];
            }
        }
    }

    private static void BoxColumns(int[] plane, int w, int h, int r)
    {
        var column = new int[h];
        var size = 2 * r + 1;
        for (var x = 0; x < w; x++)
        {
            for (var y = 0; y < h; y++)
                column[y] = plane[y * w + x];
            long sum = 0;
            for (var i = -r; i <= r; i++)
                sum += column[Math.Clamp(i, 0, h - 1)];
            for (var y = 0; y < h; y++)
            {
                plane[y * w + x] = (int)((sum + size / 2) / size);
                sum += column[Math.Min(y + r + 1, h - 1)] - column[Math.Max(y - r, 0)];
            }
        }
    }
}
