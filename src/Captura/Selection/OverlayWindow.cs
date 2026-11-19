using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Captura.Capture;
using Captura.Native;

namespace Captura.Selection;

/// <summary>Janela sem borda e sempre no topo que cobre exatamente um monitor, em pixels físicos.</summary>
internal sealed class OverlayWindow : Window
{
    public OverlayWindow(SelectionSession session, MonitorInfo monitor, (int X, int Y) cursor)
    {
        Monitor = monitor;
        Surface = new OverlaySurface(session, monitor, cursor);
        Content = Surface;
        Title = $"{Infrastructure.AppInfo.Name} - seleção";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = CrossCursor.For(monitor.Scale); // a Cursors.Cross do Windows fica meio pixel ao lado da guia
        // Posição aproximada em DIPs; a exata, em pixels, vem do SetWindowPos.
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.X / monitor.Scale;
        Top = monitor.Bounds.Y / monitor.Scale;
        Width = monitor.Bounds.Width / monitor.Scale;
        Height = monitor.Bounds.Height / monitor.Scale;

        SourceInitialized += (_, _) => ApplyBounds();
        // Ao cair num monitor com outra escala, o WPF redimensiona a janela; põe de volta no lugar.
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(ApplyBounds, DispatcherPriority.Background);
        PreviewKeyDown += (_, e) => e.Handled = session.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key);
        PreviewKeyUp += (_, e) => e.Handled = session.HandleKeyUp(e.Key == Key.System ? e.SystemKey : e.Key);
    }

    public MonitorInfo Monitor { get; }

    public OverlaySurface Surface { get; }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void ApplyBounds()
    {
        var b = Monitor.Bounds;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HwndTopmost, b.X, b.Y, b.Width, b.Height, NativeMethods.SwpNoActivate);
    }
}
