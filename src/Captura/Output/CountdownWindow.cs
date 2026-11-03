using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Captura.Capture;
using Captura.Native;

namespace Captura.Output;

/// <summary>Contagem regressiva da captura com atraso, no alto do monitor do cursor. Não pega cliques nem foco.</summary>
internal sealed class CountdownWindow : Window
{
    private readonly TextBlock _text;

    private CountdownWindow(MonitorInfo monitor)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _text = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 36,
            FontWeight = FontWeights.SemiBold,
            MinWidth = 56,
            TextAlignment = TextAlignment.Center,
        };
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x1F)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 2, 18, 6),
            Child = _text,
        };

        SourceInitialized += (_, _) => NativeWindow.MakeFloating(new WindowInteropHelper(this).Handle, clickThrough: true);
        Loaded += (_, _) =>
        {
            var s = monitor.Scale;
            var width = (int)Math.Ceiling(ActualWidth * s);
            NativeWindow.MoveTo(new WindowInteropHelper(this).Handle,
                monitor.Bounds.X + (monitor.Bounds.Width - width) / 2, monitor.Bounds.Y + (int)Math.Round(40 * s));
        };
    }

    public static async Task RunAsync(int seconds)
    {
        if (seconds <= 0)
            return;
        var window = new CountdownWindow(Displays.AtCursor());
        window._text.Text = seconds.ToString();
        window.Show();
        for (var left = seconds; left > 0; left--)
        {
            window._text.Text = left.ToString();
            await Task.Delay(1000);
        }
        window.Close();
        // Ela já fica fora dos prints, mas some da tela antes de congelar a imagem.
        await Task.Delay(80);
    }
}
