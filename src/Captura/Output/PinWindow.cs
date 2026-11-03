using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Editor;
using Captura.Infrastructure;
using Captura.Native;

namespace Captura.Output;

/// <summary>
/// Uma captura fixada na tela, sempre no topo, para servir de referência. Arraste para mover,
/// roda do mouse muda o tamanho, Ctrl+roda a transparência; Esc ou duplo clique fecham.
/// Ao contrário da miniatura, aparece nos prints: é conteúdo que a pessoa escolheu deixar ali.
/// </summary>
internal sealed class PinWindow : Window
{
    private const double ShadowMargin = 12; // DIPs transparentes em volta, para a sombra
    private const double FrameThickness = 1;

    private readonly BitmapSource _bitmap;
    private readonly MonitorInfo _monitor;
    private readonly PixelRect? _origin;
    private readonly Image _image;
    private double _zoom = 1;

    private PinWindow(BitmapSource bitmap, MonitorInfo monitor, PixelRect? origin)
    {
        _bitmap = bitmap;
        _monitor = monitor;
        _origin = origin;
        Title = $"{Infrastructure.AppInfo.Name} - fixada";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Content = new Grid
        {
            Margin = new Thickness(ShadowMargin),
            Children =
            {
                new Border
                {
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0xAA, 0x3B, 0x82, 0xF6)),
                    BorderThickness = new Thickness(FrameThickness),
                    Background = Brushes.White,
                    Child = _image,
                    Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = 0.5 },
                },
            },
        };
        ToolTip = "Arraste para mover · roda: tamanho · Ctrl+roda: transparência · Esc ou duplo clique: fechar";
        ContextMenu = BuildMenu();
        ApplyZoom();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                Close();
            else
                DragMove();
        };
        MouseWheel += OnWheel;
        KeyDown += OnKey;
        Loaded += (_, _) => Place();
    }

    /// <summary>
    /// Fixa a imagem na tela. Com <paramref name="origin"/> (a área capturada), ela aparece
    /// exatamente onde estava; sem, no centro do monitor do cursor.
    /// </summary>
    public static void Open(BitmapSource bitmap, PixelRect? origin = null)
    {
        Create(bitmap, origin).Show();
        Log.Info($"Imagem fixada na tela: {bitmap.PixelWidth}x{bitmap.PixelHeight}");
    }

    /// <summary>Cria sem mostrar (os testes mostram fora da tela e sem foco).</summary>
    internal static PinWindow Create(BitmapSource bitmap, PixelRect? origin)
    {
        var monitor = origin is { } area ? Displays.At(Displays.GetAll(), area.X, area.Y) : Displays.AtCursor();
        return new PinWindow(bitmap, monitor, origin);
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void Place()
    {
        var s = _monitor.Scale;
        var inset = (int)Math.Round((ShadowMargin + FrameThickness) * s);
        if (_origin is { } origin)
        {
            NativeWindow.MoveTo(Handle, origin.X - inset, origin.Y - inset);
            return;
        }
        var work = _monitor.WorkArea;
        NativeWindow.MoveTo(Handle,
            work.X + (work.Width - (int)Math.Round(ActualWidth * s)) / 2,
            work.Y + (work.Height - (int)Math.Round(ActualHeight * s)) / 2);
    }

    private void ApplyZoom()
    {
        // Em 100%, cada pixel da imagem cai num pixel da tela.
        _image.Width = _bitmap.PixelWidth / _monitor.Scale * _zoom;
        _image.Height = _bitmap.PixelHeight / _monitor.Scale * _zoom;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var up = e.Delta > 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Opacity = Math.Clamp(Opacity + (up ? 0.1 : -0.1), 0.2, 1);
            return;
        }
        _zoom = Math.Clamp(_zoom * (up ? 1.1 : 1 / 1.1), 0.1, 5);
        ApplyZoom();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape)
            Close();
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            Copy();
        else if (e.Key is Key.D0 or Key.D1 or Key.NumPad0 or Key.NumPad1)
            ResetZoom();
        else
            e.Handled = false;
    }

    private void ResetZoom()
    {
        _zoom = 1;
        Opacity = 1;
        ApplyZoom();
    }

    private void Copy()
    {
        try
        {
            NativeClipboard.SetImage(_bitmap, CaptureOutput.EncodePng(_bitmap));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OutOfMemoryException)
        {
            // A área de transferência ocupada por outro programa não derruba a imagem fixada.
            Log.Error("Falha ao copiar a imagem fixada", ex);
        }
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Add(string header, string? gesture, Action action)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Copiar", "Ctrl+C", Copy);
        Add("Abrir no editor", null, () => EditorWindow.Open(_bitmap, null));
        Add("Tamanho original", "1", ResetZoom);
        menu.Items.Add(new Separator());
        Add("Fechar", "Esc", Close);
        return menu;
    }
}
