using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Editor;
using Visor.Infrastructure;
using static Visor.Native.NativeMethods;

namespace Visor.Ink;

/// <summary>
/// Uma camada do desenho pronta para a gravação: os pixels (Pbgra32, alfa já multiplicado, como o AlphaBlend do GDI
/// pede) de um retângulo da área de trabalho virtual. Imutável: a thread de captura lê sem trava.
/// </summary>
internal sealed record InkLayer(PixelRect Bounds, byte[] Pixels, long Version);

/// <summary>
/// Desenho ao vivo na tela: com a função ligada, segurar o Alt esquerdo deixa riscar com o mouse por cima de tudo, e o
/// risco fica na tela enquanto o PC é usado normalmente (com o Alt solto, os cliques passam direto). Alt + clique
/// direito desfaz o último risco; o atalho "drawClear" apaga tudo.
/// <para>
/// Sem hook de teclado (regra do projeto): um timer lê o estado do Alt com o GetAsyncKeyState, e só enquanto a função
/// está ligada, que é desligada de fábrica (seção 27). Uma janela transparente por monitor (como a seleção), sempre no
/// topo, sem pegar o foco; ela só pega o mouse com o Alt seguro, e fica escondida quando não há nada desenhado.
/// </para>
/// <para>
/// Os riscos ficam em pixels físicos da área de trabalho virtual (sobrevivem à troca de monitores). Nas capturas, a
/// janela entra como qualquer outra; na gravação do Visor (BitBlt sem CAPTUREBLT, que pode deixar as janelas em
/// camadas de fora), ela sai da captura e o desenho entra pelas <see cref="Layers"/>, desenhadas por cima de cada quadro.
/// </para>
/// </summary>
internal sealed class ScreenInk : IDisposable
{
    private static readonly ImagePixels Blank = ImagePixels.FromBgra(new byte[4], 1, 1, hasAlpha: true);
    private static volatile InkLayer[] _layers = [];

    private readonly bool _live;
    private readonly List<FreehandAnnotation> _strokes = [];
    private readonly List<InkWindow> _windows = [];
    private readonly DispatcherTimer _poll;
    private readonly DispatcherTimer _livePublish;
    private string? _layout;         // os monitores das janelas abertas
    private bool _enabled;
    private bool _held;              // o Alt esquerdo está seguro (sem Ctrl nem Win)
    private bool _armed;             // as janelas pegam o mouse
    private bool _maskSent;          // a tecla neutra já foi mandada neste Alt
    private int _capturing;          // gravações em andamento
    private long _version;
    private bool _drawing;
    private List<Point> _points = [];
    private Point _pen;              // o ponto suavizado (segue o mouse só uma fração do caminho)
    private Point _raw;              // onde o mouse está
    private double _thickness;
    private InkLayer? _committed;
    private InkLayer? _liveLayer;

    /// <param name="live">
    /// false nos testes: sem janelas, sem ler o teclado e sem mandar a tecla neutra; o Alt vem de <see cref="SetHeld"/>.
    /// </param>
    public ScreenInk(bool live = true)
    {
        _live = live;
        _poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        _poll.Tick += (_, _) => SetHeld(ReadKeys());
        _livePublish = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _livePublish.Tick += (_, _) =>
        {
            _livePublish.Stop();
            PublishLive();
        };
        if (live)
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
    }

    /// <summary>A do app (posta pelo App); a gravação avisa quando começa e termina.</summary>
    public static ScreenInk? Current { get; set; }

    /// <summary>O desenho para a gravação: vazio fora dela ou sem riscos. Lido pela thread de captura.</summary>
    public static IReadOnlyList<InkLayer> Layers => _layers;

    /// <summary>Os riscos, do mais antigo ao mais novo, em pixels da área de trabalho virtual.</summary>
    public IReadOnlyList<FreehandAnnotation> Strokes => _strokes;

    /// <summary>Cor dos próximos riscos.</summary>
    public Color Color { get; set; } = EditorPalette.Swatches[0];

    /// <summary>Espessura dos próximos riscos: 0, 1 ou 2 (as da caneta do editor, em DIPs do monitor).</summary>
    public int Level { get; set; } = 1;

    /// <summary>Com o Alt seguro, as janelas pegam o mouse.</summary>
    internal bool Armed => _armed;

    internal bool Drawing => _drawing;

    internal IReadOnlyList<InkWindow> Windows => _windows;

    /// <summary>
    /// Ligada, o Alt passa a desenhar. Desligar apaga o desenho e fecha as janelas.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
                return;
            _enabled = value;
            Log.Info(value ? "Desenho na tela ligado" : "Desenho na tela desligado");
            if (value)
            {
                if (_live)
                {
                    _poll.Start();
                    EnsureWindows(); // criadas já escondidas: o primeiro Alt não espera a janela nascer
                }
                return;
            }
            _poll.Stop();
            SetHeld(false);
            Clear();
            CloseWindows();
        }
    }

    /// <summary>O Alt esquerdo sem Ctrl (o AltGr do ABNT2 é Ctrl+Alt) e sem a tecla do Windows; o Shift pode.</summary>
    internal static bool IsDrawChord(bool leftAlt, bool ctrl, bool win) => leftAlt && !ctrl && !win;

    private static bool ReadKeys()
    {
        static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        return IsDrawChord(Down(VkLeftAlt), Down(VkControl), Down(VkLeftWin) || Down(VkRightWin));
    }

    /// <summary>O Alt foi apertado ou solto (o timer, ou os testes).</summary>
    internal void SetHeld(bool held)
    {
        if (held == _held)
            return;
        _held = held;
        if (held)
        {
            _maskSent = false;
            // Num jogo em tela cheia exclusiva, uma janela por cima tira o jogo da tela cheia, e o Alt é tecla do jogo.
            if (!_enabled || DisplayState.IsFullScreenGame())
                return;
            Arm();
        }
        else if (!_drawing)
        {
            Disarm();
        }
    }

    private void Arm()
    {
        _armed = true;
        if (!_live)
            return;
        EnsureWindows();
        foreach (var window in _windows)
        {
            window.SetArmed(true);
            window.ShowOnTop(); // outra janela "sempre visível" pode ter aparecido por cima
        }
    }

    private void Disarm()
    {
        if (!_armed)
            return;
        _armed = false;
        foreach (var window in _windows)
            window.SetArmed(false);
        UpdateVisibility();
    }

    /// <summary>As janelas ficam escondidas sem nada desenhado e sem o Alt (nada sobre um jogo ou vídeo em tela cheia).</summary>
    private void UpdateVisibility()
    {
        var visible = _armed || _drawing || _strokes.Count > 0;
        foreach (var window in _windows)
        {
            if (visible)
                window.ShowOnTop();
            else
                window.Hide();
        }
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
                window.Add(stroke);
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
        _poll.Dispatcher.InvokeAsync(() =>
        {
            if (!_enabled || _windows.Count == 0)
                return;
            if (_drawing)
                PointerUp();
            EnsureWindows();
            foreach (var window in _windows)
                window.SetArmed(_armed);
            UpdateVisibility();
        });

    /// <summary>
    /// O programa da frente recebeu o Alt apertado e, ao soltar, abriria o menu dele (a barra de menus, o ⋮ do
    /// navegador): uma tecla sem uso no meio faz ele entender que o Alt fez parte de uma combinação. É o que o
    /// AutoHotkey faz (a "tecla máscara"). Uma vez por Alt, e só se ele desenhou ou desfez algo.
    /// </summary>
    private void SendMask()
    {
        if (_maskSent || !_held)
            return;
        _maskSent = true;
        if (!_live)
            return;
        KeyInput[] keys =
        [
            new() { Type = InputKeyboard, Key = new KeyboardInput { Vk = VkUnassigned } },
            new() { Type = InputKeyboard, Key = new KeyboardInput { Vk = VkUnassigned, Flags = KeyEventKeyUp } },
        ];
        SendKeys((uint)keys.Length, keys, System.Runtime.InteropServices.Marshal.SizeOf<KeyInput>());
    }

    /// <summary>Começa um risco no ponto (pixels da área de trabalho virtual). False se o Alt não está seguro.</summary>
    /// <param name="scale">A escala do monitor: a espessura é em DIPs, como a caneta do editor.</param>
    internal bool PointerDown(InkWindow? window, Point point, double scale)
    {
        if (!_armed || _drawing)
            return false;
        SendMask();
        _drawing = true;
        _thickness = EditorPalette.Stroke[Math.Clamp(Level, 0, EditorPalette.Stroke.Length - 1)] * scale;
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

    /// <summary>Termina o risco (soltou o botão, ou perdeu o mouse); com o Alt já solto, os cliques voltam a passar.</summary>
    internal void PointerUp()
    {
        if (!_drawing)
            return;
        if ((_raw - _points[^1]).Length >= 0.6)
            _points.Add(_raw); // ao soltar, o traço vai até onde o mouse parou
        var stroke = new FreehandAnnotation(Geometry2D.Simplify(_points, 0.5), Color, _thickness);
        _drawing = false;
        ShowLive(null);
        _points = [];
        _livePublish.Stop();
        _liveLayer = null;
        _strokes.Add(stroke);
        foreach (var window in _windows)
            window.Add(stroke);
        PublishCommitted();
        if (!_held)
            Disarm();
    }

    /// <summary>Desfaz o último risco (Alt + clique direito).</summary>
    internal void Undo()
    {
        if (_drawing || _strokes.Count == 0)
            return;
        SendMask();
        _strokes.RemoveAt(_strokes.Count - 1);
        foreach (var window in _windows)
            window.RemoveLast();
        PublishCommitted();
        UpdateVisibility();
    }

    /// <summary>Apaga tudo (o atalho "drawClear"). Um risco no meio é descartado.</summary>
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
        foreach (var window in _windows)
            window.ClearStrokes();
        PublishCommitted();
        if (!_held)
            Disarm();
        UpdateVisibility();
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
        _committed = Render(_strokes, Displays.VirtualScreen(), ++_version);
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
    internal static InkLayer? Render(IReadOnlyList<FreehandAnnotation> strokes, PixelRect screen, long version)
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
            foreach (var stroke in strokes)
                stroke.Render(dc, Blank);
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
        _poll.Stop();
        _livePublish.Stop();
        if (_live)
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        CloseWindows();
        if (_capturing > 0)
            _layers = [];
    }
}
