using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Annotating;
using Visor.Editor;

namespace Visor.Board;

/// <summary>
/// A área de desenho do quadro: sem bordas (a vista anda e dá zoom para qualquer lado), fundo claro com pontos, e as
/// mesmas anotações do editor (seta, linha, retângulo, elipse, caneta, texto, imagem) mais a nota adesiva. Os
/// gestos entram por <see cref="PointerDown"/>, <see cref="PointerMove"/> e <see cref="PointerUp"/> (em pixels da
/// tela), que os testes chamam sem mouse de verdade.
/// </summary>
internal sealed class BoardCanvas : FrameworkElement
{
    private enum Gesture { None, Pan, Move, Handle, Marquee, Create, Stroke, Erase }

    public static readonly Color PaperColor = Color.FromRgb(0xF8, 0xF9, 0xFA);
    private static readonly Brush Paper = Frozen(new SolidColorBrush(PaperColor));
    private static readonly Brush Dot = Frozen(new SolidColorBrush(Color.FromRgb(0xC9, 0xCD, 0xD3)));
    private static readonly Pen SelectionPen = FrozenPen(Ui.Theme.AccentColor, 1.5);
    private static Color Accent(byte alpha) => Color.FromArgb(alpha, Ui.Palette.Accent.R, Ui.Palette.Accent.G, Ui.Palette.Accent.B);

    private static readonly Pen GroupPen = FrozenPen(Accent(0x90), 1, dashed: true);
    private static readonly Pen HandlePen = FrozenPen(Ui.Theme.AccentColor, 1.5);
    private static readonly Brush MarqueeFill = Frozen(new SolidColorBrush(Accent(0x22)));
    private static readonly Pen MarqueePen = FrozenPen(Accent(0xB0), 1);

    /// <summary>Uma imagem vazia para o <see cref="Annotation.Render"/>: as anotações do quadro não leem a imagem de baixo.</summary>
    private static readonly ImagePixels Blank = ImagePixels.FromBgra(new byte[4], 1, 1, hasAlpha: true);

    // O desenho pronto de cada anotação (são imutáveis): mover a vista não refaz as curvas nem o texto.
    private static readonly ConditionalWeakTable<Annotation, Drawing> Drawings = new();

    /// <summary>O espaço entre os pontos do fundo, no quadro.</summary>
    public const double GridStep = 24;

    /// <summary>O tamanho de um retângulo, elipse ou nota feitos com um clique só (sem arrastar).</summary>
    public static readonly Size DefaultShape = new(160, 100);

    private Gesture _gesture;
    private Point _downScreen;
    private Point _lastScreen;
    private Point _downWorld;
    private bool _moved;
    private IReadOnlyList<Annotation>? _base;
    private IReadOnlyList<Annotation>? _preview;
    private Annotation? _creating;
    private List<Point>? _stroke;
    private Point _penPoint; // caneta: o ponto suavizado do traço
    private HashSet<int>? _erasing;
    private Handle _handle;
    private int _pressed = -1;
    private List<int> _marqueeBase = [];
    private Rect _marquee = Rect.Empty;
    private BoardView _view = BoardView.Default;
    private (int Index, Annotation? StandIn)? _editing;
    private int[] _selectionBefore = [];

    public BoardCanvas(BoardDocument document)
    {
        Document = document;
        Document.Changed += () =>
        {
            Selection.RemoveAll(i => i >= Document.Items.Count);
            InvalidateVisual();
        };
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public BoardDocument Document { get; }

    public BoardView View
    {
        get => _view;
        set
        {
            if (_view == value)
                return;
            _view = value;
            InvalidateVisual();
            ViewChanged?.Invoke();
        }
    }

    public BoardTool Tool { get; set; } = BoardTool.Select;

    public Color Color { get; set; } = DefaultColor;

    public static readonly Color DefaultColor = Color.FromRgb(0x21, 0x21, 0x21);
    public static readonly Color DefaultNote = Color.FromRgb(0xFD, 0xD8, 0x35);

    /// <summary>A cor da nota nova: a da barra, menos o preto de fábrica (nota cinza-escura quase nunca é o que se quer): aí, amarela.</summary>
    public Color NoteColor => Color == DefaultColor ? DefaultNote : Color;

    /// <summary>Espessura (ou tamanho da letra) do nível 0 a 2 da barra.</summary>
    public int SizeLevel { get; set; } = 1;

    public ShapeFill Fill { get; set; } = ShapeFill.None;

    /// <summary>Espaço segurado: qualquer ferramenta arrasta a vista.</summary>
    public bool SpaceHeld { get; set; }

    /// <summary>As posições selecionadas na lista do documento, em ordem.</summary>
    public List<int> Selection { get; } = [];

    /// <summary>
    /// O item que está sendo editado na caixa de texto: no lugar dele aparece <c>StandIn</c> (null = nada). A janela põe
    /// isto enquanto a caixa de digitação está aberta.
    /// </summary>
    public (int Index, Annotation? StandIn)? Editing
    {
        get => _editing;
        set
        {
            _editing = value;
            InvalidateVisual();
        }
    }

    public event Action? ViewChanged;

    public event Action? SelectionChanged;

    /// <summary>Pediram para escrever: num texto ou nota existente (índice) ou num texto novo nesse ponto do quadro.</summary>
    public event Action<int?, Point>? TextRequested;

    public bool IsBusy => _gesture != Gesture.None;

    public IReadOnlyList<Annotation> Shown => _preview ?? Document.Items;

    public double StrokeWidth => EditorPalette.Stroke[SizeLevel];

    /// <summary>Pontas da próxima seta: uma, duas ou nenhuma (a linha, como no editor).</summary>
    public ArrowEnds ArrowEnds { get; set; }

    public Rect VisibleWorld => View.Visible(RenderSize);

    public Point CenterWorld => View.ToWorld(new Point(RenderSize.Width / 2, RenderSize.Height / 2));

    public void Select(IEnumerable<int> indices)
    {
        Selection.Clear();
        Selection.AddRange(indices.Distinct().Order());
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (Selection.Count == 0)
            return;
        Select([]);
    }

    /// <summary>Troca os selecionados (cor, espessura, preenchimento), num passo só do desfazer.</summary>
    public void ApplyToSelection(Func<Annotation, Annotation> change)
    {
        if (Selection.Count == 0)
            return;
        Document.Commit(AnnotationList.Replace(Document.Items, Selection, change));
    }

    /// <summary>Acrescenta e seleciona.</summary>
    public void AddAndSelect(params Annotation[] added)
    {
        var start = Document.Items.Count;
        Document.Add(added);
        Select(Enumerable.Range(start, added.Length));
    }

    /// <summary>
    /// O item sob o ponto, do de cima para o de baixo. Primeiro vale o traço (ou o corpo dos que são cheios: imagem,
    /// nota, texto e formas preenchidas); se nenhum traço for tocado, o menor que contém o ponto (clicar dentro de um
    /// retângulo vazio pega ele).
    /// </summary>
    public int HitItem(Point world, IReadOnlyList<Annotation>? items = null)
    {
        items ??= Document.Items;
        var tolerance = 6 / View.Zoom;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (Touches(items[i], world, tolerance))
                return i;
        }
        var best = -1;
        var area = double.MaxValue;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            var bounds = items[i].Bounds;
            if (items[i].HitTest(world, tolerance) && bounds.Width * bounds.Height < area)
            {
                best = i;
                area = bounds.Width * bounds.Height;
            }
        }
        return best;
    }

    private static bool Touches(Annotation item, Point world, double tolerance) => IsSolid(item)
        ? item.HitTest(world, tolerance)
        : item.HitStroke(world, tolerance);

    private static bool IsSolid(Annotation item) => item switch
    {
        ImageAnnotation or NoteAnnotation or TextAnnotation => true,
        RectangleAnnotation r => r.Fill != ShapeFill.None,
        EllipseAnnotation e => e.Fill != ShapeFill.None,
        _ => false,
    };

    // ---- gestos ----

    public void PointerDown(Point screen, MouseButton button = MouseButton.Left, ModifierKeys modifiers = ModifierKeys.None, int clicks = 1)
    {
        CancelGesture();
        _downScreen = _lastScreen = screen;
        _downWorld = View.ToWorld(screen);
        _moved = false;
        if (button == MouseButton.Middle || (button == MouseButton.Left && (SpaceHeld || Tool == BoardTool.Hand)))
        {
            _gesture = Gesture.Pan;
            return;
        }
        if (button != MouseButton.Left)
            return;
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        var items = Document.Items;

        // As alças do selecionado valem com a seleção e com as ferramentas de formas (como no editor).
        if (Selection.Count == 1 && Tool is not (BoardTool.Pen or BoardTool.Highlighter or BoardTool.Eraser))
        {
            var handle = AnnotationHandles.At(items[Selection[0]], _downWorld, 8 / View.Zoom);
            if (handle != Handle.None)
            {
                _gesture = Gesture.Handle;
                _handle = handle;
                _base = items;
                return;
            }
        }

        switch (Tool)
        {
            case BoardTool.Select:
                var hit = HitItem(_downWorld);
                if (clicks >= 2)
                {
                    if (hit >= 0 && items[hit] is TextAnnotation or NoteAnnotation)
                        TextRequested?.Invoke(hit, _downWorld);
                    else if (hit < 0)
                        TextRequested?.Invoke(null, _downWorld); // dois cliques no vazio escrevem ali (como no tldraw)
                    return;
                }
                if (hit >= 0)
                {
                    if (shift)
                    {
                        if (Selection.Contains(hit))
                        {
                            Select(Selection.Where(i => i != hit).ToList());
                            return;
                        }
                        Select([.. Selection, hit]);
                    }
                    else if (!Selection.Contains(hit))
                    {
                        Select([hit]);
                    }
                    _pressed = hit;
                    _selectionBefore = [.. Selection];
                    _gesture = Gesture.Move;
                    _base = items;
                    if (modifiers.HasFlag(ModifierKeys.Alt))
                    {
                        // Alt + arrasto leva uma cópia (como no editor): as cópias entram por cima e são elas que andam.
                        var start = items.Count;
                        _base = [.. items, .. Selection.Select(i => items[i])];
                        Selection.Clear();
                        Selection.AddRange(Enumerable.Range(start, _base.Count - start));
                    }
                    return;
                }
                _marqueeBase = shift ? [.. Selection] : [];
                if (!shift)
                    ClearSelection();
                _marquee = Rect.Empty;
                _gesture = Gesture.Marquee;
                return;
            case BoardTool.Pen or BoardTool.Highlighter:
                ClearSelection();
                _stroke = [_downWorld];
                _penPoint = _downWorld;
                _gesture = Gesture.Stroke;
                InvalidateVisual();
                return;
            case BoardTool.Eraser:
                ClearSelection();
                _erasing = [];
                _gesture = Gesture.Erase;
                EraseAlong(_downWorld, _downWorld);
                return;
            case BoardTool.Text:
                var text = HitItem(_downWorld);
                TextRequested?.Invoke(text >= 0 && items[text] is TextAnnotation or NoteAnnotation ? text : null, _downWorld);
                return;
            default:
                _gesture = Gesture.Create;
                _creating = null;
                return;
        }
    }

    public void PointerMove(Point screen, ModifierKeys modifiers = ModifierKeys.None)
    {
        var world = View.ToWorld(screen);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        if ((screen - _downScreen).Length > 2)
            _moved = true;
        switch (_gesture)
        {
            case Gesture.Pan:
                View = View.Pan(screen - _lastScreen);
                break;
            case Gesture.Move when _moved:
                var delta = world - _downWorld;
                if (shift)
                    delta = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? new Vector(delta.X, 0) : new Vector(0, delta.Y); // só numa direção
                _preview = AnnotationList.Replace(_base!, Selection, a => a.Offset(delta));
                InvalidateVisual();
                break;
            case Gesture.Handle:
                var original = _base![Selection[0]];
                _preview = AnnotationList.Replace(_base, Selection, _ => AnnotationHandles.Drag(original, _handle, world, shift, 8 / View.Zoom));
                InvalidateVisual();
                break;
            case Gesture.Marquee:
                _marquee = new Rect(_downWorld, world);
                var inside = Document.Items.Select((item, i) => (item, i)).Where(p => _marquee.IntersectsWith(p.item.Bounds)).Select(p => p.i);
                Selection.Clear();
                Selection.AddRange(_marqueeBase.Union(inside).Order());
                InvalidateVisual();
                break;
            case Gesture.Create when _moved:
                _creating = Shape(_downWorld, world, shift);
                InvalidateVisual();
                break;
            case Gesture.Stroke:
                // O mesmo estabilizador da caneta do editor (configurações, "Suavizar o traço da caneta").
                _penPoint += (world - _penPoint) * EditorCanvas.Follow(EditorCanvas.PenSmoothing);
                if ((_penPoint - _stroke![^1]).Length * View.Zoom >= 1)
                {
                    _stroke.Add(_penPoint);
                    InvalidateVisual();
                }
                break;
            case Gesture.Erase:
                EraseAlong(View.ToWorld(_lastScreen), world);
                break;
        }
        _lastScreen = screen;
    }

    public void PointerUp(Point screen, ModifierKeys modifiers = ModifierKeys.None)
    {
        PointerMove(screen, modifiers);
        var gesture = _gesture;
        _gesture = Gesture.None;
        var preview = _preview;
        _preview = null;
        switch (gesture)
        {
            case Gesture.Move:
                if (_moved && preview is not null)
                    Document.Commit(preview);
                else if (_base is not null && _base.Count != Document.Items.Count)
                    Select(_selectionBefore); // Alt + clique sem arrastar: nenhuma cópia
                else if (!modifiers.HasFlag(ModifierKeys.Shift) && Selection.Count > 1 && _pressed >= 0)
                    Select([_pressed]); // clique sem arrastar num de vários selecionados: fica só ele
                break;
            case Gesture.Handle when preview is not null:
                Document.Commit(preview);
                break;
            case Gesture.Marquee:
                _marquee = Rect.Empty;
                SelectionChanged?.Invoke();
                break;
            case Gesture.Create:
                var shape = _creating ?? ClickShape(_downWorld);
                _creating = null;
                if (shape is not null)
                {
                    AddAndSelect(shape);
                    if (shape is NoteAnnotation)
                        TextRequested?.Invoke(Document.Items.Count - 1, _downWorld);
                }
                break;
            case Gesture.Stroke:
                var end = View.ToWorld(screen);
                if (_moved && end != _stroke![^1])
                    _stroke.Add(end); // o traço suavizado vai até onde o mouse parou
                var points = Geometry2D.Simplify(_stroke!, 0.5 / View.Zoom);
                _stroke = null;
                var color = Tool == BoardTool.Highlighter ? Color.FromArgb(0x66, Color.R, Color.G, Color.B) : Color;
                var width = Tool == BoardTool.Highlighter ? StrokeWidth * 4 : StrokeWidth;
                Document.Add(new FreehandAnnotation(points, color, width));
                break;
            case Gesture.Erase:
                var erased = _erasing!;
                _erasing = null;
                if (erased.Count > 0)
                    Document.Commit(AnnotationList.Remove(Document.Items, erased));
                break;
        }
        _base = null;
        _pressed = -1;
        InvalidateVisual();
    }

    /// <summary>Desiste do gesto no meio (Esc, a janela perdeu o mouse): nada muda no documento.</summary>
    public void CancelGesture()
    {
        if (_gesture == Gesture.None)
            return;
        _gesture = Gesture.None;
        _preview = null;
        _creating = null;
        _stroke = null;
        _erasing = null;
        _marquee = Rect.Empty;
        _base = null;
        if (Selection.Any(i => i >= Document.Items.Count))
            ClearSelection();
        InvalidateVisual();
    }

    /// <summary>A forma da ferramenta entre os dois pontos (Shift: quadrado, círculo, ângulos de 45°).</summary>
    private Annotation? Shape(Point from, Point to, bool shift)
    {
        var square = shift ? Geometry2D.SnapSquare(from, to) : to;
        return Tool switch
        {
            BoardTool.Rectangle => new RectangleAnnotation(new Rect(from, square), Color, StrokeWidth, Fill),
            BoardTool.Ellipse => new EllipseAnnotation(new Rect(from, square), Color, StrokeWidth, Fill),
            BoardTool.Note => new NoteAnnotation(new Rect(from, square), "", NoteColor),
            BoardTool.Arrow when ArrowEnds == ArrowEnds.Line => new LineAnnotation(from, shift ? Geometry2D.SnapAngle(from, to) : to, Color, StrokeWidth),
            BoardTool.Arrow => new ArrowAnnotation(from, shift ? Geometry2D.SnapAngle(from, to) : to, Color, StrokeWidth, BothEnds: ArrowEnds == ArrowEnds.Both),
            _ => null,
        };
    }

    /// <summary>Um clique sem arrastar: retângulo, elipse e nota no tamanho padrão, centrados no clique.</summary>
    private Annotation? ClickShape(Point at)
    {
        var size = Tool == BoardTool.Note ? new Size(NoteAnnotation.DefaultSide, NoteAnnotation.DefaultSide) : DefaultShape;
        var rect = new Rect(at.X - size.Width / 2, at.Y - size.Height / 2, size.Width, size.Height);
        return Tool switch
        {
            BoardTool.Rectangle => new RectangleAnnotation(rect, Color, StrokeWidth, Fill),
            BoardTool.Ellipse => new EllipseAnnotation(rect, Color, StrokeWidth, Fill),
            BoardTool.Note => new NoteAnnotation(rect, "", NoteColor),
            _ => null,
        };
    }

    /// <summary>A borracha apaga o que o caminho dela toca (em passos de 3 pixels da tela).</summary>
    private void EraseAlong(Point from, Point to)
    {
        var items = Document.Items;
        var tolerance = 6 / View.Zoom;
        var steps = Math.Max(1, (int)Math.Ceiling((to - from).Length * View.Zoom / 3));
        var before = _erasing!.Count;
        for (var s = 0; s <= steps; s++)
        {
            var point = from + (to - from) * s / steps;
            for (var i = 0; i < items.Count; i++)
            {
                if (!_erasing.Contains(i) && Touches(items[i], point, tolerance))
                    _erasing.Add(i);
            }
        }
        if (_erasing.Count != before)
            InvalidateVisual();
    }

    // ---- mouse de verdade ----

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Right)
            return; // o menu de clique direito é da janela
        Focus();
        PointerDown(e.GetPosition(this), e.ChangedButton, Keyboard.Modifiers, e.ClickCount);
        if (IsBusy)
            CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        if (IsBusy)
            PointerMove(position, Keyboard.Modifiers);
        else
            Cursor = CursorAt(position);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!IsBusy)
            return;
        PointerUp(e.GetPosition(this), Keyboard.Modifiers);
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (IsBusy)
            PointerUp(Mouse.GetPosition(this)); // soltou fora da janela ou outra janela tomou o mouse: termina como está
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var position = e.GetPosition(this);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            View = View.ZoomAt(position, View.Zoom * Math.Pow(1.0015, e.Delta)); // um giro (120) ≈ 20%
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            View = View.Pan(new Vector(e.Delta, 0));
        else
            View = View.Pan(new Vector(0, e.Delta));
        e.Handled = true;
    }

    private Cursor CursorAt(Point screen)
    {
        if (SpaceHeld || Tool == BoardTool.Hand)
            return Cursors.SizeAll;
        var world = View.ToWorld(screen);
        if (Selection.Count == 1 && Selection[0] < Document.Items.Count && Tool is not (BoardTool.Pen or BoardTool.Highlighter or BoardTool.Eraser))
        {
            var handle = AnnotationHandles.At(Document.Items[Selection[0]], world, 8 / View.Zoom);
            if (handle != Handle.None)
                return AnnotationHandles.CursorFor(handle);
        }
        return Tool switch
        {
            BoardTool.Select => HitItem(world) >= 0 ? Cursors.SizeAll : Cursors.Arrow,
            BoardTool.Pen or BoardTool.Highlighter => Cursors.Pen,
            BoardTool.Text => Cursors.IBeam,
            _ => Cursors.Cross,
        };
    }

    // ---- desenho ----

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        dc.DrawRectangle(Paper, null, new Rect(size));
        DrawGrid(dc, size);

        var items = Shown;
        var visible = VisibleWorld;
        visible.Inflate(64 / View.Zoom, 64 / View.Zoom);
        dc.PushTransform(new MatrixTransform(View.Matrix));
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (Editing is { } editing && editing.Index == i)
            {
                if (editing.StandIn is { } standIn)
                    dc.DrawDrawing(DrawingOf(standIn));
                continue;
            }
            if (!item.Bounds.IntersectsWith(visible))
                continue;
            var fading = _erasing?.Contains(i) == true;
            if (fading)
                dc.PushOpacity(0.25);
            dc.DrawDrawing(DrawingOf(item));
            if (fading)
                dc.Pop();
        }
        if (_creating is not null)
            _creating.Render(dc, Blank);
        if (_stroke is { Count: > 0 })
        {
            var color = Tool == BoardTool.Highlighter ? Color.FromArgb(0x66, Color.R, Color.G, Color.B) : Color;
            new FreehandAnnotation([.. _stroke], color, Tool == BoardTool.Highlighter ? StrokeWidth * 4 : StrokeWidth).Render(dc, Blank);
        }
        dc.Pop();

        DrawSelection(dc, items);
        if (!_marquee.IsEmpty)
            dc.DrawRectangle(MarqueeFill, MarqueePen, ScreenRect(_marquee));
    }

    /// <summary>Pontos a cada <see cref="GridStep"/> do quadro; afastando muito, a cada 2, 4… (nunca mais perto que 12 px).</summary>
    private void DrawGrid(DrawingContext dc, Size size)
    {
        var step = GridStep * View.Zoom;
        while (step < 12)
            step *= 2;
        var radius = Math.Clamp(step / 20, 0.8, 1.4);
        var dot = new GeometryDrawing(Dot, null, new EllipseGeometry(new Point(step / 2, step / 2), radius, radius));
        // Um quadrado transparente do tamanho do passo fixa o tamanho da peça (só o ponto deixaria a peça do tamanho dele).
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, step, step))));
        tile.Children.Add(dot);
        double ox = Mod(View.X - step / 2, step), oy = Mod(View.Y - step / 2, step);
        var brush = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(ox, oy, step, step),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None,
        };
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(size));
    }

    private static double Mod(double value, double step) => ((value % step) + step) % step;

    private void DrawSelection(DrawingContext dc, IReadOnlyList<Annotation> items)
    {
        var chosen = Selection.Where(i => i < items.Count && Editing?.Index != i).ToList();
        if (chosen.Count == 0)
            return;
        var group = Rect.Empty;
        foreach (var i in chosen)
        {
            var rect = ScreenRect(items[i].Bounds);
            rect.Inflate(3, 3);
            group.Union(rect);
            dc.DrawRectangle(null, SelectionPen, rect);
        }
        if (chosen.Count > 1)
        {
            group.Inflate(4, 4);
            dc.DrawRectangle(null, GroupPen, group);
            return;
        }
        if (_gesture is Gesture.Move && _moved)
            return; // arrastando: as alças só atrapalham
        foreach (var (kind, at) in AnnotationHandles.Of(items[chosen[0]]))
        {
            var point = View.ToScreen(at);
            if (AnnotationHandles.IsPoint(kind))
                dc.DrawEllipse(Brushes.White, HandlePen, point, 5, 5);
            else
                dc.DrawRectangle(Brushes.White, HandlePen, new Rect(point.X - 4.5, point.Y - 4.5, 9, 9));
        }
    }

    public Rect ScreenRect(Rect world)
    {
        var rect = world;
        rect.Transform(View.Matrix);
        return rect;
    }

    public static Drawing DrawingOf(Annotation item)
    {
        if (Drawings.TryGetValue(item, out var drawing))
            return drawing;
        var group = new DrawingGroup();
        using (var dc = group.Open())
            item.Render(dc, Blank);
        group.Freeze();
        Drawings.AddOrUpdate(item, group);
        return group;
    }

    /// <summary>Os itens desenhados numa imagem, com fundo branco e uma folga em volta (exportar e copiar).</summary>
    public static System.Windows.Media.Imaging.BitmapSource Render(IReadOnlyList<Annotation> items, double scale = 1, double margin = 24)
    {
        var bounds = AnnotationList.BoundsOf(items);
        if (bounds.IsEmpty)
            bounds = new Rect(0, 0, 1, 1);
        bounds.Inflate(margin, margin);
        // Até 16.000 px por lado e 100 MP: um quadro enorme sai menor em vez de falhar.
        scale = Math.Min(scale, Math.Min(16000 / bounds.Width, 16000 / bounds.Height));
        scale = Math.Min(scale, Math.Sqrt(100e6 / (bounds.Width * bounds.Height)));
        var width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -bounds.X * scale, -bounds.Y * scale));
            foreach (var item in items)
                dc.DrawDrawing(DrawingOf(item));
            dc.Pop();
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness, bool dashed = false)
    {
        var pen = new Pen(new SolidColorBrush(color), thickness);
        if (dashed)
            pen.DashStyle = new DashStyle([4, 3], 0);
        pen.Freeze();
        return pen;
    }
}
