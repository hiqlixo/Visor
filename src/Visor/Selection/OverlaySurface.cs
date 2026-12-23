using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;

namespace Visor.Selection;

/// <summary>
/// Desenha a tela congelada de um monitor e cuida da seleção. Tudo é desenhado em pixels
/// físicos (uma escala 1/DPI no topo), para linhas de 1 px nítidas e coordenadas exatas.
/// </summary>
internal sealed class OverlaySurface : FrameworkElement
{
    private const int LoupeRadius = 8;   // 17×17 pixels na lupa
    private const int DragThreshold = 3; // abaixo disso, soltar o botão conta como clique (encaixa na janela)
    private const int ZoomFactor = 10;   // Z segurado: cada pixel vira uma célula de 10 × 10 na tela

    private static readonly Typeface Font = new("Segoe UI");
    private static readonly Typeface FontBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush Dim = Frozen(Color.FromArgb(0x50, 0, 0, 0));
    private static readonly Brush DimStrong = Frozen(Color.FromArgb(0x80, 0, 0, 0));
    private static readonly Brush Shadow = Frozen(Color.FromArgb(0xA0, 0, 0, 0));
    private static readonly Brush Accent = Ui.Theme.Accent;
    private static readonly Brush Guide = Frozen(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    private static readonly Brush GuideShadow = Frozen(Color.FromArgb(0x70, 0, 0, 0));
    private static readonly Brush GridLine = Frozen(Color.FromArgb(0x38, 0, 0, 0));
    private static readonly Brush PillBackground = Frozen(Color.FromArgb(0xEB, Ui.Palette.Popup.R, Ui.Palette.Popup.G, Ui.Palette.Popup.B));
    private static readonly Brush TextDim = Frozen(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
    private static readonly Brush RulerLine = Frozen(Color.FromRgb(0xF4, 0x72, 0xB6));

    private readonly SelectionSession _session;
    private readonly MonitorInfo _monitor;
    private readonly BitmapSource _image; // a parte da tela congelada deste monitor
    private readonly PixelRect _local;    // (0, 0, largura, altura) do monitor

    private (int X, int Y)? _cursor;      // pixel da imagem sob o mouse, em coordenadas do monitor
    private (int X, int Y) _screen;       // pixel da tela onde o mouse está (sem o zoom, o mesmo de _cursor)
    private (int X, int Y)? _zoom;        // Z segurado: o pixel em volta do qual a tela está ampliada
    private (int X, int Y) _start, _end, _last;
    private (int X, int Y)? _colorPoint;  // conta-gotas: onde o botão foi apertado (a cor sai ao soltar)
    private bool _dragging;
    private bool _selecting;              // arrastou além do limite de clique
    private WindowInfo? _hover;
    private PixelRect _hoverRect;         // o que um clique pega (a área marcada), recortado ao monitor
    private readonly SmartArea? _smart;   // reconhecer áreas: null quando desligado
    private AreasFound _found = new([]);  // as caixas em volta do mouse (coordenadas virtuais), da menor para a maior
    private PixelRect _areasWithin;       // a janela (cortada ao monitor) em que elas foram achadas
    private int _level;                   // a escolhida com a roda: 0 = a menor; depois delas, a janela e o monitor
    private (PixelRect Box, PixelRect Rect)? _choice; // o que a roda escolheu, enquanto o mouse está na caixa em que ela girou
    private ((int X, int Y) Point, PixelRect Within)? _areasWanted; // pedido que espera a conta em andamento
    private bool _areasRunning;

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
        if (session.Smart)
            _smart = new SmartArea(snapshot.Pixels, snapshot.Bounds);
        Focusable = true;
        // A lupa amplia pixels sem suavizar; a imagem principal é desenhada 1:1, então não muda nada nela.
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);

        if (monitor.Bounds.Contains(cursor.X, cursor.Y))
        {
            var local = (cursor.X - monitor.Bounds.X, cursor.Y - monitor.Bounds.Y);
            _cursor = local;
            _screen = local;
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
        _screen = end;
        InvalidateVisual();
    }

    /// <summary>Só para imagens de demonstração: o mouse solto no pixel <paramref name="screen"/> da tela, com ou sem o zoom.</summary>
    internal void PreviewHover((int X, int Y) screen)
    {
        _dragging = _selecting = false;
        _screen = screen;
        var p = FromScreen(screen);
        _cursor = _last = p;
        UpdateHover(p);
        InvalidateVisual();
    }

    /// <summary>Só para os testes: o zoom de 10× em volta de <paramref name="anchor"/>, com o mouse no pixel <paramref name="screen"/> da tela.</summary>
    internal void PreviewZoom((int X, int Y) anchor, (int X, int Y) screen)
    {
        _zoom = anchor;
        _screen = screen;
        var p = FromScreen(screen);
        _cursor = _last = p;
        UpdateHover(p);
        InvalidateVisual();
    }

    public bool Zoomed => _zoom is not null;

    /// <summary>
    /// Z apertado: a tela do monitor fica 10× maior em volta do pixel do mouse (como no Shottr 1.10). O mouse
    /// continua andando pela tela, e cada 10 px dele é um pixel da imagem: dá para acertar a borda sem a lupa.
    /// </summary>
    public void ZoomIn()
    {
        if (_zoom is not null || _cursor is not { } c)
            return;
        _zoom = c; // sem zoom, o pixel da imagem é o da tela: o mouse fica no meio da célula dele
        _screen = c;
        InvalidateVisual();
    }

    /// <summary>
    /// Z solto: volta ao tamanho normal. Com <paramref name="moveCursor"/>, o cursor vai para o pixel que estava
    /// sob ele na tela ampliada, para a seleção continuar de onde estava.
    /// </summary>
    public void ZoomOut(bool moveCursor)
    {
        if (_zoom is null)
            return;
        _zoom = null;
        if (_cursor is { } c)
        {
            _screen = c;
            if (moveCursor && !_session.Detached)
                _session.MoveCursor(c.X + _monitor.Bounds.X, c.Y + _monitor.Bounds.Y);
        }
        InvalidateVisual();
    }

    /// <summary>Com o zoom, setas e WASD andam um pixel da imagem (o cursor vai para o meio da célula); sem ele, false.</summary>
    public bool Nudge(int dx, int dy)
    {
        if (_zoom is null || _cursor is not { } c)
            return false;
        var x = Math.Clamp(c.X + dx, 0, _local.Width - 1);
        var y = Math.Clamp(c.Y + dy, 0, _local.Height - 1);
        var sx = Math.Clamp(CenterX(x), 0, _local.Width - 1);
        var sy = Math.Clamp(CenterY(y), 0, _local.Height - 1);
        _session.MoveCursor(sx + _monitor.Bounds.X, sy + _monitor.Bounds.Y);
        return true;
    }

    /// <summary>Com o zoom, o pixel da imagem sob o mouse em coordenadas virtuais (Enter, C); sem ele, null.</summary>
    public (int X, int Y)? ZoomedPixel() =>
        _zoom is not null && _cursor is { } c ? (c.X + _monitor.Bounds.X, c.Y + _monitor.Bounds.Y) : null;

    private int Cell => _zoom is null ? 1 : ZoomFactor;

    // Onde começa, na tela, a coluna (ou a linha) de um pixel da imagem; sem o zoom, é ele mesmo.
    private int ViewX(int x) => _zoom is { } a ? SelectionMath.Zoomed(x, a.X, ZoomFactor) : x;

    private int ViewY(int y) => _zoom is { } a ? SelectionMath.Zoomed(y, a.Y, ZoomFactor) : y;

    // O meio da célula, onde passam as guias e a régua (sem o zoom, o próprio pixel).
    private int CenterX(int x) => ViewX(x) + Cell / 2;

    private int CenterY(int y) => ViewY(y) + Cell / 2;

    private Rect View(PixelRect r) => new(ViewX(r.X), ViewY(r.Y), ViewX(r.Right) - ViewX(r.X), ViewY(r.Bottom) - ViewY(r.Y));

    public void ClearCursor()
    {
        if (_cursor is null || _dragging)
            return;
        _cursor = null;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _session.CursorOn(this);
        if (_zoom is not null && !_session.Detached && !Keyboard.IsKeyDown(Key.Z))
        {
            ZoomOut(moveCursor: true); // o Z foi solto sem a janela ver (o foco estava em outro lugar)
            return;
        }
        var screen = ScreenPixel(e.GetPosition(this));
        if (_session.SlowDown() is { } placed) // Ctrl segurado: o cursor foi posto mais perto
            screen = (Math.Clamp(placed.X - _monitor.Bounds.X, 0, _local.Width - 1), Math.Clamp(placed.Y - _monitor.Bounds.Y, 0, _local.Height - 1));
        _screen = screen;
        var p = FromScreen(screen);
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

        var area = _selecting ? Selection.Offset(_monitor.Bounds.X, _monitor.Bounds.Y) : ClickArea();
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

    /// <summary>
    /// O que um clique pega: a área marcada pela roda (uma caixa reconhecida), a janela inteira (mesmo se passar
    /// para outro monitor) ou o monitor.
    /// </summary>
    private PixelRect ClickArea() => Levels()[CurrentLevel] switch
    {
        (HoverKind.Area, var area) => area,
        (HoverKind.Window, _) when _hover is not null => _hover.Bounds.Intersect(_session.Snapshot.Bounds),
        _ => _monitor.Bounds,
    };

    private enum HoverKind
    {
        Area,
        Window,
        Monitor,
    }

    /// <summary>Os níveis da roda, do menor ao maior (coordenadas virtuais): as caixas reconhecidas, a janela e o monitor.</summary>
    private List<(HoverKind Kind, PixelRect Rect)> Levels()
    {
        var levels = _found.Areas.Select(a => (HoverKind.Area, a)).ToList();
        if (_hover is not null)
            levels.Add((HoverKind.Window, _hover.Bounds.Intersect(_monitor.Bounds)));
        if (_hover is null || levels[^1].Item2 != _monitor.Bounds)
            levels.Add((HoverKind.Monitor, _monitor.Bounds));
        return levels;
    }

    private int CurrentLevel => Math.Clamp(_level, 0, Levels().Count - 1);

    /// <summary>A área que um clique pegaria agora (testes), em coordenadas virtuais.</summary>
    internal PixelRect HoverArea => ClickArea();

    /// <summary>As caixas reconhecidas em volta do mouse agora, da menor para a maior (coordenadas virtuais).</summary>
    internal IReadOnlyList<PixelRect> Areas => _found.Areas;

    /// <summary>Roda para cima: a área seguinte, maior (até a janela e o monitor); para baixo, a menor.</summary>
    internal void ChangeLevel(int delta)
    {
        if (Mode != SelectionMode.Area || _dragging)
            return;
        var level = Math.Clamp(CurrentLevel + delta, 0, Levels().Count - 1);
        if (level == CurrentLevel)
            return;
        _level = level;
        _choice = level > 0 && _found.Areas.Count > 0 ? (_found.Areas[0], Levels()[level].Rect) : null;
        ApplyHoverRect();
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        ChangeLevel(e.Delta > 0 ? 1 : -1);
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
        DrawScreen(dc);

        if (_selecting)
        {
            var selection = Selection;
            var view = View(selection);
            DrawDim(dc, view, DimStrong);
            // Moldura por fora da seleção: os pixels escolhidos ficam todos à mostra.
            var frame = view;
            frame.Inflate(1, 1);
            DrawFrame(dc, frame, Brushes.White, 1);
            frame.Inflate(1, 1);
            DrawFrame(dc, frame, Shadow, 1);
            DrawSizeLabel(dc, selection, view, s);
        }
        else if (Mode == SelectionMode.Measure && _cursor is { } measured)
        {
            DrawRuler(dc, measured, s);
        }
        else if (Mode == SelectionMode.Area && _cursor is not null)
        {
            var hover = View(_hoverRect);
            DrawDim(dc, hover, Dim);
            DrawFrame(dc, hover, Accent, Math.Max(2, Math.Round(2 * s)));
            DrawWindowLabel(dc, hover, s);
        }
        else if (Mode == SelectionMode.Area)
        {
            DrawDim(dc, null, Dim);
        }

        if (_cursor is { } c)
        {
            if (!_selecting && Mode != SelectionMode.Measure)
                DrawGuides(dc, c);
            if (_zoom is not null)
                DrawCell(dc, c);
            if (_session.LoupeVisible)
                DrawLoupe(dc, c, s);
            if (!_dragging)
                DrawHint(dc, s);
        }
        dc.Pop();
    }

    /// <summary>A tela congelada; com o zoom, ampliada em volta do pixel do Z e com a grade dos pixels.</summary>
    private void DrawScreen(DrawingContext dc)
    {
        var full = new Rect(0, 0, _local.Width, _local.Height);
        if (_zoom is not { } a)
        {
            dc.DrawImage(_image, full);
            return;
        }
        dc.PushClip(new RectangleGeometry(full));
        var m = Matrix.Identity;
        m.Translate(-a.X, -a.Y);
        m.Scale(ZoomFactor, ZoomFactor);
        m.Translate(a.X - ZoomFactor / 2, a.Y - ZoomFactor / 2);
        dc.PushTransform(new MatrixTransform(m));
        dc.DrawImage(_image, full);
        dc.Pop();
        var (left, top) = FromScreen((0, 0));
        var (right, bottom) = FromScreen((_local.Width - 1, _local.Height - 1));
        for (var x = left + 1; x <= right; x++)
            dc.DrawRectangle(GridLine, null, new Rect(ViewX(x), 0, 1, _local.Height));
        for (var y = top + 1; y <= bottom; y++)
            dc.DrawRectangle(GridLine, null, new Rect(0, ViewY(y), _local.Width, 1));
        dc.Pop();
    }

    /// <summary>Com o zoom, a célula do pixel sob o mouse, marcada como a do meio da lupa.</summary>
    private void DrawCell(DrawingContext dc, (int X, int Y) c)
    {
        var cell = new Rect(ViewX(c.X), ViewY(c.Y), ZoomFactor, ZoomFactor);
        DrawFrame(dc, cell, Brushes.Black, 1);
        cell.Inflate(-1, -1);
        DrawFrame(dc, cell, Brushes.White, 1);
    }

    /// <summary>Medida da régua no pixel (coordenadas do monitor), limitada ao monitor.</summary>
    private PixelRect RulerAt((int X, int Y) p) =>
        Ruler.Measure(_session.Snapshot, p.X + _monitor.Bounds.X, p.Y + _monitor.Bounds.Y, _monitor.Bounds);

    /// <summary>Régua: linhas do cursor até onde a cor muda, com marcas nas pontas e a medida.</summary>
    private void DrawRuler(DrawingContext dc, (int X, int Y) c, double s)
    {
        var span = RulerAt(c).Offset(-_monitor.Bounds.X, -_monitor.Bounds.Y);
        var view = View(span);
        int cx = CenterX(c.X), cy = CenterY(c.Y);
        var tick = Math.Max(4, Math.Round(4 * s));
        // Contorno escuro de 3 px por baixo da linha de 1 px: aparece em fundo claro e escuro.
        dc.DrawRectangle(Shadow, null, new Rect(view.X, cy - 1, view.Width, 3));
        dc.DrawRectangle(Shadow, null, new Rect(cx - 1, view.Y, 3, view.Height));
        dc.DrawRectangle(RulerLine, null, new Rect(view.X, cy, view.Width, 1));
        dc.DrawRectangle(RulerLine, null, new Rect(cx, view.Y, 1, view.Height));
        dc.DrawRectangle(RulerLine, null, new Rect(view.X, cy - tick, 1, 2 * tick + 1));
        dc.DrawRectangle(RulerLine, null, new Rect(view.Right - 1, cy - tick, 1, 2 * tick + 1));
        dc.DrawRectangle(RulerLine, null, new Rect(cx - tick, view.Y, 2 * tick + 1, 1));
        dc.DrawRectangle(RulerLine, null, new Rect(cx - tick, view.Bottom - 1, 2 * tick + 1, 1));

        var text = Text($"{span.Width} × {span.Height}", 12 * s, Brushes.White, bold: true);
        var (w, h) = PillSize(text, s);
        var x = Math.Clamp(_screen.X + 10 * s, 0, Math.Max(0, _local.Width - w));
        var y = Math.Clamp(_screen.Y - h - 10 * s, 0, Math.Max(0, _local.Height - h));
        DrawPill(dc, text, x, y, s);
    }

    private void UpdateHover((int X, int Y) p)
    {
        int vx = p.X + _monitor.Bounds.X, vy = p.Y + _monitor.Bounds.Y;
        var hover = SelectionMath.WindowAt(_session.Snapshot.Windows, vx, vy);
        var within = hover?.Bounds.Intersect(_monitor.Bounds) ?? _monitor.Bounds;
        if (within.IsEmpty)
            within = _monitor.Bounds;
        if (hover != _hover)
            (_level, _choice) = (0, null);
        _hover = hover;
        if (_smart is not null)
        {
            // Dentro da menor caixa já achada (e na mesma janela), as caixas continuam valendo: a conta só é refeita
            // quando o mouse sai dela ou passa em cima de outra cor, que pode ser uma caixa menor (o botão do cartão).
            if (_areasWithin != within)
            {
                if (_found.Areas.Count > 0)
                    _level = 0;
                (_found, _choice) = (new([]), null);
            }
            else if (_found.Areas.Count > 0 && !_found.Areas[0].Contains(vx, vy))
            {
                // Saiu da menor: as de fora que ainda contêm o mouse ficam até a conta nova.
                _found = new([.. _found.Areas.SkipWhile(a => !a.Contains(vx, vy))]);
                ApplyChoice(vx, vy);
            }
            if (!_smart.StaysIn(_found, vx, vy, within))
                RequestAreas((vx, vy), within);
        }
        ApplyHoverRect();
    }

    private void ApplyHoverRect()
    {
        var rect = Levels()[CurrentLevel].Rect.Intersect(_monitor.Bounds).Offset(-_monitor.Bounds.X, -_monitor.Bounds.Y);
        _hoverRect = rect.IsEmpty ? _local : rect;
    }

    /// <summary>
    /// Acha as caixas em volta do ponto. Sem janelas (testes), na hora; na tela, numa thread à parte, uma conta de
    /// cada vez (o fundo de uma página inteira leva dezenas de ms): enquanto isso fica o encaixe na janela, e o mouse
    /// que andou durante a conta pede de novo para onde está.
    /// </summary>
    private void RequestAreas((int X, int Y) point, PixelRect within)
    {
        if (_session.Detached)
        {
            ReceiveAreas(within, _smart!.Look(point.X, point.Y, within));
            return;
        }
        _areasWanted = (point, within);
        if (_areasRunning)
            return;
        _areasWanted = null;
        _areasRunning = true;
        var smart = _smart!;
        Task.Run(() => smart.Look(point.X, point.Y, within)).ContinueWith(task => Dispatcher.BeginInvoke(() =>
        {
            _areasRunning = false;
            if (task.IsCompletedSuccessfully)
                ReceiveAreas(within, task.Result);
            else if (task.Exception is { } ex)
                Infrastructure.Log.Error("Falha ao reconhecer as áreas da seleção", ex);
            if (_areasWanted is { } next)
            {
                _areasWanted = null;
                if (_areasWithin != next.Within || !smart.StaysIn(_found, next.Point.X, next.Point.Y, next.Within))
                    RequestAreas(next.Point, next.Within);
            }
        }), TaskScheduler.Default);
    }

    private void ReceiveAreas(PixelRect within, AreasFound found)
    {
        var areas = found.Areas;
        if (_dragging || _cursor is not { } c || areas.Count == 0)
            return;
        // O mouse saiu da janela, ou da caixa, enquanto a conta corria: fica para o pedido seguinte.
        int vx = c.X + _monitor.Bounds.X, vy = c.Y + _monitor.Bounds.Y;
        if (SelectionMath.WindowAt(_session.Snapshot.Windows, vx, vy) != _hover || !areas[0].Contains(vx, vy))
            return;
        if (_found.Areas.Count > 0 && _areasWithin == within && _found.Areas[0].Contains(vx, vy))
        {
            // Já dentro de uma caixa: a nova tem de ser menor e ter cara de caixa (uma letra de título não conta), e as
            // de fora continuam as mesmas. Sem nada menor, a caixa de antes fica, com o que se sabe agora do dentro dela.
            var outer = _found.Areas[0];
            if (areas[0] == outer)
            {
                _found = _found with { Inside = Together(_found.Inside, found.Inside) };
                return;
            }
            if (!found.LooksLikeBox || !Inside(areas[0], outer))
                return;
            found = found with { Areas = [.. areas.TakeWhile(a => a != outer && Inside(a, outer)), .. _found.Areas] };
        }
        _found = found;
        _areasWithin = within;
        ApplyChoice(vx, vy);
        ApplyHoverRect();
        InvalidateVisual();

        static bool Inside(PixelRect inner, PixelRect outer) => inner.Intersect(outer) == inner;

        // Um ícone pequeno demais para ser caixa passa a contar como parte dela: não precisa de outra conta.
        static bool[]? Together(bool[]? before, bool[]? now) => before is null || now is null ? before ?? now : [.. before.Zip(now, (a, b) => a || b)];
    }

    /// <summary>
    /// O nível da roda nas caixas de agora: o que ela escolheu continua escolhido enquanto o mouse está na caixa em que
    /// ela girou, mesmo passando por um botão no caminho; fora dela, volta para a menor.
    /// </summary>
    private void ApplyChoice(int vx, int vy)
    {
        if (_choice is { } choice && !choice.Box.Contains(vx, vy))
            _choice = null;
        _level = _choice is { Rect: var chosen } ? Math.Max(0, Levels().FindIndex(l => l.Rect == chosen)) : 0;
    }

    /// <summary>Pixel da imagem sob uma posição do mouse (em DIPs); com o zoom, desfaz a ampliação.</summary>
    private (int X, int Y) ToPixel(Point p) => FromScreen(ScreenPixel(p));

    /// <summary>Pixel físico da tela sob uma posição do mouse (em DIPs).</summary>
    private (int X, int Y) ScreenPixel(Point p)
    {
        var s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return (SelectionMath.ToPixel(p.X, s, _local.Width), SelectionMath.ToPixel(p.Y, s, _local.Height));
    }

    private (int X, int Y) FromScreen((int X, int Y) screen) => _zoom is { } a
        ? (SelectionMath.Unzoom(screen.X, a.X, ZoomFactor, _local.Width), SelectionMath.Unzoom(screen.Y, a.Y, ZoomFactor, _local.Height))
        : screen;

    /// <summary>Escurece tudo menos <paramref name="focus"/> (na tela; com o zoom, pode passar das bordas).</summary>
    private void DrawDim(DrawingContext dc, Rect? focus, Brush brush)
    {
        double w = _local.Width, h = _local.Height;
        if (focus is not { } f)
        {
            dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
            return;
        }
        double left = Math.Clamp(f.X, 0, w), top = Math.Clamp(f.Y, 0, h), right = Math.Clamp(f.Right, 0, w), bottom = Math.Clamp(f.Bottom, 0, h);
        if (right <= left || bottom <= top)
        {
            dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
            return;
        }
        dc.DrawRectangle(brush, null, new Rect(0, 0, w, top));
        dc.DrawRectangle(brush, null, new Rect(0, bottom, w, h - bottom));
        dc.DrawRectangle(brush, null, new Rect(0, top, left, bottom - top));
        dc.DrawRectangle(brush, null, new Rect(right, top, w - right, bottom - top));
    }

    /// <summary>
    /// A cruz que atravessa o monitor: linha clara de 1 px sobre um contorno escuro de 3 px, como a da
    /// régua. Só branca, sumia em páginas brancas.
    /// </summary>
    private void DrawGuides(DrawingContext dc, (int X, int Y) c)
    {
        int x = CenterX(c.X), y = CenterY(c.Y);
        dc.DrawRectangle(GuideShadow, null, new Rect(x - 1, 0, 3, _local.Height));
        dc.DrawRectangle(GuideShadow, null, new Rect(0, y - 1, _local.Width, 3));
        dc.DrawRectangle(Guide, null, new Rect(x, 0, 1, _local.Height));
        dc.DrawRectangle(Guide, null, new Rect(0, y, _local.Width, 1));
    }

    /// <param name="view">A seleção na tela (com o zoom, ampliada).</param>
    private void DrawSizeLabel(DrawingContext dc, PixelRect selection, Rect view, double s)
    {
        var text = Text($"{selection.Width} × {selection.Height}", 12 * s, Brushes.White, bold: true);
        var (w, h) = PillSize(text, s);
        var x = Math.Clamp(view.X, 0, Math.Max(0, _local.Width - w));
        var y = view.Bottom + 6 * s;
        if (y + h > _local.Height)
            y = view.Y - h - 6 * s; // sem espaço embaixo: acima da seleção
        if (y < 0)
            y = view.Bottom - h - 6 * s; // seleção da altura da tela: por dentro
        y = Math.Clamp(y, 0, Math.Max(0, _local.Height - h)); // com o zoom, a seleção pode passar das bordas
        DrawPill(dc, text, x, y, s);
    }

    private void DrawWindowLabel(DrawingContext dc, Rect hover, double s)
    {
        var kind = Levels()[CurrentLevel].Kind;
        if (kind == HoverKind.Monitor && _hover is null && _found.Areas.Count == 0)
            return; // o papel de parede: o monitor, como antes
        var size = ClickArea();
        var title = kind == HoverKind.Window ? _hover!.Title : "";
        title = title.Length > 60 ? title[..59] + "…" : title;
        var text = Text(title.Length > 0 ? $"{title}   {size.Width} × {size.Height}" : $"{size.Width} × {size.Height}", 12 * s, Brushes.White);
        var (w, h) = PillSize(text, s);
        var x = Math.Clamp(hover.X + 8 * s, 0, Math.Max(0, _local.Width - w));
        var y = Math.Clamp(hover.Y + 8 * s, 0, Math.Max(0, _local.Height - h));
        DrawPill(dc, text, x, y, s);
    }

    private void DrawHint(DrawingContext dc, double s)
    {
        var text = Text(_session.Hint, 12 * s, TextDim);
        var (w, h) = PillSize(text, s);
        var workBottom = _monitor.WorkArea.Bottom - _monitor.Bounds.Y; // acima da barra de tarefas
        var y = workBottom - h - 28 * s;
        if (_screen.Y > y - 60 * s)
            y = 28 * s; // o cursor está perto da dica: ela sobe para o topo
        DrawPill(dc, text, (_local.Width - w) / 2, y, s);
    }

    /// <summary>
    /// A lupa ao lado do mouse: os pixels em volta ampliados, a posição e a cor. Com o zoom de 10×, a tela já
    /// mostra os pixels assim, então fica só a faixa da posição e da cor.
    /// </summary>
    private void DrawLoupe(DrawingContext dc, (int X, int Y) c, double s)
    {
        var magnify = _zoom is null;
        var zoom = Math.Max(4, (int)Math.Round(8 * s));
        var cells = 2 * LoupeRadius + 1;
        var size = cells * zoom;
        var boxHeight = magnify ? size : 0;
        int vx = c.X + _monitor.Bounds.X, vy = c.Y + _monitor.Bounds.Y;
        var color = _session.Snapshot.ColorAt(vx, vy);
        var coords = Text($"{vx}, {vy}", 11 * s, TextDim);
        var hex = Text($"#{color:X6}", 11 * s, Brushes.White, bold: true);
        var pad = Math.Round(6 * s);
        var infoHeight = (int)Math.Ceiling(Math.Max(coords.Height, hex.Height) + 2 * pad);
        var (lx, ly) = SelectionMath.PlaceBeside(_screen.X, _screen.Y, size, boxHeight + infoHeight, (int)Math.Round(20 * s), _local);

        var outline = new Rect(lx - 1, ly - 1, size + 2, boxHeight + infoHeight + 2);
        DrawFrame(dc, outline, Shadow, 1);
        if (magnify)
            DrawMagnified(dc, c, lx, ly, zoom);

        // Faixa de baixo: coordenadas à esquerda; amostra e código da cor à direita.
        var info = new Rect(lx, ly + boxHeight, size, infoHeight);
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

    /// <summary>Os pixels em volta do mouse ampliados sem suavização, com grade e o pixel central marcado.</summary>
    private void DrawMagnified(DrawingContext dc, (int X, int Y) c, int lx, int ly, int zoom)
    {
        var cells = 2 * LoupeRadius + 1;
        var size = cells * zoom;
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
        dc.DrawRoundedRectangle(PillBackground, null, rect, 7 * s, 7 * s);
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
