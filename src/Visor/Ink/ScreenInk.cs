using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Editor;
using Visor.Infrastructure;

namespace Visor.Ink;

/// <summary>
/// Uma camada do desenho pronta para a gravação: os pixels (Pbgra32, alfa já multiplicado, como o AlphaBlend do GDI
/// pede) de um retângulo da área de trabalho virtual. Imutável: a thread de captura lê sem trava.
/// </summary>
internal sealed record InkLayer(PixelRect Bounds, byte[] Pixels, long Version);

/// <summary>
/// Desenho ao vivo na tela. O atalho "drawToggle" (Ctrl+Shift+0 de fábrica) liga o modo de desenho: as janelas por
/// cima de cada monitor pegam o mouse, e arrastar risca. Desligado o modo, os riscos ficam na tela e os cliques voltam
/// a passar para os programas. Com o modo ligado: Esc apaga tudo (sem nada desenhado, sai do modo), Ctrl+Z desfaz o
/// último risco, 1 a 6 trocam a cor, a roda do mouse muda a espessura e o clique direito sai do modo.
/// <para>
/// Sem hook de teclado e sem ler o teclado fora do modo (seções 27 e 30): as teclas do modo são registradas pelo
/// RegisterHotKey (<see cref="InkKeys"/>) só enquanto ele está ligado. Uma janela transparente por monitor (como a
/// seleção), sempre no topo, sem pegar o foco; fica escondida quando não há nada desenhado e o modo está desligado.
/// </para>
/// <para>
/// Os riscos ficam em pixels físicos da área de trabalho virtual (sobrevivem à troca de monitores). Com
/// <see cref="FadeSeconds"/>, cada risco some sozinho alguns segundos depois de pronto, como a caneta laser do
/// PowerPoint. Nas capturas, a janela entra como qualquer outra; na gravação do Visor (BitBlt sem CAPTUREBLT, que pode
/// deixar as janelas em camadas de fora), ela sai da captura e o desenho entra pelas <see cref="Layers"/>, desenhadas
/// por cima de cada quadro.
/// </para>
/// </summary>
internal sealed class ScreenInk : IDisposable
{
    /// <summary>As espessuras (DIPs do monitor) que a roda percorre; as configurações escolhem uma delas.</summary>
    public static readonly double[] Widths = [2, 3, 5, 8, 12, 18, 26];

    /// <summary>A espessura de fábrica (5, a média da caneta do editor).</summary>
    public const int DefaultSize = 2;

    /// <summary>O tempo que um risco leva para sumir depois do prazo (<see cref="FadeSeconds"/>).</summary>
    internal const int FadeOutMs = 500;

    private static readonly ImagePixels Blank = ImagePixels.FromBgra(new byte[4], 1, 1, hasAlpha: true);
    private static volatile InkLayer[] _layers = [];

    private readonly bool _live;
    private readonly List<Stroke> _strokes = [];
    private readonly List<InkWindow> _windows = [];
    private readonly DispatcherTimer _livePublish;
    private readonly DispatcherTimer _fade;
    private readonly InkKeys? _keys;
    private string? _layout;         // os monitores das janelas abertas
    private bool _active;            // o modo de desenho: as janelas pegam o mouse
    private int _capturing;          // gravações em andamento
    private long _version;
    private bool _drawing;
    private List<Point> _points = [];
    private Point _pen;              // o ponto suavizado (segue o mouse só uma fração do caminho)
    private Point _raw;              // onde o mouse está
    private double _thickness;
    private int _colorIndex;
    private int _size = DefaultSize;
    private int _fadeSeconds;
    private InkLayer? _committed;
    private InkLayer? _liveLayer;

    /// <summary>Um risco pronto, com a hora em que ficou pronto (para sumir sozinho) e a opacidade de agora.</summary>
    private sealed class Stroke(FreehandAnnotation shape, long done)
    {
        public FreehandAnnotation Shape { get; } = shape;
        public long Done { get; } = done;
        public double Opacity { get; set; } = 1;
    }

    /// <param name="live">false nos testes: sem janelas e sem registrar teclas; as teclas vêm de <see cref="Press"/>.</param>
    public ScreenInk(bool live = true)
    {
        _live = live;
        _livePublish = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _livePublish.Tick += (_, _) =>
        {
            _livePublish.Stop();
            PublishLive();
        };
        _fade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _fade.Tick += (_, _) => FadeTick();
        if (!live)
            return;
        _keys = new InkKeys();
        _keys.Pressed += Press;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    /// <summary>A do app (posta pelo App); a gravação avisa quando começa e termina.</summary>
    public static ScreenInk? Current { get; set; }

    /// <summary>O desenho para a gravação: vazio fora dela ou sem riscos. Lido pela thread de captura.</summary>
    public static IReadOnlyList<InkLayer> Layers => _layers;

    /// <summary>Os riscos, do mais antigo ao mais novo, em pixels da área de trabalho virtual.</summary>
    public IReadOnlyList<FreehandAnnotation> Strokes => [.. _strokes.Select(s => s.Shape)];

    /// <summary>A opacidade de cada risco (1 até começar a sumir).</summary>
    internal IReadOnlyList<double> Opacities => [.. _strokes.Select(s => s.Opacity)];

    /// <summary>O relógio em milissegundos (os testes trocam).</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>Cor dos próximos riscos: 0 a 5, as cores do editor.</summary>
    public int ColorIndex
    {
        get => _colorIndex;
        set
        {
            _colorIndex = Math.Clamp(value, 0, EditorPalette.Swatches.Length - 1);
            UpdateCursors();
        }
    }

    public Color Color => EditorPalette.Swatches[_colorIndex];

    /// <summary>Espessura dos próximos riscos: um índice de <see cref="Widths"/>.</summary>
    public int Size
    {
        get => _size;
        set
        {
            _size = Math.Clamp(value, 0, Widths.Length - 1);
            UpdateCursors();
        }
    }

    /// <summary>Segundos até um risco pronto começar a sumir; 0 = fica até ser apagado.</summary>
    public int FadeSeconds
    {
        get => _fadeSeconds;
        set
        {
            value = Math.Max(0, value);
            if (value == _fadeSeconds)
                return;
            _fadeSeconds = value;
            if (value > 0)
            {
                FadeTick();
                return;
            }
            // Desligado: o que estava sumindo volta inteiro e fica.
            _fade.Stop();
            for (var i = 0; i < _strokes.Count; i++)
                SetOpacity(i, 1);
            PublishCommitted();
        }
    }

    /// <summary>A cor ou a espessura mudou pelo teclado ou pela roda (o App grava nas configurações).</summary>
    public event Action? StyleChanged;

    /// <summary>O modo de desenho ligou ou desligou.</summary>
    public event Action<bool>? ActiveChanged;

    /// <summary>O modo de desenho: as janelas pegam o mouse e as teclas do modo estão registradas.</summary>
    public bool Active => _active;

    internal bool Drawing => _drawing;

    internal IReadOnlyList<InkWindow> Windows => _windows;

    /// <summary>Liga ou desliga o modo. False se não deu para ligar (jogo em tela cheia exclusiva).</summary>
    public bool SetActive(bool active)
    {
        if (active == _active)
            return true;
        if (active)
        {
            // Num jogo em tela cheia exclusiva, uma janela por cima tira o jogo da tela cheia.
            if (_live && DisplayState.IsFullScreenGame())
            {
                Log.Info("Desenho na tela: jogo em tela cheia, o modo não liga");
                return false;
            }
            _active = true;
            if (_live)
            {
                EnsureWindows();
                foreach (var window in _windows)
                {
                    window.SetArmed(true);
                    window.ShowOnTop(); // outra janela "sempre visível" pode ter aparecido por cima
                }
                UpdateCursors();
                _keys!.Register();
            }
        }
        else
        {
            if (_drawing)
                PointerUp();
            _active = false;
            _keys?.Unregister();
            foreach (var window in _windows)
                window.SetArmed(false);
            UpdateVisibility();
        }
        Log.Info(active ? "Desenho na tela: modo ligado" : "Desenho na tela: modo desligado");
        ActiveChanged?.Invoke(active);
        return true;
    }

    public bool Toggle() => SetActive(!_active);

    /// <summary>Uma tecla do modo (de <see cref="InkKeys"/>, ou dos testes).</summary>
    internal void Press(InkKey key, int index)
    {
        if (!_active)
            return;
        switch (key)
        {
            case InkKey.Escape:
                // Esc apaga tudo; com nada desenhado, sai do modo.
                if (_drawing || _strokes.Count > 0)
                    Clear();
                else
                    SetActive(false);
                break;
            case InkKey.Undo:
                Undo();
                break;
            case InkKey.Color:
                if (index == _colorIndex)
                    return;
                ColorIndex = index;
                StyleChanged?.Invoke();
                break;
        }
    }

    /// <summary>A roda do mouse: um passo de <see cref="Widths"/> para cima ou para baixo.</summary>
    internal void Resize(int steps)
    {
        var size = Math.Clamp(_size + steps, 0, Widths.Length - 1);
        if (!_active || size == _size)
            return;
        Size = size;
        StyleChanged?.Invoke();
    }

    /// <summary>As janelas ficam escondidas sem nada desenhado e sem o modo (nada sobre um jogo ou vídeo em tela cheia).</summary>
    private void UpdateVisibility()
    {
        var visible = _active || _drawing || _strokes.Count > 0;
        foreach (var window in _windows)
        {
            if (visible)
                window.ShowOnTop();
            else
                window.Hide();
        }
    }

    private void UpdateCursors()
    {
        foreach (var window in _windows)
            window.SetPen(Color, Widths[_size]);
    }

    /// <summary>Uma janela por monitor; refeitas se os monitores mudaram.</summary>
    private void EnsureWindows()
    {
        if (!_live)
            return;
        var monitors = Displays.GetAll();
        var layout = string.Join(";", monitors.Select(m => $"{m.Bounds}@{m.Scale}"));
        if (layout == _layout && _windows.Count > 0)
            return;
        CloseWindows();
        _layout = layout;
        foreach (var monitor in monitors)
        {
            var window = new InkWindow(this, monitor);
            // Fechada por fora (o Application.Shutdown): sai da lista, e a próxima vez refaz as janelas.
            window.Closed += (_, _) =>
            {
                if (_windows.Remove(window))
                    _layout = null;
            };
            window.Prepare(_capturing > 0);
            foreach (var stroke in _strokes)
                window.Add(stroke.Shape, stroke.Opacity);
            _windows.Add(window);
        }
    }

    private void CloseWindows()
    {
        foreach (var window in _windows.ToList())
            window.Close();
        _windows.Clear();
        _layout = null;
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) =>
        _fade.Dispatcher.InvokeAsync(() =>
        {
            if (_windows.Count == 0)
                return;
            if (_drawing)
                PointerUp();
            EnsureWindows();
            foreach (var window in _windows)
                window.SetArmed(_active);
            UpdateCursors();
            UpdateVisibility();
        });

    /// <summary>Começa um risco no ponto (pixels da área de trabalho virtual). False fora do modo.</summary>
    /// <param name="scale">A escala do monitor: a espessura é em DIPs, como a caneta do editor.</param>
    internal bool PointerDown(Point point, double scale)
    {
        if (!_active || _drawing)
            return false;
        _drawing = true;
        _thickness = Widths[_size] * scale;
        _raw = _pen = point;
        _points = [point];
        ShowLive();
        return true;
    }

    internal void PointerMove(Point point)
    {
        if (!_drawing)
            return;
        // O mesmo estabilizador da caneta do editor (Configurações → Suavizar o traço da caneta).
        _raw = point;
        _pen += (point - _pen) * EditorCanvas.Follow(EditorCanvas.PenSmoothing);
        if ((_pen - _points[^1]).Length < 0.6)
            return;
        _points.Add(_pen);
        ShowLive();
        if (_capturing > 0 && !_livePublish.IsEnabled)
            _livePublish.Start();
    }

    /// <summary>Termina o risco (soltou o botão, ou perdeu o mouse).</summary>
    internal void PointerUp()
    {
        if (!_drawing)
            return;
        if ((_raw - _points[^1]).Length >= 0.6)
            _points.Add(_raw); // ao soltar, o traço vai até onde o mouse parou
        var stroke = new Stroke(new FreehandAnnotation(Geometry2D.Simplify(_points, 0.5), Color, _thickness), Clock());
        _drawing = false;
        ShowLive(null);
        _points = [];
        _livePublish.Stop();
        _liveLayer = null;
        _strokes.Add(stroke);
        foreach (var window in _windows)
            window.Add(stroke.Shape, 1);
        PublishCommitted();
        if (_fadeSeconds > 0)
            _fade.Start();
    }

    /// <summary>Desfaz o último risco (Ctrl+Z no modo).</summary>
    internal void Undo()
    {
        if (_drawing || _strokes.Count == 0)
            return;
        RemoveAt(_strokes.Count - 1);
        PublishCommitted();
        UpdateVisibility();
    }

    /// <summary>Apaga tudo (Esc no modo, ou o atalho "drawClear"). Um risco no meio é descartado.</summary>
    public void Clear()
    {
        if (_drawing)
        {
            _drawing = false;
            ShowLive(null);
            _points = [];
            _livePublish.Stop();
            _liveLayer = null;
        }
        if (_strokes.Count > 0)
            Log.Info($"Desenho na tela apagado ({_strokes.Count} riscos)");
        _strokes.Clear();
        _fade.Stop();
        foreach (var window in _windows)
            window.ClearStrokes();
        PublishCommitted();
        UpdateVisibility();
    }

    /// <summary>
    /// Os riscos que passaram do prazo vão sumindo em <see cref="FadeOutMs"/> e saem. Os testes chamam direto,
    /// com o <see cref="Clock"/> trocado.
    /// </summary>
    internal void FadeTick()
    {
        if (_fadeSeconds <= 0 || _strokes.Count == 0)
        {
            _fade.Stop();
            return;
        }
        var now = Clock();
        var limit = _fadeSeconds * 1000L;
        var changed = false;
        for (var i = _strokes.Count - 1; i >= 0; i--)
        {
            var opacity = Math.Clamp(1 - (now - _strokes[i].Done - limit) / (double)FadeOutMs, 0, 1);
            if (opacity == _strokes[i].Opacity)
                continue;
            changed = true;
            if (opacity <= 0)
                RemoveAt(i);
            else
                SetOpacity(i, opacity);
        }
        if (!changed)
        {
            if (!_fade.IsEnabled)
                _fade.Start();
            return;
        }
        PublishCommitted();
        if (_strokes.Count == 0)
        {
            _fade.Stop();
            UpdateVisibility();
        }
        else if (!_fade.IsEnabled)
        {
            _fade.Start();
        }
    }

    private void RemoveAt(int index)
    {
        _strokes.RemoveAt(index);
        foreach (var window in _windows)
            window.RemoveAt(index);
    }

    private void SetOpacity(int index, double opacity)
    {
        _strokes[index].Opacity = opacity;
        foreach (var window in _windows)
            window.SetOpacity(index, opacity);
    }

    private FreehandAnnotation LiveStroke() => new([.. _points], Color, _thickness);

    private void ShowLive() => ShowLive(LiveStroke());

    /// <summary>O risco em andamento em todas as janelas: ele pode passar de um monitor para outro.</summary>
    private void ShowLive(FreehandAnnotation? stroke)
    {
        foreach (var window in _windows)
            window.ShowLive(stroke);
    }

    /// <summary>
    /// A gravação começou: a janela sai da captura (o BitBlt sem CAPTUREBLT pode pegar ou não as janelas em camadas;
    /// assim nunca sai dobrado) e o desenho vai pelas <see cref="Layers"/>.
    /// </summary>
    public void BeginCapture()
    {
        if (_capturing++ > 0)
            return;
        foreach (var window in _windows)
            window.SetExcluded(true);
        PublishCommitted();
    }

    public void EndCapture()
    {
        if (_capturing == 0 || --_capturing > 0)
            return;
        foreach (var window in _windows)
            window.SetExcluded(false);
        _committed = _liveLayer = null;
        _layers = [];
    }

    private void PublishCommitted()
    {
        if (_capturing == 0)
            return;
        _committed = Render(Strokes, Displays.VirtualScreen(), ++_version, Opacities);
        PublishLayers();
    }

    private void PublishLive()
    {
        if (_capturing == 0 || !_drawing)
            return;
        _liveLayer = Render([LiveStroke()], Displays.VirtualScreen(), ++_version);
        PublishLayers();
    }

    private void PublishLayers() => _layers = [.. new[] { _committed, _liveLayer }.OfType<InkLayer>()];

    /// <summary>Os riscos desenhados num bitmap do tamanho deles (cortado à tela); null sem nada a mostrar.</summary>
    /// <param name="opacities">A opacidade de cada risco (os que estão sumindo); null = todos inteiros.</param>
    internal static InkLayer? Render(IReadOnlyList<FreehandAnnotation> strokes, PixelRect screen, long version, IReadOnlyList<double>? opacities = null)
    {
        if (strokes.Count == 0)
            return null;
        var area = Rect.Empty;
        foreach (var stroke in strokes)
            area.Union(stroke.Bounds);
        var bounds = PixelRect.FromEdges((int)Math.Floor(area.Left) - 1, (int)Math.Floor(area.Top) - 1,
            (int)Math.Ceiling(area.Right) + 1, (int)Math.Ceiling(area.Bottom) + 1).Intersect(screen);
        if (bounds.IsEmpty)
            return null;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
            for (var i = 0; i < strokes.Count; i++)
            {
                var opacity = opacities?[i] ?? 1;
                if (opacity < 1)
                    dc.PushOpacity(opacity);
                strokes[i].Render(dc, Blank);
                if (opacity < 1)
                    dc.Pop();
            }
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[bounds.Width * bounds.Height * 4];
        bitmap.CopyPixels(pixels, bounds.Width * 4, 0);
        return new InkLayer(bounds, pixels, version);
    }

    /// <summary>Desenha um risco (as janelas usam o mesmo desenho das capturas).</summary>
    internal static void RenderStroke(DrawingContext dc, FreehandAnnotation stroke) => stroke.Render(dc, Blank);

    public void Dispose()
    {
        _livePublish.Stop();
        _fade.Stop();
        _keys?.Dispose();
        if (_live)
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        CloseWindows();
        if (_capturing > 0)
            _layers = [];
    }
}
