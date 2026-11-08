using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;

namespace Captura.Selection;

/// <summary>
/// Desenha a tela congelada de um monitor e cuida da seleção. Tudo é desenhado em pixels
/// físicos (uma escala 1/DPI no topo), para linhas de 1 px nítidas e coordenadas exatas.
/// </summary>
internal sealed class OverlaySurface : FrameworkElement
{
    private const int LoupeRadius = 8;   // 17×17 pixels na lupa
    private const int DragThreshold = 3; // abaixo disso, soltar o botão conta como clique (encaixa na janela)

    private static readonly Typeface Font = new("Segoe UI");
    private static readonly Typeface FontBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Dim = Frozen(Color.FromArgb(0x50, 0, 0, 0));
    private static readonly Brush DimStrong = Frozen(Color.FromArgb(0x80, 0, 0, 0));
    private static readonly Brush Shadow = Frozen(Color.FromArgb(0xA0, 0, 0, 0));
    private static readonly Brush Accent = Frozen(Color.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly Brush Guide = Frozen(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    private static readonly Brush GuideShadow = Frozen(Color.FromArgb(0x70, 0, 0, 0));
    private static readonly Brush GridLine = Frozen(Color.FromArgb(0x38, 0, 0, 0));
    private static readonly Brush PillBackground = Frozen(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x1F));
    private static readonly Brush TextDim = Frozen(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
    private static readonly Brush RulerLine = Frozen(Color.FromRgb(0xF4, 0x72, 0xB6));

    private readonly SelectionSession _session;
    private readonly MonitorInfo _monitor;
    private readonly BitmapSource _image; // a parte da tela congelada deste monitor
    private readonly PixelRect _local;    // (0, 0, largura, altura) do monitor

    private (int X, int Y)? _cursor;      // pixel sob o mouse, em coordenadas do monitor
    private (int X, int Y) _start, _end, _last;
    private (int X, int Y)? _colorPoint;  // conta-gotas: onde o botão foi apertado (a cor sai ao soltar)
    private bool _dragging;
    private bool _selecting;              // arrastou além do limite de clique
    private WindowInfo? _hover;
    private PixelRect _hoverRect;         // janela sob o mouse, recortada ao monitor

    public OverlaySurface(SelectionSession session, MonitorInfo monitor, (int X, int Y) cursor)
    {
        _session = session;
        _monitor = monitor;
        var snapshot = session.Snapshot;
        var cropped = new CroppedBitmap(snapshot.Bitmap, new Int32Rect(
            monitor.Bounds.X - snapshot.Bounds.X, monitor.Bounds.Y - snapshot.Bounds.Y, monitor.Bounds.Width, monitor.Bounds.Height));
        cropped.Freeze();
        _image = cropped;
        _local = new PixelRect(0, 0, monitor.Bounds.Width, monitor.Bounds.Height);
        _hoverRect = _local;
        Focusable = true;
        // A lupa amplia pixels sem suavizar; a imagem principal é desenhada 1:1, então não muda nada nela.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);

        if (monitor.Bounds.Contains(cursor.X, cursor.Y))
        {
            var local = (cursor.X - monitor.Bounds.X, cursor.Y - monitor.Bounds.Y);
            _cursor = local;
            _last = local;
            UpdateHover(local);
        }
    }

    private bool IsClick => Math.Abs(_end.X - _start.X) < DragThreshold && Math.Abs(_end.Y - _start.Y) < DragThreshold;

    private bool ShiftDown => !_session.Detached && (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift));

    private PixelRect Selection => SelectionMath.FromPixels(_start.X, _start.Y, _end.X, _end.Y, ShiftDown).Intersect(_local);

    private SelectionMode Mode => _session.Mode;

    /// <summary>Só para imagens de demonstração: a seleção aparece sendo arrastada de <paramref name="start"/> até <paramref name="end"/>.</summary>
    internal void PreviewDrag((int X, int Y) start, (int X, int Y) end)
    {
        _dragging = _selecting = true;
        _start = start;
        _end = _last = end;
        _cursor = end;
        InvalidateVisual();
    }

    public void ClearCursor()
    {
        if (_cursor is null || _dragging)
            return;
        _cursor = null;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = ToPixel(e.GetPosition(this));
        _session.CursorOn(this);
        if (_dragging)
        {
            if (_selecting && Keyboard.IsKeyDown(Key.Space))
            {
                // Espaço segurado: move a seleção inteira em vez de redimensionar.
                var (dx, dy) = SelectionMath.ClampMove(Selection, p.X - _last.X, p.Y - _last.Y, _local);
                _start = (_start.X + dx, _start.Y + dy);
                _end = (_end.X + dx, _end.Y + dy);
            }
            else
            {
                _end = p;
                _selecting |= !IsClick;
            }
        }
        else
        {
            UpdateHover(p);
        }
        _cursor = p;
        _last = p;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = ToPixel(e.GetPosition(this));
        e.Handled = true;
        if (Mode == SelectionMode.Color)
        {
            // Termina ao soltar (abaixo): fechando já no apertar, o soltar ia para a janela de baixo.
            _colorPoint = p;
            return;
        }
        Focus();
        _dragging = true;
        _selecting = false;
        _start = _end = _last = p;
        _cursor = p;
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (Mode == SelectionMode.Color && _colorPoint is { } point)
        {
            e.Handled = true;
            _colorPoint = null;
            _session.Complete(new SelectionResult(default, _session.Snapshot.ColorAt(point.X + _monitor.Bounds.X, point.Y + _monitor.Bounds.Y)));
            return;
        }
        if (!_dragging)
            return;
        // O canto final é onde o botão foi solto, não o último movimento registrado.
        if (!(_selecting && Keyboard.IsKeyDown(Key.Space)))
        {
            _end = ToPixel(e.GetPosition(this));
            _selecting |= !IsClick;
        }
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;

        if (Mode == SelectionMode.Measure)
        {
            // Arrastou: a medida é a área; clicou: a da régua no ponto.
            var measurement = _selecting ? Selection : RulerAt(_end);
            _session.Complete(new SelectionResult(default, Measurement: measurement));
            return;
        }

        var area = _selecting
            ? Selection.Offset(_monitor.Bounds.X, _monitor.Bounds.Y)
            : _hover?.Bounds.Intersect(_session.Snapshot.Bounds) ?? _monitor.Bounds; // clique: a janela inteira, mesmo se passar para outro monitor
        _session.Complete(new SelectionResult(area.IsEmpty ? _monitor.Bounds : area));
    }

    // O botão direito cancela ao soltar: fechando já no apertar, o soltar ia para a janela que ficava por baixo,
    // e a área de trabalho, o Bloco de Notas ou a página abriam o menu de contexto deles.
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => e.Handled = true;

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        _session.Complete(null);
    }

    protected override void OnMouseLeave(MouseEventArgs e) => ClearCursor();

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
        {
            _dragging = false;
            _selecting = false;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        dc.PushTransform(new ScaleTransform(1 / s, 1 / s));
        dc.DrawImage(_image, new Rect(0, 0, _local.Width, _local.Height));

        if (_selecting)
        {
            var selection = Selection;
            DrawDim(dc, selection, DimStrong);
            // Moldura por fora da seleção: os pixels escolhidos ficam todos à mostra.
            var frame = ToRect(selection);
            frame.Inflate(1, 1);
            DrawFrame(dc, frame, Brushes.White, 1);
            frame.Inflate(1, 1);
            DrawFrame(dc, frame, Shadow, 1);
            DrawSizeLabel(dc, selection, s);
        }
        else if (Mode == SelectionMode.Measure && _cursor is { } measured)
        {
            DrawRuler(dc, measured, s);
        }
        else if (Mode == SelectionMode.Area && _cursor is not null)
        {
            DrawDim(dc, _hoverRect, Dim);
            DrawFrame(dc, ToRect(_hoverRect), Accent, Math.Max(2, Math.Round(2 * s)));
            DrawWindowLabel(dc, s);
        }
        else if (Mode == SelectionMode.Area)
        {
            DrawDim(dc, null, Dim);
        }

        if (_cursor is { } c)
        {
            if (!_selecting && Mode != SelectionMode.Measure)
                DrawGuides(dc, c);
            DrawLoupe(dc, c, s);
            if (!_dragging)
                DrawHint(dc, c, s);
        }
        dc.Pop();
    }

    /// <summary>Medida da régua no pixel (coordenadas do monitor), limitada ao monitor.</summary>
    private PixelRect RulerAt((int X, int Y) p) =>
        Ruler.Measure(_session.Snapshot, p.X + _monitor.Bounds.X, p.Y + _monitor.Bounds.Y, _monitor.Bounds);

    /// <summary>Régua: linhas do cursor até onde a cor muda, com marcas nas pontas e a medida.</summary>
    private void DrawRuler(DrawingContext dc, (int X, int Y) c, double s)
    {
        var span = RulerAt(c).Offset(-_monitor.Bounds.X, -_monitor.Bounds.Y);
        var tick = Math.Max(4, Math.Round(4 * s));
        // Contorno escuro de 3 px por baixo da linha de 1 px: aparece em fundo claro e escuro.
        dc.DrawRectangle(Shadow, null, new Rect(span.X, c.Y - 1, span.Width, 3));
        dc.DrawRectangle(Shadow, null, new Rect(c.X - 1, span.Y, 3, span.Height));
        dc.DrawRectangle(RulerLine, null, new Rect(span.X, c.Y, span.Width, 1));
        dc.DrawRectangle(RulerLine, null, new Rect(c.X, span.Y, 1, span.Height));
        dc.DrawRectangle(RulerLine, null, new Rect(span.X, c.Y - tick, 1, 2 * tick + 1));
        dc.DrawRectangle(RulerLine, null, new Rect(span.Right - 1, c.Y - tick, 1, 2 * tick + 1));
        dc.DrawRectangle(RulerLine, null, new Rect(c.X - tick, span.Y, 2 * tick + 1, 1));
        dc.DrawRectangle(RulerLine, null, new Rect(c.X - tick, span.Bottom - 1, 2 * tick + 1, 1));

        var text = Text($"{span.Width} × {span.Height}", 12 * s, Brushes.White, bold: true);
        var (w, h) = PillSize(text, s);
        var x = Math.Clamp(c.X + 10 * s, 0, Math.Max(0, _local.Width - w));
        var y = Math.Clamp(c.Y - h - 10 * s, 0, Math.Max(0, _local.Height - h));
        DrawPill(dc, text, x, y, s);
    }

    private void UpdateHover((int X, int Y) p)
    {
        _hover = SelectionMath.WindowAt(_session.Snapshot.Windows, p.X + _monitor.Bounds.X, p.Y + _monitor.Bounds.Y);
        var rect = _hover is null ? _local : _hover.Bounds.Intersect(_monitor.Bounds).Offset(-_monitor.Bounds.X, -_monitor.Bounds.Y);
        _hoverRect = rect.IsEmpty ? _local : rect;
    }

    private (int X, int Y) ToPixel(Point p)
    {
        var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return (Math.Clamp((int)Math.Floor(p.X * s), 0, _local.Width - 1),
                Math.Clamp((int)Math.Floor(p.Y * s), 0, _local.Height - 1));
    }

    private void DrawDim(DrawingContext dc, PixelRect? focus, Brush brush)
    {
        double w = _local.Width, h = _local.Height;
        if (focus is not { IsEmpty: false } f)
        {
            dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
            return;
        }
        dc.DrawRectangle(brush, null, new Rect(0, 0, w, f.Y));
        dc.DrawRectangle(brush, null, new Rect(0, f.Bottom, w, h - f.Bottom));
        dc.DrawRectangle(brush, null, new Rect(0, f.Y, f.X, f.Height));
        dc.DrawRectangle(brush, null, new Rect(f.Right, f.Y, w - f.Right, f.Height));
    }

    /// <summary>
    /// A cruz que atravessa o monitor: linha clara de 1 px sobre um contorno escuro de 3 px, como a da
    /// régua. Só branca, sumia em páginas brancas.
    /// </summary>
    private void DrawGuides(DrawingContext dc, (int X, int Y) c)
    {
        dc.DrawRectangle(GuideShadow, null, new Rect(c.X - 1, 0, 3, _local.Height));
        dc.DrawRectangle(GuideShadow, null, new Rect(0, c.Y - 1, _local.Width, 3));
        dc.DrawRectangle(Guide, null, new Rect(c.X, 0, 1, _local.Height));
        dc.DrawRectangle(Guide, null, new Rect(0, c.Y, _local.Width, 1));
    }

    private void DrawSizeLabel(DrawingContext dc, PixelRect selection, double s)
    {
        var text = Text($"{selection.Width} × {selection.Height}", 12 * s, Brushes.White, bold: true);
        var (w, h) = PillSize(text, s);
        var x = Math.Clamp(selection.X, 0, Math.Max(0, _local.Width - w));
        var y = selection.Bottom + 6 * s;
        if (y + h > _local.Height)
            y = selection.Y - h - 6 * s; // sem espaço embaixo: acima da seleção
        if (y < 0)
            y = selection.Bottom - h - 6 * s; // seleção da altura da tela: por dentro
        DrawPill(dc, text, x, y, s);
    }

    private void DrawWindowLabel(DrawingContext dc, double s)
    {
        if (_hover is null)
            return;
        var size = _hover.Bounds.Intersect(_session.Snapshot.Bounds);
        var title = _hover.Title.Length > 60 ? _hover.Title[..59] + "…" : _hover.Title;
        var text = Text(title.Length > 0 ? $"{title}   {size.Width} × {size.Height}" : $"{size.Width} × {size.Height}", 12 * s, Brushes.White);
        var (w, _) = PillSize(text, s);
        var x = Math.Clamp(_hoverRect.X + 8 * s, 0, Math.Max(0, _local.Width - w));
        DrawPill(dc, text, x, _hoverRect.Y + 8 * s, s);
    }

    private void DrawHint(DrawingContext dc, (int X, int Y) c, double s)
    {
        var text = Text(_session.Hint, 12 * s, TextDim);
        var (w, h) = PillSize(text, s);
        var workBottom = _monitor.WorkArea.Bottom - _monitor.Bounds.Y; // acima da barra de tarefas
        var y = workBottom - h - 28 * s;
        if (c.Y > y - 60 * s)
            y = 28 * s; // o cursor está perto da dica: ela sobe para o topo
        DrawPill(dc, text, (_local.Width - w) / 2, y, s);
    }

    private void DrawLoupe(DrawingContext dc, (int X, int Y) c, double s)
    {
        var zoom = Math.Max(4, (int)Math.Round(8 * s));
        var cells = 2 * LoupeRadius + 1;
        var size = cells * zoom;
        int vx = c.X + _monitor.Bounds.X, vy = c.Y + _monitor.Bounds.Y;
        var color = _session.Snapshot.ColorAt(vx, vy);
        var coords = Text($"{vx}, {vy}", 11 * s, TextDim);
        var hex = Text($"#{color:X6}", 11 * s, Brushes.White, bold: true);
        var pad = Math.Round(6 * s);
        var infoHeight = (int)Math.Ceiling(Math.Max(coords.Height, hex.Height) + 2 * pad);
        var (lx, ly) = SelectionMath.PlaceBeside(c.X, c.Y, size, size + infoHeight, (int)Math.Round(20 * s), _local);

        var outline = new Rect(lx - 1, ly - 1, size + 2, size + infoHeight + 2);
        DrawFrame(dc, outline, Shadow, 1);

        // Pixels ampliados sem suavização, com grade e o pixel central marcado.
        var box = new Rect(lx, ly, size, size);
        dc.PushClip(new RectangleGeometry(box));
        dc.DrawRectangle(Brushes.Black, null, box); // fora da tela fica preto
        var m = Matrix.Identity;
        m.Translate(-(c.X - LoupeRadius), -(c.Y - LoupeRadius));
        m.Scale(zoom, zoom);
        m.Translate(lx, ly);
        dc.PushTransform(new MatrixTransform(m));
        dc.DrawImage(_image, new Rect(0, 0, _local.Width, _local.Height));
        dc.Pop();
        for (var i = 1; i < cells; i++)
        {
            dc.DrawRectangle(GridLine, null, new Rect(lx + i * zoom, ly, 1, size));
            dc.DrawRectangle(GridLine, null, new Rect(lx, ly + i * zoom, size, 1));
        }
        var center = new Rect(lx + LoupeRadius * zoom, ly + LoupeRadius * zoom, zoom, zoom);
        DrawFrame(dc, center, Brushes.Black, 1);
        center.Inflate(-1, -1);
        DrawFrame(dc, center, Brushes.White, 1);
        dc.Pop();

        // Faixa de baixo: coordenadas à esquerda; amostra e código da cor à direita.
        var info = new Rect(lx, ly + size, size, infoHeight);
        dc.DrawRectangle(PillBackground, null, info);
        dc.DrawText(coords, new Point(info.X + pad, info.Y + pad));
        var hexX = info.Right - pad - hex.Width;
        dc.DrawText(hex, new Point(hexX, info.Y + pad));
        var swatchSize = Math.Round(hex.Height * 0.8);
        var swatch = new Rect(Math.Round(hexX - swatchSize - 4 * s), Math.Round(info.Y + (infoHeight - swatchSize) / 2), swatchSize, swatchSize);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)), null, swatch);
        swatch.Inflate(1, 1);
        DrawFrame(dc, swatch, TextDim, 1);
    }

    private FormattedText Text(string text, double size, Brush brush, bool bold = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? FontBold : Font, size, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static (double Width, double Height) PillSize(FormattedText text, double s) =>
        (Math.Ceiling(text.Width + 16 * s), Math.Ceiling(text.Height + 6 * s));

    private static void DrawPill(DrawingContext dc, FormattedText text, double x, double y, double s)
    {
        var (w, h) = PillSize(text, s);
        var rect = new Rect(Math.Round(x), Math.Round(y), w, h);
        dc.DrawRoundedRectangle(PillBackground, null, rect, 5 * s, 5 * s);
        dc.DrawText(text, new Point(rect.X + 8 * s, rect.Y + 3 * s));
    }

    /// <summary>Moldura por dentro do retângulo, feita de retângulos cheios (nítida em qualquer escala).</summary>
    private static void DrawFrame(DrawingContext dc, Rect r, Brush brush, double t)
    {
        if (r.Width <= 0 || r.Height <= 0)
            return;
        var inner = Math.Max(0, r.Height - 2 * t);
        dc.DrawRectangle(brush, null, new Rect(r.X, r.Y, r.Width, Math.Min(t, r.Height)));
        dc.DrawRectangle(brush, null, new Rect(r.X, Math.Max(r.Y, r.Bottom - t), r.Width, Math.Min(t, r.Height)));
        dc.DrawRectangle(brush, null, new Rect(r.X, r.Y + t, Math.Min(t, r.Width), inner));
        dc.DrawRectangle(brush, null, new Rect(Math.Max(r.X, r.Right - t), r.Y + t, Math.Min(t, r.Width), inner));
    }

    private static Rect ToRect(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
