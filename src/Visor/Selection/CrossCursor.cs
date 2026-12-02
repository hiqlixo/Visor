using System.IO;
using System.Windows.Input;
using Visor.Infrastructure;
using Visor.Native;

namespace Visor.Selection;

/// <summary>
/// O ponteiro da seleção: uma cruz própria, de linha ímpar e com o ponto do mouse no pixel do meio, como as
/// guias e a régua. A do Windows (a IDC_CROSS embutida no user32, 32 × 32) tem linhas de 2 px com o ponto no
/// segundo: cobria o pixel do mouse e o da esquerda (e o de cima), e ficava meio pixel ao lado da guia
/// (conferido em 19/11/2026 no PC do usuário, a 100%; nas outras escalas o Windows estica a mesma cruz e o
/// erro muda, de 0,5 a 3,5 px).
/// </summary>
internal static class CrossCursor
{
    private static readonly Dictionary<int, Cursor> Cache = [];

    /// <summary>Cursor para um monitor com a escala dada, do tamanho que o Windows usa nela para os ponteiros.</summary>
    public static Cursor For(double scale)
    {
        var size = SizeFor(scale);
        lock (Cache)
        {
            if (Cache.TryGetValue(size, out var cached))
                return cached;
            Cursor cursor;
            try
            {
                using var stream = new MemoryStream(Build(size));
                cursor = new Cursor(stream); // tamanho real do arquivo: o WPF não estica sem scaleWithDpi
            }
            catch (Exception ex)
            {
                Log.Error($"Cruz da seleção ({size} px) não carregou; fica a do Windows", ex);
                cursor = Cursors.Cross;
            }
            Cache[size] = cursor;
            return cursor;
        }
    }

    /// <summary>SM_CXCURSOR na escala (32 a 100% e 125%, 48 a 150% e 175%, 64 a 200%), que acompanha o tamanho do ponteiro do Windows.</summary>
    private static int SizeFor(double scale)
    {
        var size = 0;
        try
        {
            size = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SmCxCursor, (uint)Math.Round(96 * scale));
        }
        catch (EntryPointNotFoundException)
        {
        }
        if (size <= 0)
            size = (int)Math.Round(32 * scale);
        return Math.Clamp(size, 16, 256);
    }

    /// <summary>Ponto do mouse dentro da imagem (x = y): o pixel das duas linhas escuras.</summary>
    internal static int Hotspot(int size) => size / 2 - 1;

    /// <summary>
    /// Um .cur com uma imagem de 32 bits: linha preta de 1 px (a da guia é clara, então a cruz aparece por
    /// cima dela) com contorno branco, para ver em fundo claro e escuro. Braços de ~⅔ do lado, como os da do Windows.
    /// </summary>
    internal static byte[] Build(int size)
    {
        var c = Hotspot(size);
        var halo = Math.Max(1, size / 32);
        var arm = (int)Math.Round(size * 11 / 32.0);
        var pixels = new byte[size * size * 4]; // BGRA, de cima para baixo
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                int dx = Math.Abs(x - c), dy = Math.Abs(y - c);
                var dark = (dx == 0 && dy <= arm) || (dy == 0 && dx <= arm);
                var light = (dx <= halo && dy <= arm + halo) || (dy <= halo && dx <= arm + halo);
                if (!dark && !light)
                    continue;
                var i = (y * size + x) * 4;
                var shade = dark ? (byte)0 : (byte)255;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = shade;
                pixels[i + 3] = 255;
            }
        }
        return Encode(pixels, size, c, c);
    }

    /// <summary>Um .cur de uma imagem quadrada de 32 bits (BGRA de cima para baixo, alfa direto) com o ponto do mouse dado.</summary>
    internal static byte[] Encode(byte[] pixels, int size, int hotX, int hotY)
    {
        var stride = size * 4;
        var maskStride = (size + 31) / 32 * 4;
        var imageBytes = 40 + stride * size + maskStride * size;
        using var output = new MemoryStream();
        using var w = new BinaryWriter(output);
        // ICONDIR + ICONDIRENTRY (num .cur, os campos de planos e bits são o ponto do mouse)
        w.Write((ushort)0);
        w.Write((ushort)2);
        w.Write((ushort)1);
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((ushort)hotX);
        w.Write((ushort)hotY);
        w.Write(imageBytes);
        w.Write(22);
        // BITMAPINFOHEADER: a altura conta a imagem e a máscara
        w.Write(40);
        w.Write(size);
        w.Write(size * 2);
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(0);
        w.Write(stride * size + maskStride * size);
        w.Write(0);
        w.Write(0);
        w.Write(0);
        w.Write(0);
        for (var y = size - 1; y >= 0; y--) // o DIB vai de baixo para cima
            w.Write(pixels, y * stride, stride);
        // Máscara AND: 1 onde é transparente (vale para quem ignora o alfa)
        var row = new byte[maskStride];
        for (var y = size - 1; y >= 0; y--)
        {
            Array.Clear(row);
            for (var x = 0; x < size; x++)
            {
                if (pixels[(y * size + x) * 4 + 3] == 0)
                    row[x / 8] |= (byte)(0x80 >> (x % 8));
            }
            w.Write(row);
        }
        w.Flush();
        return output.ToArray();
    }
}
