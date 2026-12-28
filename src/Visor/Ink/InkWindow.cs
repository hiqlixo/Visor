using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Editor;
using static Visor.Native.NativeMethods;

namespace Visor.Ink;

/// <summary>
/// A janela do desenho num monitor: transparente, sempre no topo, sem pegar o foco nem aparecer no Alt+Tab. Fora do
/// modo de desenho, os cliques passam (WS_EX_TRANSPARENT); com ele, um fundo de alfa 1/255 (invisível) pega o mouse,
/// porque numa janela em camadas o pixel de alfa zero deixa o clique passar.
/// </summary>
internal sealed class InkWindow : Window
{
    private static readonly Brush HitBrush = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));

    private readonly ScreenInk _owner;
    private readonly Grid _root = new();
    private readonly InkSurface _surface = new();
    private Cursor _pen = Cursors.Pen;
    private (Color Color, double Width)? _penStyle;
    private bool _armed;
    private bool _exitOnRelease;    // o clique direito apertado: sai do modo ao soltar

    public InkWindow(ScreenInk owner, MonitorInfo monitor)
    {
        _owner = owner;
        Monitor = monitor;
        Title = $"{Infrastructure.AppInfo.Name} - desenho na tela";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        // Posição aproximada em DIPs; a exata, em pixels, vem do SetWindowPos.
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.X / monitor.Scale;
        Top = monitor.Bounds.Y / monitor.Scale;
        Width = monitor.Bounds.Width / monitor.Scale;
        Height = monitor.Bounds.Height / monitor.Scale;
        _root.Children.Add(_surface);
        Content = _root;
        _surface.SetTransform(ToLocal());

        SourceInitialized += (_, _) =>
        {
            var style = GetWindowLongPtr(Handle, GwlExStyle) | WsExNoActivate | WsExToolWindow | WsExTransparent;
            SetWindowLongPtr(Handle, GwlExStyle, style);
            ApplyBounds();
        };
        // Ao cair num monitor com outra escala, o WPF redimensiona a janela; põe de volta e refaz a conta dos riscos.
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            ApplyBounds();
            _surface.SetTransform(ToLocal());
            if (_penStyle is { } pen)
                SetPen(pen.Color, pen.Width);
        }, DispatcherPriority.Background);

        _root.MouseLeftButtonDown += (_, e) =>
        {
            if (!_exitOnRelease && _owner.PointerDown(ToScreen(e.GetPosition(_root)), Scale))
                _root.CaptureMouse();
            e.Handled = true;
        };
        _root.MouseMove += (_, e) =>
        {
            if (_root.IsMouseCaptured)
                _owner.PointerMove(ToScreen(e.GetPosition(_root)), Straight);
        };
        _root.MouseLeftButtonUp += (_, e) =>
        {
            if (_root.IsMouseCaptured && !_exitOnRelease)
            {
                _owner.PointerMove(ToScreen(e.GetPosition(_root)), Straight);
                _root.ReleaseMouseCapture(); // termina o risco no LostMouseCapture
            }
            e.Handled = true;
        };
        _root.LostMouseCapture += (_, _) =>
        {
            _exitOnRelease = false; // o mouse foi tirado por outra janela: fica no modo
            _owner.PointerUp();
        };
        // O clique direito sai do modo (os riscos ficam), mas só ao soltar: saindo no apertar, a janela já deixaria os
        // cliques passarem, e o soltar iria para o programa de baixo e abriria o menu dele.
        _root.MouseRightButtonDown += (_, e) =>
        {
            if (!_root.IsMouseCaptured && _root.CaptureMouse())
                _exitOnRelease = true;
            e.Handled = true;
        };
        _root.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!_exitOnRelease)
                return;
            _exitOnRelease = false;
            _root.ReleaseMouseCapture();
            _owner.SetActive(false);
        };
        // A roda chega à janela sob o mouse mesmo sem foco ("Rolar janelas inativas", ligado de fábrica no Windows).
        _root.MouseWheel += (_, e) =>
        {
            _owner.Resize(Math.Sign(e.Delta));
            e.Handled = true;
        };
    }

    public MonitorInfo Monitor { get; }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    internal InkSurface Surface => _surface;

    /// <summary>
    /// Shift apertado (o risco sai reto). Só é lido durante um risco: a janela não tem o foco, mas o Windows põe em dia
    /// as teclas da fila dela a cada mensagem do mouse.
    /// </summary>
    private static bool Straight => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    /// <summary>Pixels por DIP desta janela (a escala do monitor dela).</summary>
    private double Scale => PresentationSource.FromVisual(this) is not null ? VisualTreeHelper.GetDpi(this).DpiScaleX : Monitor.Scale;

    /// <summary>Cria a janela (escondida), para o primeiro Alt mostrar na hora.</summary>
    public void Prepare(bool excluded)
    {
        new WindowInteropHelper(this).EnsureHandle();
        SetExcluded(excluded);
    }

    /// <summary>No modo de desenho: pega o mouse e mostra o ponteiro da caneta. Fora dele: os cliques passam.</summary>
    public void SetArmed(bool armed)
    {
        _armed = armed;
        if (Handle == IntPtr.Zero)
            return;
        var style = GetWindowLongPtr(Handle, GwlExStyle);
        SetWindowLongPtr(Handle, GwlExStyle, armed ? style & ~WsExTransparent : style | WsExTransparent);
        _root.Background = armed ? HitBrush : null;
        _root.Cursor = armed ? _pen : null;
    }

    /// <summary>O ponteiro do modo: um ponto da cor e da espessura (DIPs) da caneta, na escala deste monitor.</summary>
    public void SetPen(Color color, double width)
    {
        _penStyle = (color, width);
        _pen = InkCursor.For(color, width * Scale);
        if (_armed)
            _root.Cursor = _pen;
    }

    /// <summary>Fora das capturas de tela (durante a gravação do Visor, que desenha os riscos ela mesma).</summary>
    public void SetExcluded(bool excluded)
    {
        if (Handle != IntPtr.Zero)
            SetWindowDisplayAffinity(Handle, excluded ? WdaExcludeFromCapture : WdaNone);
    }

    /// <summary>Mostra sem ativar e volta para o topo das janelas "sempre visíveis".</summary>
    public void ShowOnTop()
    {
        if (!IsVisible)
            Show();
        SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public void Add(FreehandAnnotation stroke, double opacity) => _surface.Add(stroke, opacity);

    public void RemoveAt(int index) => _surface.RemoveAt(index);

    public void SetOpacity(int index, double opacity) => _surface.SetOpacity(index, opacity);

    public void ClearStrokes() => _surface.Clear();

    public void ShowLive(FreehandAnnotation? stroke) => _surface.ShowLive(stroke);

    private void ApplyBounds()
    {
        var b = Monitor.Bounds;
        SetWindowPos(Handle, HwndTopmost, b.X, b.Y, b.Width, b.Height, SwpNoActivate);
    }

    /// <summary>Do ponto da janela (DIPs) para pixels da área de trabalho virtual.</summary>
    private Point ToScreen(Point p)
    {
        var s = Scale;
        return new Point(Monitor.Bounds.X + p.X * s, Monitor.Bounds.Y + p.Y * s);
    }

    private Transform ToLocal() => LocalTransform(Monitor.Bounds, Scale);

    /// <summary>De pixels da área de trabalho virtual para DIPs da janela que cobre o monitor.</summary>
    internal static Transform LocalTransform(PixelRect monitor, double scale) =>
        Frozen(new MatrixTransform(new Matrix(1 / scale, 0, 0, 1 / scale, -monitor.X / scale, -monitor.Y / scale)));

    /// <summary>Os cliques passam direto (fora do modo de desenho).</summary>
    internal bool ClickThrough => (GetWindowLongPtr(Handle, GwlExStyle) & WsExTransparent) != 0;

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

/// <summary>
/// Os riscos de uma janela: um visual por risco (o WPF só redesenha o que mudou) e o risco em andamento por cima.
/// </summary>
internal sealed class InkSurface : FrameworkElement
{
    private readonly VisualCollection _children;
    private readonly DrawingVisual _live = new();
    private Transform _toLocal = Transform.Identity;

    public InkSurface()
    {
        _children = new VisualCollection(this) { _live };
        IsHitTestVisible = false; // quem pega o mouse é a grade de baixo (no modo de desenho)
    }

    /// <summary>Riscos prontos (sem o em andamento).</summary>
    public int Count => _children.Count - 1;

    public void SetTransform(Transform toLocal)
    {
        _toLocal = toLocal;
        foreach (var child in _children)
            ((DrawingVisual)child).Transform = toLocal;
    }

    public void Add(FreehandAnnotation stroke, double opacity = 1)
    {
        var visual = new DrawingVisual { Transform = _toLocal, Opacity = opacity };
        using (var dc = visual.RenderOpen())
            ScreenInk.RenderStroke(dc, stroke);
        _children.Insert(_children.Count - 1, visual);
    }

    public void RemoveAt(int index)
    {
        if (index >= 0 && index < Count)
            _children.RemoveAt(index);
    }

    /// <summary>O risco sumindo (a caneta laser).</summary>
    public void SetOpacity(int index, double opacity)
    {
        if (index >= 0 && index < Count)
            ((DrawingVisual)_children[index]).Opacity = opacity;
    }

    internal double OpacityOf(int index) => ((DrawingVisual)_children[index]).Opacity;

    public void Clear()
    {
        while (Count > 0)
            _children.RemoveAt(0);
    }

    public void ShowLive(FreehandAnnotation? stroke)
    {
        _live.Transform = _toLocal;
        using var dc = _live.RenderOpen();
        if (stroke is not null)
            ScreenInk.RenderStroke(dc, stroke);
    }

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];
}
