using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Infrastructure;
using Visor.Selection;

namespace Visor.Ink;

/// <summary>
/// O ponteiro do modo de desenho: um ponto da cor e da espessura da caneta (o que 1 a 6 e a roda mudam), com um
/// anel de contraste para aparecer em qualquer fundo. O ponto do mouse é o meio do ponto, onde o risco começa.
/// </summary>
internal static class InkCursor
{
    private static readonly Dictionary<(Color, int), Cursor> Cache = [];

    /// <param name="diameter">Em pixels do monitor (a espessura do risco).</param>
    public static Cursor For(Color color, double diameter)
    {
        var key = (color, (int)Math.Round(diameter * 2));
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
            Cursor cursor;
            try
            {
                using var stream = new MemoryStream(Build(color, diameter, out _));
                cursor = new Cursor(stream);
            }
            catch (Exception ex)
            {
                Log.Error("Ponteiro do desenho na tela não carregou; fica a caneta do Windows", ex);
                cursor = Cursors.Pen;
            }
            Cache[key] = cursor;
            return cursor;
        }
    }

    /// <summary>O .cur; <paramref name="size"/> é o lado da imagem (o ponto do mouse fica em size / 2).</summary>
    internal static byte[] Build(Color color, double diameter, out int size)
    {
        var pixels = Pixels(color, diameter, out size);
        return CrossCursor.Encode(pixels, size, size / 2, size / 2);
    }

    /// <summary>A imagem do ponteiro: BGRA de cima para baixo, alfa direto.</summary>
    internal static byte[] Pixels(Color color, double diameter, out int size)
    {
        var r = Math.Max(diameter, 3) / 2;
        const double ring = 1.5;
        size = Math.Clamp((int)Math.Ceiling(2 * (r + ring + 1)) | 1, 15, 255); // ímpar: o meio é um pixel
        var hot = size / 2;
        var light = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255 > 0.6;
        var edge = light ? (byte)0x21 : (byte)0xFF;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var d = Math.Sqrt((x - hot) * (x - hot) + (y - hot) * (y - hot));
                var fill = Math.Clamp(r - d + 0.5, 0, 1);
                var all = Math.Clamp(r + ring - d + 0.5, 0, 1);
                if (all <= 0)
                    continue;
                var i = (y * size + x) * 4;
                // A cor por cima do anel; o alfa do .cur é direto (não multiplicado).
                pixels[i] = Mix(color.B, edge, fill, all);
                pixels[i + 1] = Mix(color.G, edge, fill, all);
                pixels[i + 2] = Mix(color.R, edge, fill, all);
                pixels[i + 3] = (byte)Math.Round(all * 255);
            }
        }
        return pixels;
    }

    private static byte Mix(byte pen, byte edge, double fill, double all) =>
        (byte)Math.Round((pen * fill + edge * (all - fill)) / all);
}
