using System.Runtime.InteropServices;
using static Captura.Native.NativeMethods;

namespace Captura.Capture;

/// <summary>Um monitor, em pixels físicos. Scale é a escala do Windows (1,0 = 100%, 1,5 = 150%).</summary>
internal sealed record MonitorInfo(PixelRect Bounds, PixelRect WorkArea, bool IsPrimary, double Scale);

internal static class Displays
{
    private const int MdtEffectiveDpi = 0;
    private const uint MonitorInfoPrimary = 1;

    public static PixelRect VirtualScreen() =>
        new(GetSystemMetrics(SmXVirtualScreen), GetSystemMetrics(SmYVirtualScreen),
            GetSystemMetrics(SmCxVirtualScreen), GetSystemMetrics(SmCyVirtualScreen));

    /// <summary>Relido a cada captura: monitores virtuais (de apps de acesso remoto) e a troca de monitores mudam o layout a qualquer momento.</summary>
    public static List<MonitorInfo> GetAll()
    {
        var monitors = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new NativeMonitorInfo { Size = (uint)Marshal.SizeOf<NativeMonitorInfo>() };
            if (GetMonitorInfo(handle, ref info))
            {
                var scale = GetDpiForMonitor(handle, MdtEffectiveDpi, out var dpiX, out _) == 0 ? dpiX / 96.0 : 1.0;
                monitors.Add(new MonitorInfo(ToPixelRect(info.Monitor), ToPixelRect(info.Work), (info.Flags & MonitorInfoPrimary) != 0, scale));
            }
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    public static (int X, int Y) CursorPosition() => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    /// <summary>Monitor que contém o ponto; o principal se nenhum contiver.</summary>
    public static MonitorInfo At(IReadOnlyList<MonitorInfo> monitors, int x, int y) =>
        monitors.FirstOrDefault(m => m.Bounds.Contains(x, y)) ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

    /// <summary>
    /// O que a "tela inteira" pega: o monitor que contém o ponto (o mouse) ou, com <paramref name="allMonitors"/>,
    /// todos juntos (a área de trabalho virtual). Com um monitor só, os dois são o mesmo.
    /// </summary>
    public static PixelRect FullScreenArea(IReadOnlyList<MonitorInfo> monitors, PixelRect virtualScreen, int x, int y, bool allMonitors)
    {
        if (allMonitors || monitors.Count <= 1)
            return virtualScreen;
        var area = At(monitors, x, y).Bounds.Intersect(virtualScreen);
        return area.IsEmpty ? virtualScreen : area;
    }

    public static MonitorInfo AtCursor()
    {
        var (x, y) = CursorPosition();
        return At(GetAll(), x, y);
    }

    public static PixelRect ToPixelRect(Rect32 r) => PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
