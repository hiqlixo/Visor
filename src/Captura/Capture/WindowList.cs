using System.Runtime.InteropServices;
using static Captura.Native.NativeMethods;

namespace Captura.Capture;

/// <summary>Janela visível, com a borda real (sem a sombra invisível de ~7 px do Windows 11).</summary>
internal sealed record WindowInfo(PixelRect Bounds, string Title, string ClassName);

internal static class WindowList
{
    // O papel de parede: clicar nele captura o monitor, não a área de trabalho virtual inteira.
    private static readonly HashSet<string> Desktop = ["Progman", "WorkerW"];

    // Áreas que rolam dentro das janelas: a página no Chrome, no Edge e nos apps feitos com eles
    // (WhatsApp, Discord, VS Code), a lista de arquivos do Explorer, documentos do Word e do Excel.
    private static readonly HashSet<string> ScrollAreas =
        ["Chrome_RenderWidgetHostHWND", "DirectUIHWND", "SysListView32", "SysTreeView32", "_WwG", "EXCEL7", "RICHEDIT50W", "Scintilla"];

    /// <summary>
    /// Janelas de nível superior visíveis, de cima para baixo, sem as do próprio Captura. Com
    /// <paramref name="scrollAreas"/>, as áreas que rolam vêm antes da janela delas: o encaixe pega
    /// só a página do navegador, sem as abas e a barra de endereço (para a captura com rolagem).
    /// </summary>
    public static List<WindowInfo> GetVisible(bool scrollAreas = false)
    {
        var ownProcess = (uint)Environment.ProcessId;
        var windows = new List<WindowInfo>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return true;
            GetWindowThreadProcessId(hwnd, out var process);
            if (process == ownProcess)
                return true;
            // Sobreposições que deixam o clique passar (NVIDIA, Discord etc.) cobririam tudo.
            if ((GetWindowLongPtr(hwnd, GwlExStyle) & WsExTransparent) != 0)
                return true;
            // "Cloaked": em outra área de trabalho virtual ou app da loja suspenso.
            if (DwmGetWindowInt(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;
            if (DwmGetWindowRect(hwnd, DwmwaExtendedFrameBounds, out var frame, Marshal.SizeOf<Rect32>()) != 0)
                return true;
            var bounds = Displays.ToPixelRect(frame);
            if (bounds.Width < 2 || bounds.Height < 2)
                return true;
            var className = ReadClassName(hwnd);
            if (Desktop.Contains(className))
                return true;
            var title = ReadTitle(hwnd);
            if (scrollAreas)
                windows.AddRange(ScrollAreasOf(hwnd, bounds, title));
            windows.Add(new WindowInfo(bounds, title, className));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>Áreas que rolam dentro de uma janela, da menor para a maior (a de dentro ganha no encaixe).</summary>
    private static List<WindowInfo> ScrollAreasOf(IntPtr parent, PixelRect bounds, string title)
    {
        var areas = new List<WindowInfo>();
        EnumChildWindows(parent, (child, _) =>
        {
            if (!IsWindowVisible(child))
                return true;
            var className = ReadClassName(child);
            if (!ScrollAreas.Contains(className) || !GetWindowRect(child, out var rect))
                return true;
            var area = Displays.ToPixelRect(rect).Intersect(bounds);
            // Pequena demais, ou do tamanho da janela inteira (não muda nada no encaixe).
            if (area.Width < 120 || area.Height < 120 || (long)area.Width * area.Height > (long)bounds.Width * bounds.Height * 97 / 100)
                return true;
            areas.Add(new WindowInfo(area, title, className));
            return true;
        }, IntPtr.Zero);
        areas.Sort((a, b) => ((long)a.Bounds.Width * a.Bounds.Height).CompareTo((long)b.Bounds.Width * b.Bounds.Height));
        return areas;
    }

    /// <summary>Borda real de uma janela (sem a sombra invisível), ou null.</summary>
    public static PixelRect? Bounds(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || DwmGetWindowRect(hwnd, DwmwaExtendedFrameBounds, out var frame, Marshal.SizeOf<Rect32>()) != 0)
            return null;
        var bounds = Displays.ToPixelRect(frame);
        return bounds.IsEmpty ? null : bounds;
    }

    private static unsafe string ReadTitle(IntPtr hwnd)
    {
        var buffer = stackalloc char[256];
        return new string(buffer, 0, GetWindowText(hwnd, buffer, 256));
    }

    private static unsafe string ReadClassName(IntPtr hwnd)
    {
        var buffer = stackalloc char[256];
        return new string(buffer, 0, GetClassName(hwnd, buffer, 256));
    }
}
