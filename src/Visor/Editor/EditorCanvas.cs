using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Annotating;
using Visor.Capture;

namespace Visor.Editor;

/// <summary>
/// Mostra a captura com as anotações e transforma o mouse em anotações. Internamente tudo
/// está em pixels da imagem; Zoom = 1 é um pixel da imagem por pixel da tela.
/// </summary>
internal sealed class EditorCanvas : FrameworkElement
{
    private const double MinimumShape = 3;
    private static readonly Color Accent = Ui.Palette.Accent;
    private static readonly Brush CheckerDark = Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)));
    private static readonly Brush CheckerLight = Frozen(new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C)));
    private static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)));
    private static readonly Typeface LabelFont = new("Segoe UI");

    private readonly EditorDocument _document;
    private EditorTool _tool = EditorTool.Arrow;
    private double _zoom = 1;
    private Point _start;
    private bool _dragging;
    private Annotation? _preview;
    private Rect? _cropPreview;
    private List<int> _selection = []; // as selecionadas, em ordem; com uma só, ela tem as alças
    private int? _hiddenIndex;
    private Vector _move;
    private bool _moving;               // arrastando a anotação selecionada

    /// <summary>
    /// Suavização do traço da caneta, de 0 (desligada) a 3 (forte); o App põe a das configurações
    /// ("Suavizar o traço da caneta").
    /// </summary>
    public static int PenSmoothing { get; set; } = 2;

    /// <summary>Quanto do caminho até o mouse o traço anda a cada movimento, para cada nível de suavização.</summary>
    internal static double Follow(int level) => level switch
    {
        <= 0 => 1,
        1 => 0.5,
        2 => 0.3,
        _ => 0.18,
    };

    private int? _collapseTo;           // clique numa de várias selecionadas: soltar sem arrastar seleciona só ela
    private int? _editOnClick;          // ferramenta de texto num texto: soltar sem arrastar edita (arrastando, move)
    private Handle _handle;             // alça sendo arrastada
    private Annotation? _handleStart;   // a anotação como estava quando a alça foi pega
    private Annotation? _handlePreview; // e como fica com a alça onde está agora
    private BitmapSource? _liveFrame;
    private PenStroke? _stroke;         // o traço da caneta enquanto desenha
    private bool _duplicating;          // Alt + arrastar: move uma cópia, o original fica
    private Rect? _area;                // trecho marcado com a seleção: Ctrl+C copia só ele, Enter recorta
    private bool _marking;              // arrastando para marcar o trecho
    private Point? _measureFrom;        // régua: o primeiro clique já foi, e a linha segue o mouse até o segundo

    public EditorCanvas(EditorDocument document)
    {
        _document = document;
        _document.Changed += () =>
        {
            // Ctrl+Z ou Ctrl+Y no meio de um arrasto: os índices mudaram, e soltar gravaria a anotação
            // arrastada por cima de outra. O PointerUp zera o _dragging antes de gravar, então não cai aqui.
            if (_dragging || IsMeasuring)
                CancelGesture();
            if (_selection.Any(i => i >= _document.Annotations.Count))
                SelectMany(_selection);
            ClearArea(); // recorte, giro ou desfazer mudam o que o trecho marcava
            InvalidateMeasure();
            InvalidateVisual();
        };
        Focusable = true;
        FocusVisualStyle = null;
        // Sem cortar no tamanho do elemento: arrastando uma anotação para fora da imagem, a tela que vai crescer
        // aparece em volta (o ScrollViewer corta na janela); as alças nunca ficam pela metade na borda.
        ClipToBounds = false;
        Cursor = Cursors.Cross;
        UpdateScalingMode();
    }

    /// <summary>Clique com a ferramenta de texto (ou duplo clique num texto, com o índice dele).</summary>
    public event Action<Point, int?>? TextRequested;

    public event Action? ZoomChanged;

    public Color Color { get; set; } = EditorPalette.Swatches[0];

    public int SizeLevel { get; set; } = 1;

    /// <summary>Anotação escondida enquanto é editada numa caixa de texto.</summary>
    public int? HiddenIndex
    {
        get => _hiddenIndex;
        set
        {
            _hiddenIndex = value;
            InvalidateVisual();
        }
    }

    /// <summary>Mostrada no lugar da imagem base (a prévia dos ajustes).</summary>
    public BitmapSource? LiveFrame
    {
        get => _liveFrame;
        set
        {
            _liveFrame = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Num GIF animado, o quadro mostrado: a base é ele, e só as anotações que aparecem nele são desenhadas e
    /// respondem ao mouse.
    /// </summary>
    public int FrameIndex
    {
        get => _frameIndex;
        set
        {
            if (_frameIndex == value)
                return;
            _frameIndex = value;
            // A selecionada que não aparece no quadro novo sai da seleção (ficaria com alças sobre nada).
            if (_selection.Any(i => i < _document.Annotations.Count && !Shown(_document.Annotations[i])))
                SelectMany([.. _selection.Where(i => i < _document.Annotations.Count && Shown(_document.Annotations[i]))]);
            InvalidateVisual();
        }
    }

    private int _frameIndex;

    /// <summary>A anotação aparece no quadro mostrado (numa imagem parada, sempre).</summary>
    private bool Shown(Annotation annotation) => !_document.IsAnimated || annotation.ShowsOn(_frameIndex);

    /// <summary>Proporção do recorte (largura ÷ altura, deitado); null = livre.</summary>
    public double? CropRatio { get; set; }

    /// <summary>Pontas da próxima seta: uma, duas ou nenhuma (linha).</summary>
    public ArrowEnds ArrowEnds { get; set; }

    /// <summary>Preenchimento dos próximos retângulos e elipses.</summary>
    public ShapeFill Fill { get; set; }

    /// <summary>Como a ferramenta de esconder cobre os dados; começa sempre na tarja, que não deixa nada do original.</summary>
    public HideMode HideMode { get; set; }

    /// <summary>Como a ferramenta do ponteiro desenha a seta.</summary>
    public PointerLook PointerLook { get; set; }

    /// <summary>Pixelizar ou desfocar só o texto: o fundo da região continua como era.</summary>
    public bool TextOnly { get; set; }

    /// <summary>Número do próximo contador escolhido na barra; null = continua a sequência.</summary>
    public int? NextCounter { get; set; }

    /// <summary>O número que o próximo clique com o contador vai pôr.</summary>
    public int NextCounterNumber =>
        NextCounter ?? _document.Annotations.OfType<CounterAnnotation>().Select(c => c.Number).DefaultIfEmpty(0).Max() + 1;

    /// <summary>O trecho marcado com a seleção (pixels da imagem), ou null.</summary>
    public Rect? Area => _marking ? null : _area;

    /// <summary>O trecho foi marcado ou desmarcado.</summary>
    public event Action? AreaChanged;

    public EditorTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            CancelGesture();
            ClearArea();
            if (value != EditorTool.Select)
                Select(null);
            Cursor = value switch
            {
                EditorTool.Select => Cursors.Arrow,
                EditorTool.Text => Cursors.IBeam,
                EditorTool.Pen => Cursors.Pen,
                _ => Cursors.Cross,
            };
        }
    }

    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 0.05, 16);
            UpdateScalingMode();
            InvalidateMeasure();
            InvalidateVisual();
            ZoomChanged?.Invoke();
        }
    }

    /// <summary>A anotação selecionada, quando é uma só (com as alças); com várias ou nenhuma, null.</summary>
    public int? Selected => _selection.Count == 1 ? _selection[0] : null;

    /// <summary>A anotação selecionada, quando é uma só; null com várias ou nenhuma.</summary>
    public Annotation? SelectedAnnotation =>
        Selected is int index && index < _document.Annotations.Count ? _document.Annotations[index] : null;

    /// <summary>As posições selecionadas, em ordem (Shift + clique soma; Ctrl+A pega todas).</summary>
    public IReadOnlyList<int> Selection => _selection;

    /// <summary>As anotações selecionadas, de baixo para cima.</summary>
    public IReadOnlyList<Annotation> SelectedAnnotations =>
        [.. _selection.Where(i => i < _document.Annotations.Count).Select(i => _document.Annotations[i])];

    public bool IsBusy => _dragging;

    /// <summary>A régua espera o segundo clique (a vista ainda rola e amplia; Esc desiste).</summary>
    public bool IsMeasuring => _measureFrom is not null;

    /// <summary>DIPs por pixel da imagem.</summary>
    public double DipsPerPixel => _zoom / VisualTreeHelper.GetDpi(this).DpiScaleX;

    // Alcances na tela (em DIPs) convertidos para pixels da imagem, iguais em qualquer zoom.

    private double HandleReach => 7 / DipsPerPixel;

    private double HitTolerance => 4 / DipsPerPixel;

    /// <summary>Até quanto (em pixels da imagem) um arrasto ainda conta como clique.</summary>
    private double ClickSlop => 3 / DipsPerPixel;

    private double BendSnap => 6 / DipsPerPixel;

    // O canto do elemento é o da moldura, ou o da tela (o recorte, aumentado pelas anotações de fora).

    public Point ToImage(Point dip)
    {
        var (x, y) = _document.FrameInset;
        var extent = _document.Extent;
        return new(extent.X - x + dip.X / DipsPerPixel, extent.Y - y + dip.Y / DipsPerPixel);
    }

    public Point FromImage(Point image)
    {
        var (x, y) = _document.FrameInset;
        var extent = _document.Extent;
        return new((image.X - extent.X + x) * DipsPerPixel, (image.Y - extent.Y + y) * DipsPerPixel);
    }

    /// <summary>As ferramentas que começam um desenho fora da imagem (no fundo escuro em volta): a tela cresce até ele.</summary>
    public bool DrawsOutside => _pick is null && _tool is EditorTool.Arrow or EditorTool.Rectangle or EditorTool.Ellipse
        or EditorTool.Pen or EditorTool.Text or EditorTool.Counter or EditorTool.Pointer
        or EditorTool.Ruler; // a régua fica na imagem: um clique fora dela vale na borda

    /// <summary>Clique no fundo em volta da imagem (o canvas não recebe): com <see cref="DrawsOutside"/>, começa ali o gesto.</summary>
    public bool PointerDownOutside(MouseButtonEventArgs e)
    {
        if (!DrawsOutside || _dragging)
            return false;
        Focus();
        if (PointerDown(ToImage(e.GetPosition(this)), e.ClickCount, duplicate: Keyboard.Modifiers.HasFlag(ModifierKeys.Alt),
            add: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))
            CaptureMouse();
        return true;
    }

    public void Select(int? index) => SelectMany(index is int i ? [i] : []);

    /// <summary>Seleciona estas (as que existem); a barra passa a mostrar o que elas têm em comum.</summary>
    public void SelectMany(IEnumerable<int> indices)
    {
        var count = _document.Annotations.Count;
        List<int> next = [.. indices.Where(i => i >= 0 && i < count).Distinct().Order()];
        if (next.Count > 0)
            ClearArea();
        if (next.SequenceEqual(_selection))
            return;
        _selection = next;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>Shift + clique: soma a anotação à seleção, ou tira, se ela já estava.</summary>
    public void ToggleSelected(int index) =>
        SelectMany(_selection.Contains(index) ? _selection.Where(i => i != index) : [.. _selection, index]);

    /// <summary>Ctrl+A: todas as anotações.</summary>
    public void SelectAll() => SelectMany(Enumerable.Range(0, _document.Annotations.Count).Where(i => Shown(_document.Annotations[i])));

    /// <summary>Desmarca o trecho (Esc, outra ferramenta, uma edição).</summary>
    public void ClearArea()
    {
        if (_area is null && !_marking)
            return;
        _area = null;
        _marking = false;
        InvalidateVisual();
        AreaChanged?.Invoke();
    }

    /// <summary>A barra mostra a cor e o tamanho da anotação selecionada.</summary>
    public event Action? SelectionChanged;

    public void DeleteSelected()
    {
        if (_selection.Count == 0)
            return;
        var indices = _selection.ToArray();
        Select(null);
        _document.RemoveMany(indices);
    }

    /// <summary>As setas: as selecionadas andam juntas (um passo do desfazer por toque).</summary>
    public void NudgeSelected(Vector delta)
    {
        if (_selection.Count > 0 && !_dragging)
            _document.ReplaceMany(_selection, a => a.Offset(delta));
    }

    /// <summary>] e [: as selecionadas vão para cima de tudo ou para baixo de tudo, e continuam selecionadas.</summary>
    public void ReorderSelected(bool front)
    {
        if (_selection.Count == 0 || _dragging)
            return;
        var moved = _document.Reorder(_selection, front);
        SelectMany(moved);
    }

    public void CancelGesture()
    {
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();
        }
        _preview = null;
        _cropPreview = null;
        _move = default;
        _moving = false;
        _duplicating = false;
        _editOnClick = null;
        _collapseTo = null;
        _stroke = null;
        _measureFrom = null;
        _handle = Handle.None;
        _handleStart = _handlePreview = null;
        if (_marking)
            ClearArea();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(_document.OutputSize.Width * DipsPerPixel, _document.OutputSize.Height * DipsPerPixel);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var crop = _document.Crop;
        var k = DipsPerPixel;
        var annotations = _document.Annotations;
        var shown = new List<Annotation>(annotations.Count + 2);
        var selectedShapes = new List<Annotation>();
        var copies = new List<Annotation>();
        for (var i = 0; i < annotations.Count; i++)
        {
            if (i == HiddenIndex)
                continue;
            var annotation = annotations[i];
            if (!Shown(annotation))
                continue;
            if (_duplicating && _selection.Contains(i))
            {
                // Alt + arrastar: os originais ficam, e as cópias vão por cima de tudo, como ao colar.
                var copy = annotation.Offset(_move);
                copies.Add(copy);
                selectedShapes.Add(copy);
            }
            else if (_selection.Contains(i))
            {
                annotation = (_selection.Count == 1 ? _handlePreview : null) ?? (_move != default ? annotation.Offset(_move) : annotation);
                selectedShapes.Add(annotation);
            }
            shown.Add(annotation);
        }
        shown.AddRange(copies);
        if (_preview is not null)
            shown.Add(_preview);

        // O mesmo desenho da exportação (moldura incluída), na escala da tela.
        dc.PushTransform(new ScaleTransform(k, k));
        if (_document.Pixels.HasAlpha && _document.Frame is null)
        {
            var extent = _document.Extent;
            var canvas = _document.ExtentWith(shown);
            dc.DrawRectangle(Checkerboard(k), null, new Rect(canvas.X - extent.X, canvas.Y - extent.Y, canvas.Width, canvas.Height));
        }
        EditorRenderer.Draw(dc, _document, shown, overlay =>
        {
            if (_cropPreview is { } cropPreview)
                DrawCropPreview(overlay, crop, cropPreview, k);
            if (_area is { } area)
                DrawCropPreview(overlay, crop, area, k, marked: true);
            foreach (var shape in selectedShapes)
                DrawSelection(overlay, shape, k, handles: selectedShapes.Count == 1);
            if (_pick is not null)
                DrawPick(overlay, crop, _pickArea, k);
        }, _liveFrame, _frameIndex);
        dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        var modifiers = Keyboard.Modifiers;
        if (PointerDown(ToImage(e.GetPosition(this)), e.ClickCount, duplicate: modifiers.HasFlag(ModifierKeys.Alt), solid: modifiers.HasFlag(ModifierKeys.Control),
            add: modifiers.HasFlag(ModifierKeys.Shift)))
            CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e) =>
        PointerMove(ToImage(e.GetPosition(this)), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;
        e.Handled = true;
        PointerUp();
    }

    // Os gestos em si, em pixels da imagem. O mouse chama estes métodos; os testes também,
    // sem precisar de entrada do Windows.

    /// <summary>
    /// Começa um gesto. Retorna true se ele vira um arrasto (o mouse deve ser capturado). Com
    /// qualquer ferramenta, as alças da anotação selecionada vêm primeiro; com as de desenho, o traço
    /// dela também (a forma recém-desenhada continua selecionada e dá para ajustar na hora).
    /// </summary>
    /// <param name="duplicate">Alt: arrastar a anotação leva uma cópia dela e deixa o original.</param>
    /// <param name="solid">Ctrl: com uma ferramenta de caixa, a forma cobre a área de uma cor sob o clique (<see cref="SolidArea"/>).</param>
    /// <param name="add">Shift: com a seleção, soma a anotação clicada às selecionadas (ou tira, se já estava).</param>
    internal bool PointerDown(Point p, int clickCount = 1, bool duplicate = false, bool solid = false, bool add = false)
    {
        if (_pick is not null)
        {
            if (_pickPoint)
            {
                FinishPick(new Rect(p, new Size(0, 0)));
                return false;
            }
            _start = p;
            _pickArea = null;
            _dragging = true;
            return true;
        }
        if (_measureFrom is { } first)
        {
            // O segundo clique mede; num duplo clique (os dois no mesmo ponto), a régua continua à espera.
            if (CreateShape(first, p, add) is MeasureAnnotation { Length: >= 1 } measured)
                FinishMeasure(measured);
            return false;
        }
        if (SelectedAnnotation is { } selected && AnnotationHandles.At(selected, p, HandleReach) is var handle and not Handle.None)
        {
            _handle = handle;
            _handleStart = selected;
            _handlePreview = null;
            _start = p;
            _dragging = true;
            return true;
        }
        if (solid && CoverSolidArea(p))
            return false;
        if (_tool == EditorTool.Text)
        {
            // Num texto que já existe: arrastar move (sem voltar à seleção), e um clique sem arrastar edita.
            if (HitTest(p) is int hit && _document.Annotations[hit] is TextAnnotation)
            {
                Select(hit);
                _editOnClick = hit;
                return StartMove(p, duplicate);
            }
            TextRequested?.Invoke(p, null);
            return false;
        }
        if (_tool == EditorTool.Select)
        {
            var hit = HitTest(p);
            if (add && hit is int added)
            {
                ToggleSelected(added);
                return _selection.Contains(added) && StartMove(p, duplicate); // tirou: só isso
            }
            // Numa das selecionadas: arrastar leva todas; noutra, ela passa a ser a seleção.
            if (hit is not int picked || !_selection.Contains(picked))
                Select(hit);
            else if (_selection.Count > 1)
                _collapseTo = picked; // soltar sem arrastar deixa só ela
            if (hit is not int index)
            {
                // No vazio: marca um trecho (Ctrl+C copia só ele, Enter recorta).
                ClearArea();
                _start = p;
                _marking = true;
                _dragging = true;
                return true;
            }
            if (clickCount == 2 && _document.Annotations[index] is TextAnnotation text)
            {
                Select(index);
                TextRequested?.Invoke(text.Position, index);
                return false;
            }
            return StartMove(p, duplicate);
        }
        // Com a caneta, todo clique começa um traço: desenhando por cima do último risco, ele se mexia em vez de
        // desenhar (pedido de 23/11). Para mover um risco, a seleção.
        if (_tool != EditorTool.Pen && SelectedStrokeAt(p))
            return StartMove(p, duplicate);
        Select(null);
        if (_tool == EditorTool.Counter)
        {
            // O próximo número continua a sequência (apagar o 2 não faz o próximo repetir o 3), ou
            // segue o que foi escolhido na barra. Sem selecionar o novo: cliques seguidos, mesmo
            // perto, continuam numerando.
            var next = NextCounterNumber;
            if (NextCounter is not null)
                NextCounter = next + 1;
            _document.Add(new CounterAnnotation(p, next, Color, EditorPalette.CounterRadius[SizeLevel]));
            return false;
        }
        _start = p;
        _move = default;
        if (_tool == EditorTool.Pointer)
            _preview = CreateShape(p, p, shift: false); // um clique já põe o ponteiro; arrastar leva ele até soltar
        if (_tool == EditorTool.Ruler)
        {
            _start = ClampToCrop(p);
            _preview = CreateShape(_start, _start, shift: false); // a marca do primeiro ponto
        }
        if (_tool == EditorTool.Pen)
        {
            _stroke = new PenStroke(p);
            _preview = new FreehandAnnotation([p], Color, EditorPalette.Stroke[SizeLevel]);
        }
        _dragging = true;
        return true;
    }

    /// <summary>
    /// Ctrl + clique: acha a área de uma cor sob o ponto e faz com ela o que a ferramenta faz com um arrasto —
    /// um retângulo em volta (o traço por fora dela), marca-texto, esconder, borracha ou holofote em cima, o
    /// recorte nela ou, com a seleção, o trecho marcado. Fora disso (ou sem área), false: o clique segue normal.
    /// </summary>
    private bool CoverSolidArea(Point p)
    {
        if (_tool is not (EditorTool.Select or EditorTool.Rectangle or EditorTool.Ellipse or EditorTool.Highlight or EditorTool.Pixelate
            or EditorTool.Erase or EditorTool.Spotlight or EditorTool.Crop))
            return false;
        if (SolidArea.Find(_document.Pixels, (int)Math.Floor(p.X), (int)Math.Floor(p.Y), _document.Crop) is not { } found
            || found.Width < MinimumShape || found.Height < MinimumShape)
            return false;
        var rect = new Rect(found.X, found.Y, found.Width, found.Height);
        switch (_tool)
        {
            case EditorTool.Select:
                Select(null);
                _area = rect;
                InvalidateVisual();
                AreaChanged?.Invoke();
                return true;
            case EditorTool.Crop:
                _document.SetCrop(found);
                return true;
        }
        Select(null);
        if (_tool is EditorTool.Rectangle or EditorTool.Ellipse && Fill != ShapeFill.Solid)
        {
            // O traço é centrado na borda: meio traço para fora deixa a área inteira à mostra dentro dele.
            var half = EditorPalette.Stroke[SizeLevel] / 2;
            rect.Inflate(half, half);
        }
        if (CreateShape(rect.TopLeft, rect.BottomRight, shift: false) is not { } shape)
            return false;
        _document.Add(shape);
        Select(_document.Annotations.Count - 1);
        return true;
    }

    private bool StartMove(Point p, bool duplicate)
    {
        _start = p;
        _move = default;
        _moving = true;
        _duplicating = duplicate;
        _dragging = true;
        return true;
    }

    internal void PointerMove(Point p, bool shift)
    {
        if (_measureFrom is { } first)
        {
            _preview = CreateShape(first, p, shift);
            Cursor = Cursors.Cross;
            InvalidateVisual();
            return;
        }
        if (!_dragging)
        {
            UpdateHoverCursor(p);
            return;
        }

        if (_pick is not null)
            _pickArea = ClampToCrop(new Rect(_start, p));
        else if (_handle != Handle.None)
            _handlePreview = AnnotationHandles.Drag(_handleStart!, _handle, p, shift, BendSnap);
        else if (_moving)
            _move = p - _start;
        else if (_marking)
            _area = ClampToCrop(new Rect(_start, shift ? Geometry2D.SnapSquare(_start, p) : p));
        else if (_tool == EditorTool.Crop)
            _cropPreview = CropArea(_start, p, shift);
        else if (_stroke is not null)
            Draw(p, shift);
        else
            _preview = CreateShape(_start, p, shift);
        InvalidateVisual();
    }

    /// <summary>Caneta: mais um ponto do traço (os muito próximos do anterior não contam); com Shift, uma reta.</summary>
    private void Draw(Point p, bool straight)
    {
        if (_stroke!.Move(p, straight, 0.6 / DipsPerPixel))
            _preview = new FreehandAnnotation([.. _stroke.Points], Color, EditorPalette.Stroke[SizeLevel]);
    }

    internal void PointerUp()
    {
        if (!_dragging)
            return;
        _dragging = false;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        int? editText = null;

        if (_pick is not null)
        {
            // Um clique sem arrastar lê a imagem inteira (o recorte atual).
            var crop = _document.Crop;
            var area = _pickArea is { Width: >= MinimumShape, Height: >= MinimumShape } picked ? picked : new Rect(crop.X, crop.Y, crop.Width, crop.Height);
            FinishPick(area);
            return;
        }
        if (_marking)
        {
            // Um clique sem arrastar só desmarca.
            _marking = false;
            if (_area is not { Width: >= MinimumShape, Height: >= MinimumShape })
                _area = null;
            InvalidateVisual();
            AreaChanged?.Invoke();
            return;
        }
        if (_handle != Handle.None)
        {
            if (Selected is int index && _handlePreview is { } edited && edited != _handleStart)
                _document.Replace(index, edited);
            _handle = Handle.None;
            _handleStart = _handlePreview = null;
        }
        else if (_moving)
        {
            // Texto com a ferramenta de texto: soltou quase no lugar, é um clique (editar); senão, moveu.
            if (_editOnClick is int clicked && _move.Length < ClickSlop)
            {
                editText = clicked;
            }
            else if (_collapseTo is int only && _move.Length < ClickSlop)
            {
                Select(only);
            }
            else if (_selection.Count > 0 && _move.Length > 0)
            {
                var move = _move;
                var indices = _selection.ToArray();
                if (_duplicating)
                {
                    var start = _document.Annotations.Count;
                    _document.AddMany(indices.Select(i => _document.Annotations[i].Offset(move)));
                    SelectMany(Enumerable.Range(start, indices.Length)); // as cópias ficam selecionadas; os originais, no lugar
                }
                else
                {
                    _document.ReplaceMany(indices, a => a.Offset(move));
                }
            }
            _moving = false;
            _duplicating = false;
            _editOnClick = null;
            _collapseTo = null;
        }
        else if (_tool == EditorTool.Crop && _cropPreview is { } area)
        {
            var crop = _document.Pixels.Clamp(area).Intersect(_document.Crop);
            if (crop.Width >= MinimumShape && crop.Height >= MinimumShape)
                _document.SetCrop(crop);
        }
        else if (_preview is FreehandAnnotation stroke)
        {
            // O fim do traço é onde o mouse foi solto. Menos pontos: some o tremido do mouse, e o desenho passa
            // curvas suaves pelos que ficam.
            _document.Add(stroke with { Points = _stroke!.Finish(0.6 / DipsPerPixel, 0.5 / DipsPerPixel) });
            Select(_document.Annotations.Count - 1);
        }
        else if (_preview is MeasureAnnotation measure && measure.Length < Math.Max(1, ClickSlop))
        {
            // Um clique: o primeiro ponto. Arrastando, a régua já termina ao soltar.
            _measureFrom = measure.From;
            _preview = measure with { To = measure.From };
            InvalidateVisual();
            return;
        }
        else if (_preview is not null && IsBigEnough(_preview))
        {
            _document.Add(_preview);
            Select(_document.Annotations.Count - 1); // já com as alças, para ajustar na hora
        }
        _preview = null;
        _stroke = null;
        _cropPreview = null;
        _move = default;
        InvalidateVisual();
        if (editText is int edit && edit < _document.Annotations.Count && _document.Annotations[edit] is TextAnnotation text)
            TextRequested?.Invoke(text.Position, edit);
    }

    private void FinishMeasure(MeasureAnnotation measure)
    {
        _measureFrom = null; // antes de mudar o documento, que desiste da régua em andamento
        _preview = null;
        _document.Add(measure);
        Select(_document.Annotations.Count - 1); // com as alças nas pontas, para acertar o ponto
        InvalidateVisual();
    }

    /// <summary>O cursor diz o que o clique vai fazer: alça (redimensionar), traço da selecionada (mover) ou a ferramenta.</summary>
    private void UpdateHoverCursor(Point p)
    {
        if (_pick is not null)
        {
            Cursor = Cursors.Cross;
            return;
        }
        if (SelectedAnnotation is { } selected)
        {
            var handle = AnnotationHandles.At(selected, p, HandleReach);
            if (handle != Handle.None)
            {
                Cursor = AnnotationHandles.CursorFor(handle);
                return;
            }
        }
        if (_tool is not (EditorTool.Select or EditorTool.Text or EditorTool.Pen) && SelectedStrokeAt(p))
        {
            Cursor = Cursors.SizeAll;
            return;
        }
        Cursor = _tool switch
        {
            EditorTool.Select => HitTest(p) is null ? Cursors.Arrow : Cursors.SizeAll,
            // Em cima de um texto: arrastar move, clicar edita.
            EditorTool.Text => HitTest(p) is int hit && _document.Annotations[hit] is TextAnnotation ? Cursors.SizeAll : Cursors.IBeam,
            _ => Cursors.Cross,
        };
    }

    // Escolher uma área da imagem (OCR de um trecho): arrastar marca, soltar entrega, Esc desiste.

    private Action<Rect?>? _pick;
    private Rect? _pickArea;
    private bool _pickPoint; // conta-gotas: um clique escolhe um ponto, sem arrastar

    public bool IsPicking => _pick is not null;

    /// <summary>Entra no modo de escolher uma área; <paramref name="done"/> recebe a área em pixels da imagem (null = desistiu).</summary>
    public void PickArea(Action<Rect?> done) => StartPick(done, point: false);

    /// <summary>Entra no modo de escolher um ponto (o conta-gotas); <paramref name="done"/> recebe o ponto, ou null.</summary>
    public void PickPoint(Action<Point?> done) => StartPick(area => done(area?.TopLeft), point: true);

    private void StartPick(Action<Rect?> done, bool point)
    {
        CancelPick();
        CancelGesture();
        Select(null);
        ClearArea();
        _pick = done;
        _pickPoint = point;
        _pickArea = null;
        Cursor = Cursors.Cross;
        InvalidateVisual();
    }

    public void CancelPick() => FinishPick(null);

    private void FinishPick(Rect? area)
    {
        if (_pick is not { } done)
            return;
        _pick = null;
        _pickPoint = false;
        _pickArea = null;
        Tool = _tool; // cursor da ferramenta de volta
        InvalidateVisual();
        done(area);
    }

    private Rect ClampToCrop(Rect rect)
    {
        var crop = _document.Crop;
        rect.Intersect(new Rect(crop.X, crop.Y, crop.Width, crop.Height));
        return rect.IsEmpty ? new Rect(crop.X, crop.Y, 0, 0) : rect;
    }

    private Point ClampToCrop(Point p)
    {
        var crop = _document.Crop;
        return new Point(Math.Clamp(p.X, crop.X, crop.Right), Math.Clamp(p.Y, crop.Y, crop.Bottom));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging)
            CancelGesture();
    }

    /// <summary>Área do recorte sendo arrastado: livre (Shift = quadrado) ou na proporção escolhida, sem sair da imagem.</summary>
    private Rect CropArea(Point from, Point to, bool shift)
    {
        if (CropRatio is not double ratio)
            return new Rect(from, shift ? Geometry2D.SnapSquare(from, to) : to);
        var crop = _document.Crop;
        return Geometry2D.RatioRect(from, to, ratio, new Rect(crop.X, crop.Y, crop.Width, crop.Height));
    }

    private Annotation? CreateShape(Point from, Point to, bool shift)
    {
        var stroke = EditorPalette.Stroke[SizeLevel];
        if (_tool == EditorTool.Arrow)
        {
            var end = shift ? Geometry2D.SnapAngle(from, to) : to;
            return ArrowEnds == ArrowEnds.Line
                ? new LineAnnotation(from, end, Color, stroke)
                : new ArrowAnnotation(from, end, Color, stroke, BothEnds: ArrowEnds == ArrowEnds.Both);
        }
        if (_tool == EditorTool.Ruler)
            return new MeasureAnnotation(MeasureAnnotation.Whole(from), ClampToCrop(MeasureAnnotation.Snap(MeasureAnnotation.Whole(from), to, shift)), Color, stroke);
        if (_tool == EditorTool.Pointer)
            return PointerAnnotation.At(to, PointerLook, Color, SizeLevel); // a ponta onde o mouse está
        if (_tool == EditorTool.Magnifier)
            return new MagnifierAnnotation(new Rect(from, Geometry2D.SnapSquare(from, to)), Color, SizeLevel); // sempre redonda
        var box = new Rect(from, shift ? Geometry2D.SnapSquare(from, to) : to);
        return _tool switch
        {
            EditorTool.Rectangle => new RectangleAnnotation(box, Color, stroke, Fill),
            EditorTool.Ellipse => new EllipseAnnotation(box, Color, stroke, Fill),
            EditorTool.Highlight => new HighlightAnnotation(box, Color),
            EditorTool.Pixelate => HideMode switch
            {
                HideMode.Pixelate => new PixelateAnnotation(box, EditorPalette.Block[SizeLevel], TextOnly),
                HideMode.Blur => new BlurAnnotation(box, EditorPalette.BlurRadius[SizeLevel], TextOnly),
                _ => new RedactAnnotation(box, RedactAnnotation.DefaultColor),
            },
            EditorTool.Erase => new EraseAnnotation(box),
            EditorTool.Spotlight => new SpotlightAnnotation(box, SizeLevel),
            _ => null,
        };
    }

    private static bool IsBigEnough(Annotation annotation) => annotation switch
    {
        ArrowAnnotation a => (a.To - a.From).Length >= MinimumShape,
        LineAnnotation l => (l.To - l.From).Length >= MinimumShape,
        MeasureAnnotation m => m.Length >= 1,
        BoxAnnotation b => b.Rect.Width >= MinimumShape && b.Rect.Height >= MinimumShape,
        _ => true,
    };

    /// <summary>Há uma anotação (ou alça da selecionada) sob o ponto? Fora delas, arrastar com a seleção move a vista.</summary>
    internal bool HasAnnotationAt(Point p) =>
        _pick is not null || HitTest(p) is not null
        || (SelectedAnnotation is { } selected && AnnotationHandles.At(selected, p, HandleReach) != Handle.None);

    /// <summary>Xadrez escuro atrás das imagens transparentes, com casas de 8 DIPs em qualquer zoom.</summary>
    private static DrawingBrush Checkerboard(double k)
    {
        var drawing = new DrawingGroup();
        using (var ctx = drawing.Open())
        {
            ctx.DrawRectangle(CheckerDark, null, new Rect(0, 0, 2, 2));
            ctx.DrawRectangle(CheckerLight, null, new Rect(0, 0, 1, 1));
            ctx.DrawRectangle(CheckerLight, null, new Rect(1, 1, 1, 1));
        }
        var tile = 16 / k;
        var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, tile, tile), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    /// <summary>O traço de uma das selecionadas passa pelo ponto: com uma ferramenta de desenho, arrastar move a seleção.</summary>
    private bool SelectedStrokeAt(Point p) =>
        _selection.Any(i => i < _document.Annotations.Count && _document.Annotations[i].HitStroke(p, HitTolerance));

    /// <summary>A anotação mais acima sob o ponto (tolerância de ~4 DIPs na tela).</summary>
    private int? HitTest(Point p)
    {
        var tolerance = 4 / DipsPerPixel;
        for (var i = _document.Annotations.Count - 1; i >= 0; i--)
        {
            if (Shown(_document.Annotations[i]) && _document.Annotations[i].HitTest(p, tolerance))
                return i;
        }
        return null;
    }

    /// <param name="marked">O trecho marcado com a seleção (borda azul tracejada), não um recorte.</param>
    private void DrawCropPreview(DrawingContext dc, PixelRect crop, Rect area, double k, bool marked = false)
    {
        var full = new Rect(crop.X, crop.Y, crop.Width, crop.Height);
        area.Intersect(full);
        if (area.IsEmpty)
            return;
        // Uma figura só (em volta menos a área): quatro retângulos deixavam uma linha mais escura onde se encostavam.
        // Escurece a tela toda, também o que cresceu em volta da imagem (o recorte fica dentro da imagem).
        var extent = _document.Extent;
        var canvas = new Rect(extent.X, extent.Y, extent.Width, extent.Height);
        dc.DrawGeometry(Dim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(canvas), new RectangleGeometry(area)));
        dc.DrawRectangle(null, marked ? new Pen(new SolidColorBrush(Accent), 1.5 / k) { DashStyle = new DashStyle([4, 3], 0) } : new Pen(Brushes.White, 1.5 / k), area);

        // O tamanho que o recorte vai ter, em cima do canto (ou por dentro, se não couber).
        var size = _document.Pixels.Clamp(area).Intersect(crop);
        var label = new FormattedText($"{size.Width} × {size.Height}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            LabelFont, 12 / k, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var pad = 4 / k;
        var box = new Rect(area.X, area.Y - label.Height - 3 * pad, label.Width + 2 * pad, label.Height + 2 * pad);
        if (box.Y < canvas.Y)
            box.Y = area.Y + pad;
        dc.DrawRoundedRectangle(Dim, null, box, 3 / k, 3 / k);
        dc.DrawText(label, new Point(box.X + pad, box.Y + pad));
    }

    /// <summary>Contorno tracejado (menos em setas e linhas) e as alças, do mesmo tamanho na tela em qualquer zoom.</summary>
    /// <param name="handles">Só com uma selecionada: com várias, cada uma ganha o contorno, e as alças somem.</param>
    private static void DrawSelection(DrawingContext dc, Annotation annotation, double k, bool handles = true)
    {
        var accent = new SolidColorBrush(Accent);
        if (annotation is not (ArrowAnnotation or LineAnnotation or MeasureAnnotation))
        {
            var bounds = annotation is BoxAnnotation box ? box.Rect : annotation.Bounds;
            dc.DrawRectangle(null, new Pen(accent, 1 / k) { DashStyle = new DashStyle([4, 3], 0) }, bounds);
        }
        if (!handles)
        {
            if (annotation is ArrowAnnotation or LineAnnotation or MeasureAnnotation)
                dc.DrawRectangle(null, new Pen(accent, 1 / k) { DashStyle = new DashStyle([4, 3], 0) }, annotation.Bounds);
            return;
        }
        var outline = new Pen(accent, 1.5 / k);
        var ring = new Pen(Brushes.White, 1.5 / k);
        foreach (var (kind, at) in AnnotationHandles.Of(annotation))
        {
            var half = 4.5 / k;
            if (kind == Handle.Bend)
                dc.DrawEllipse(accent, ring, at, half, half);   // a do meio da seta: azul, para entortar
            else if (AnnotationHandles.IsPoint(kind))
                dc.DrawEllipse(Brushes.White, outline, at, half, half);
            else
                dc.DrawRoundedRectangle(Brushes.White, outline, new Rect(at.X - half, at.Y - half, 2 * half, 2 * half), 1.5 / k, 1.5 / k);
        }
    }

    /// <summary>Área do OCR sendo marcada: o resto escurece. (No conta-gotas não há área: nada a desenhar.)</summary>
    private static void DrawPick(DrawingContext dc, PixelRect crop, Rect? area, double k)
    {
        var full = new Rect(crop.X, crop.Y, crop.Width, crop.Height);
        if (area is not { IsEmpty: false } picked || picked.Width < 1 || picked.Height < 1)
            return;
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(picked));
        dc.DrawGeometry(Dim, null, outside);
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Accent), 1.5 / k), picked);
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void UpdateScalingMode() =>
        // Ampliado, mostra os pixels como são; reduzido, suaviza.
        RenderOptions.SetBitmapScalingMode(this, _zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
}
