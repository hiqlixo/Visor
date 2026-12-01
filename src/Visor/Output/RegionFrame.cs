using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Visor.Capture;
using Visor.Native;

namespace Visor.Output;

/// <summary>Moldura por fora de uma região da tela (captura com rolagem, gravação), que não pega cliques nem aparece nas capturas.</summary>
internal static class RegionFrame
{
    public static Window Create(PixelRect region, MonitorInfo monitor, Color color)
    {
        var inset = (int)Math.Ceiling(3 * monitor.Scale);
        var frame = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Content = new Border { BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(2) },
        };
        var bounds = new PixelRect(region.X - inset, region.Y - inset, region.Width + 2 * inset, region.Height + 2 * inset);
        frame.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(frame).Handle;
            NativeWindow.MakeFloating(hwnd, clickThrough: true);
            NativeWindow.SetBounds(hwnd, bounds);
        };
        // Criada no monitor principal e posta num de outra escala, o WPF a redimensiona pela razão das escalas
        // (a borda ia parar centenas de pixels fora da região); põe de volta, como a seleção faz.
        frame.DpiChanged += (_, _) => frame.Dispatcher.InvokeAsync(
            () => NativeWindow.SetBounds(new WindowInteropHelper(frame).Handle, bounds), System.Windows.Threading.DispatcherPriority.Background);
        return frame;
    }

    /// <summary>A cor da moldura (para trocar durante a gravação, ao pausar).</summary>
    public static void SetColor(Window frame, Color color)
    {
        if (frame.Content is Border border)
            border.BorderBrush = new SolidColorBrush(color);
    }

    /// <summary>Um painel flutuante abaixo da região; sem espaço, acima; sem espaço de novo, no pé da região (ele fica fora das capturas).</summary>
    public static void PlaceNear(Window panel, PixelRect region, MonitorInfo monitor)
    {
        var s = monitor.Scale;
        var width = (int)Math.Ceiling(panel.ActualWidth * s);
        var height = (int)Math.Ceiling(panel.ActualHeight * s);
        var work = monitor.WorkArea;
        var x = Math.Clamp(region.X + (region.Width - width) / 2, work.X, Math.Max(work.X, work.Right - width));
        var y = region.Bottom + 4 + height <= work.Bottom ? region.Bottom + 4
            : region.Y - 4 - height >= work.Y ? region.Y - 4 - height
            : region.Bottom - height - 12;
        NativeWindow.MoveTo(new WindowInteropHelper(panel).Handle, x, y);
    }
}
