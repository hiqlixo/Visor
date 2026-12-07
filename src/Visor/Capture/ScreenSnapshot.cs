using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Visor.Capture;

/// <summary>
/// A tela congelada no instante do atalho: os pixels de todos os monitores, o layout dos
/// monitores e as janelas visíveis (para o encaixe). Tudo em coordenadas da área de
/// trabalho virtual, que podem ser negativas (monitor à esquerda ou acima do principal).
/// </summary>
internal sealed class ScreenSnapshot
{
    private ScreenSnapshot(PixelRect bounds, byte[] pixels, IReadOnlyList<MonitorInfo> monitors, IReadOnlyList<WindowInfo> windows, PointerShot? pointer = null)
    {
        Bounds = bounds;
        Pointer = pointer;
        Pixels = pixels;
        Monitors = monitors;
        Windows = windows;
        Bitmap = ToBitmap(pixels, bounds.Width, bounds.Height);
    }

    public PixelRect Bounds { get; }

    /// <summary>BGRA, de cima para baixo.</summary>
    public byte[] Pixels { get; }

    public int Stride => Bounds.Width * 4;

    public BitmapSource Bitmap { get; }

    public IReadOnlyList<MonitorInfo> Monitors { get; }

    /// <summary>De cima para baixo na pilha de janelas.</summary>
    public IReadOnlyList<WindowInfo> Windows { get; }

    /// <summary>O ponteiro do mouse no instante do atalho (antes da seleção trocá-lo pela cruz); null se escondido.</summary>
    public PointerShot? Pointer { get; }

    /// <param name="scrollAreas">Encaixe também nas áreas que rolam dentro das janelas (captura com rolagem).</param>
    public static ScreenSnapshot Take(bool includeWindows, bool scrollAreas = false)
    {
        var bounds = Displays.VirtualScreen();
        // Os pixels primeiro: menus e dicas de ferramenta podem sumir em milissegundos.
        var pixels = ScreenCapture.Grab(bounds);
        // O ponteiro logo depois: o BitBlt não traz ele, e a seleção, quando aparece, troca o ponteiro pela cruz.
        var pointer = PointerShot.Take(pixels, bounds);
        return new ScreenSnapshot(bounds, pixels, Displays.GetAll(), includeWindows ? WindowList.GetVisible(scrollAreas) : [], pointer);
    }

    public static ScreenSnapshot FromPixels(PixelRect bounds, byte[] pixels, IReadOnlyList<MonitorInfo> monitors, IReadOnlyList<WindowInfo>? windows = null,
        PointerShot? pointer = null) =>
        new(bounds, pixels, monitors, windows ?? [], pointer);

    /// <summary>O ponteiro na captura de <paramref name="area"/> (posição relativa a ela), se ele estava dentro dela.</summary>
    public PointerShot? PointerIn(PixelRect area) => Pointer?.Within(area);

    /// <summary>Cor do pixel como 0xRRGGBB (0 fora da tela).</summary>
    public uint ColorAt(int x, int y)
    {
        if (!Bounds.Contains(x, y))
            return 0;
        var i = (y - Bounds.Y) * Stride + (x - Bounds.X) * 4;
        return (uint)(Pixels[i + 2] << 16 | Pixels[i + 1] << 8 | Pixels[i]);
    }

    /// <summary>Cópia independente de uma região, cortada aos limites da tela.</summary>
    public BitmapSource Crop(PixelRect area)
    {
        var r = area.Intersect(Bounds);
        if (r.IsEmpty)
            throw new ArgumentException($"Área fora da tela: {area}", nameof(area));
        if (r == Bounds)
            return Bitmap;

        var stride = r.Width * 4;
        var buffer = new byte[stride * r.Height];
        for (var row = 0; row < r.Height; row++)
            Buffer.BlockCopy(Pixels, (r.Y - Bounds.Y + row) * Stride + (r.X - Bounds.X) * 4, buffer, row * stride, stride);
        return ToBitmap(buffer, r.Width, r.Height);
    }

    private static BitmapSource ToBitmap(byte[] pixels, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
