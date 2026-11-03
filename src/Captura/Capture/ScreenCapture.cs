using System.ComponentModel;
using System.Runtime.InteropServices;
using static Captura.Native.NativeMethods;

namespace Captura.Capture;

internal static class ScreenCapture
{
    /// <summary>
    /// Copia uma região da área de trabalho virtual via GDI BitBlt: pixels BGRA, de cima para
    /// baixo. Rápido e suficiente em SDR; HDR e jogos ficam para o Windows.Graphics.Capture (fase 4).
    /// </summary>
    /// <param name="layered">
    /// Com CAPTUREBLT (padrão), entram janelas em camadas (menus, dicas). Sem ele, a cópia é mais
    /// leve e não faz o cursor piscar, o que importa na rolagem, que copia a cada 80 ms.
    /// </param>
    public static byte[] Grab(PixelRect area, bool layered = true)
    {
        var screenDc = GetDC(IntPtr.Zero);
        var memoryDc = CreateCompatibleDC(screenDc);
        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = area.Width,
            Height = -area.Height, // negativo = linhas de cima para baixo
            Planes = 1,
            BitCount = 32,
        };
        var dib = CreateDIBSection(screenDc, header, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (dib == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateDIBSection falhou");

            var previous = SelectObject(memoryDc, dib);
            var copied = BitBlt(memoryDc, 0, 0, area.Width, area.Height, screenDc, area.X, area.Y, layered ? SrcCopy | CaptureBlt : SrcCopy);
            SelectObject(memoryDc, previous);
            if (!copied)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "BitBlt falhou");

            var pixels = new byte[area.Width * area.Height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (dib != IntPtr.Zero)
                DeleteObject(dib);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
