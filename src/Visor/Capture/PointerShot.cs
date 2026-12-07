using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Infrastructure;
using static Visor.Native.NativeMethods;

namespace Visor.Capture;

/// <summary>
/// O ponteiro do mouse como estava no instante do atalho: a imagem dele (BGRA com transparência, só a parte que
/// aparece), onde ela fica (<see cref="X"/>, <see cref="Y"/>: o canto de cima à esquerda) e o ponto do clique dentro
/// dela (<see cref="HotX"/>, <see cref="HotY"/>). Na tela congelada, em pixels da área de trabalho virtual; depois de
/// <see cref="Within"/>, em pixels da captura. O BitBlt nunca traz o ponteiro: é com isto que ele entra (o editor
/// liga e desliga, e as configurações podem pôr direto na captura).
/// </summary>
internal sealed record PointerShot(BitmapSource Image, int X, int Y, int HotX, int HotY)
{
    public int Width => Image.PixelWidth;

    public int Height => Image.PixelHeight;

    /// <summary>
    /// O ponteiro de agora, ou null (escondido, como ao digitar ou com toque, ou se o Windows não deixar ler). Os
    /// pixels da tela (<paramref name="screen"/>, BGRA de <paramref name="bounds"/>) servem para os ponteiros que
    /// invertem as cores (a barra de texto do esquema clássico): ali eles ficam com o inverso do que estava embaixo.
    /// </summary>
    public static PointerShot? Take(byte[]? screen = null, PixelRect bounds = default)
    {
        try
        {
            var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            if (!GetCursorInfo(ref info) || (info.Flags & CursorShowing) == 0 || info.Cursor == IntPtr.Zero)
                return null;
            if (!GetIconInfo(info.Cursor, out var icon))
                return null;
            int width, height;
            try
            {
                // Com a imagem colorida, o tamanho dela; só a máscara (ponteiro de duas cores), metade da altura.
                if (icon.Color != IntPtr.Zero && GetObject(icon.Color, Marshal.SizeOf<GdiBitmap>(), out var color) != 0)
                    (width, height) = (color.Width, color.Height);
                else if (icon.Mask != IntPtr.Zero && GetObject(icon.Mask, Marshal.SizeOf<GdiBitmap>(), out var mask) != 0)
                    (width, height) = (mask.Width, mask.Height / 2);
                else
                    return null;
            }
            finally
            {
                // O GetIconInfo cria cópias dos bitmaps; sem apagar, vazam.
                if (icon.Mask != IntPtr.Zero)
                    DeleteObject(icon.Mask);
                if (icon.Color != IntPtr.Zero)
                    DeleteObject(icon.Color);
            }
            if (width is <= 0 or > 512 || height is <= 0 or > 512)
                return null;
            var onBlack = Draw(info.Cursor, width, height, 0x00);
            var onWhite = Draw(info.Cursor, width, height, 0xFF);
            if (onBlack is null || onWhite is null)
                return null;
            var left = info.Position.X - icon.HotspotX;
            var top = info.Position.Y - icon.HotspotY;
            var under = screen is null ? null : Under(screen, bounds, left, top, width, height);
            return FromRenders(onBlack, onWhite, under, width, height, left, top, icon.HotspotX, icon.HotspotY);
        }
        catch (Exception ex)
        {
            Log.Warn($"Não deu para ler o ponteiro do mouse: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// O ponteiro desenhado (BGRA, <paramref name="width"/> × <paramref name="height"/>) sobre preto e sobre branco
    /// vira uma imagem com transparência: o que não muda é opaco, o que muda tudo é transparente, e o meio-termo é a
    /// borda suavizada. Onde o branco ficou mais escuro que o preto, o ponteiro inverte a cor: fica o inverso de
    /// <paramref name="under"/> (o que estava na tela), ou preto. A imagem é cortada à parte que aparece.
    /// </summary>
    internal static PointerShot? FromRenders(byte[] onBlack, byte[] onWhite, byte[]? under, int width, int height, int left, int top, int hotX, int hotY)
    {
        var bgra = new byte[width * height * 4];
        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (var i = 0; i < width * height; i++)
        {
            var o = i * 4;
            int db = onWhite[o] - onBlack[o], dg = onWhite[o + 1] - onBlack[o + 1], dr = onWhite[o + 2] - onBlack[o + 2];
            byte a, r, g, b;
            if (db + dg + dr < -3 * 24)
            {
                // Inverte o que está embaixo (XOR): sobre preto sai claro, sobre branco sai escuro.
                (b, g, r) = under is null ? ((byte)0, (byte)0, (byte)0) : ((byte)(255 - under[o]), (byte)(255 - under[o + 1]), (byte)(255 - under[o + 2]));
                a = 255;
            }
            else
            {
                var change = Math.Clamp((Math.Max(db, 0) + Math.Max(dg, 0) + Math.Max(dr, 0)) / 3, 0, 255);
                a = (byte)(255 - change);
                if (a == 0)
                    continue;
                // Sobre preto, a cor já vem multiplicada pelo alfa.
                b = (byte)Math.Min(255, onBlack[o] * 255 / a);
                g = (byte)Math.Min(255, onBlack[o + 1] * 255 / a);
                r = (byte)Math.Min(255, onBlack[o + 2] * 255 / a);
            }
            (bgra[o], bgra[o + 1], bgra[o + 2], bgra[o + 3]) = (b, g, r, a);
            int x = i % width, y = i / width;
            (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
        }
        if (maxX < 0)
            return null; // nada aparece
        int w = maxX - minX + 1, h = maxY - minY + 1;
        var trimmed = new byte[w * h * 4];
        for (var row = 0; row < h; row++)
            Buffer.BlockCopy(bgra, ((minY + row) * width + minX) * 4, trimmed, row * w * 4, w * 4);
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, trimmed, w * 4);
        image.Freeze();
        return new PointerShot(image, left + minX, top + minY, hotX - minX, hotY - minY);
    }

    /// <summary>
    /// O ponteiro na captura de <paramref name="area"/> (posição relativa a ela), se o ponto do clique está dentro
    /// dela; senão null (o ponteiro estava em outro lugar da tela).
    /// </summary>
    public PointerShot? Within(PixelRect area)
    {
        var hotX = X + HotX;
        var hotY = Y + HotY;
        if (!area.Contains(hotX, hotY))
            return null;
        return this with { X = X - area.X, Y = Y - area.Y };
    }

    /// <summary>A captura com o ponteiro por cima, no lugar dele (como ficaria a tela num print com o ponteiro).</summary>
    public BitmapSource DrawOn(BitmapSource image)
    {
        var source = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Bgr32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);
        var pointer = new byte[Width * Height * 4];
        Image.CopyPixels(pointer, Width * 4, 0);
        for (var row = 0; row < Height; row++)
        {
            var y = Y + row;
            if (y < 0 || y >= height)
                continue;
            for (var column = 0; column < Width; column++)
            {
                var x = X + column;
                if (x < 0 || x >= width)
                    continue;
                var p = (row * Width + column) * 4;
                var a = pointer[p + 3];
                if (a == 0)
                    continue;
                var o = y * stride + x * 4;
                for (var c = 0; c < 3; c++)
                    pixels[o + c] = (byte)((pointer[p + c] * a + pixels[o + c] * (255 - a) + 127) / 255);
            }
        }
        var result = BitmapSource.Create(width, height, image.DpiX, image.DpiY, source.Format, null, pixels, stride);
        result.Freeze();
        return result;
    }

    /// <summary>O ponteiro desenhado pelo Windows (DrawIconEx) sobre um fundo de uma cor só.</summary>
    private static byte[]? Draw(IntPtr cursor, int width, int height, byte background)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
            return null;
        try
        {
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height, // de cima para baixo
                Planes = 1,
                BitCount = 32,
            };
            var dib = CreateDIBSection(dc, header, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero)
                return null;
            var previous = SelectObject(dc, dib);
            try
            {
                var pixels = new byte[width * height * 4];
                Array.Fill(pixels, background);
                Marshal.Copy(pixels, 0, bits, pixels.Length);
                if (!DrawIconEx(dc, 0, 0, cursor, width, height, 0, IntPtr.Zero, DiNormal))
                    return null;
                GdiFlush();
                Marshal.Copy(bits, pixels, 0, pixels.Length);
                return pixels;
            }
            finally
            {
                SelectObject(dc, previous);
                DeleteObject(dib);
            }
        }
        finally
        {
            DeleteDC(dc);
        }
    }

    /// <summary>Os pixels da tela embaixo do ponteiro (BGRA); fora da tela, preto.</summary>
    private static byte[] Under(byte[] screen, PixelRect bounds, int left, int top, int width, int height)
    {
        var under = new byte[width * height * 4];
        var stride = bounds.Width * 4;
        for (var row = 0; row < height; row++)
            for (var column = 0; column < width; column++)
            {
                int x = left + column, y = top + row;
                if (!bounds.Contains(x, y))
                    continue;
                Buffer.BlockCopy(screen, (y - bounds.Y) * stride + (x - bounds.X) * 4, under, (row * width + column) * 4, 3);
            }
        return under;
    }
}

/// <summary>
/// Os ponteiros das últimas capturas salvas sem ele no arquivo, pelo caminho: abrir o arquivo de novo no editor (pelas
/// capturas recentes, Ctrl+Shift+9 ou ← →) ainda oferece o ponteiro. Só na memória: com o app fechado, o que fica é
/// o que a edição guardada levou (o ponteiro ligado vira uma anotação dela).
/// </summary>
internal static class PointerShots
{
    private const int Keep = 30;
    private static readonly object Gate = new();
    private static readonly List<(string Path, PointerShot Shot)> Recent = [];

    public static void Remember(string path, PointerShot shot)
    {
        var full = Path.GetFullPath(path);
        lock (Gate)
        {
            Recent.RemoveAll(r => string.Equals(r.Path, full, StringComparison.OrdinalIgnoreCase));
            Recent.Add((full, shot));
            if (Recent.Count > Keep)
                Recent.RemoveAt(0);
        }
    }

    public static PointerShot? For(string? path)
    {
        if (path is null)
            return null;
        var full = Path.GetFullPath(path);
        lock (Gate)
            return Recent.LastOrDefault(r => string.Equals(r.Path, full, StringComparison.OrdinalIgnoreCase)).Shot;
    }

    /// <summary>Os testes começam do zero.</summary>
    internal static void Clear()
    {
        lock (Gate)
            Recent.Clear();
    }
}
