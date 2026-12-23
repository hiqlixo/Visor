using System.Diagnostics;
using System.Windows.Input;
using Visor.Capture;
using Visor.Infrastructure;
using Visor.Native;

namespace Visor.Selection;

/// <summary>O que a seleção faz: escolher uma área, pegar uma cor (conta-gotas) ou medir (régua).</summary>
internal enum SelectionMode
{
    Area,
    Color,
    Measure,
}

/// <summary>
/// Resultado da seleção, em coordenadas virtuais: uma área, uma cor (conta-gotas ou tecla C)
/// ou uma medida (régua: largura e altura importam, a posição não).
/// </summary>
/// <param name="AsTable">No OCR: copiar como tabela (T na seleção).</param>
internal sealed record SelectionResult(PixelRect Area, uint? Color = null, PixelRect? Measurement = null, bool AsTable = false);

/// <summary>
/// Uma seleção sobre a tela congelada, com uma janela por monitor. Termina com um resultado
/// ou null (cancelado com Esc ou botão direito).
/// </summary>
internal sealed class SelectionSession
{
    private readonly TaskCompletionSource<SelectionResult?> _result = new();
    private readonly List<OverlayWindow> _windows = [];
    private readonly Stopwatch _clock;
    private readonly SlowPointer _slow = new();
    private OverlaySurface? _active; // a do monitor com o mouse
    private bool _ctrlReleased;      // o Ctrl do atalho (Ctrl+Shift+2) já foi solto: só depois ele deixa o ponteiro lento
    private bool _done;
    private bool? _table; // só no OCR: null = a tecla T não faz nada

    private SelectionSession(ScreenSnapshot snapshot, Stopwatch clock, SelectionMode mode, string? hint, bool smart = true, bool? table = null)
    {
        Snapshot = snapshot;
        _table = table;
        _clock = clock;
        Mode = mode;
        Smart = smart && SmartAreas && mode == SelectionMode.Area;
        Hint = table is { } asTable ? TextHint(asTable) : hint ?? DefaultHint(mode, Smart);
        LoupeVisible = !LoupeHidden;
    }

    public ScreenSnapshot Snapshot { get; }

    /// <summary>
    /// A lupa some com L e continua escondida nas próximas seleções (o App guarda em state.json → loupeHidden).
    /// As sessões sem janelas (testes) sempre começam com a lupa e não mexem nisto.
    /// </summary>
    public static bool LoupeHidden { get; set; }

    public static Action<bool>? LoupeHiddenChanged { get; set; }

    /// <summary>
    /// Reconhecer áreas (<see cref="SmartArea"/>): o encaixe começa na menor caixa em volta do mouse (um botão, um
    /// cartão), e a roda passa para a maior, a janela e o monitor. Desligado (configurações), só a janela, como antes.
    /// O App põe a opção; os testes ligam e desligam à vontade.
    /// </summary>
    public static bool SmartAreas { get; set; } = true;

    /// <summary>Esta seleção reconhece áreas (só a de área; a da captura com rolagem encaixa nas áreas que rolam).</summary>
    public bool Smart { get; }

    /// <summary>A lupa desta seleção (L liga e desliga).</summary>
    public bool LoupeVisible { get; private set; } = true;

    public SelectionMode Mode { get; }

    /// <summary>A dica no pé da tela.</summary>
    public string Hint { get; private set; }

    /// <param name="clock">Iniciado no atalho, para medir quanto a seleção demora a aparecer.</param>
    /// <param name="hint">Dica própria (ex.: no OCR); sem ela, a padrão do modo.</param>
    /// <param name="smart">Reconhecer áreas além das janelas (desligado na captura com rolagem).</param>
    /// <param name="table">No OCR: começa copiando como tabela (true) ou como texto (false), e T troca. Null fora do OCR.</param>
    public static Task<SelectionResult?> RunAsync(ScreenSnapshot snapshot, Stopwatch clock, SelectionMode mode = SelectionMode.Area, string? hint = null, bool smart = true, bool? table = null)
    {
        var session = new SelectionSession(snapshot, clock, mode, hint, smart, table);
        session.Open();
        return session._result.Task;
    }

    /// <summary>Sessão sem janelas, para os testes desenharem uma <see cref="OverlaySurface"/> direto num bitmap.</summary>
    internal static SelectionSession CreateDetached(ScreenSnapshot snapshot, SelectionMode mode, bool? table = null, string? hint = null) =>
        new(snapshot, Stopwatch.StartNew(), mode, hint, table: table) { Detached = true, LoupeVisible = true };

    /// <summary>
    /// Sem janelas (testes e imagens do README): não lê o teclado de verdade. Um Shift apertado por quem
    /// usa o PC na hora deixava a seleção quadrada na imagem.
    /// </summary>
    internal bool Detached { get; private init; }

    private static string DefaultHint(SelectionMode mode, bool smart) => mode switch
    {
        SelectionMode.Color => "Clique para copiar a cor   ·   Setas: 1 px   ·   Z: ampliar   ·   Ctrl: devagar   ·   Esc: cancelar",
        SelectionMode.Measure => "A régua mede até a cor mudar   ·   Arraste para medir uma área   ·   Clique copia a medida   ·   Z: ampliar   ·   Esc: cancelar",
        _ when smart => "Arraste para selecionar   ·   Clique: a área marcada   ·   Roda: área maior ou menor   ·   Enter: tela   ·   C: copiar cor   ·   Espaço: mover   ·   Shift: quadrado   ·   Z: ampliar   ·   Ctrl: devagar   ·   L: lupa   ·   Esc: cancelar",
        _ => "Arraste para selecionar   ·   Clique: janela   ·   Enter: tela   ·   C: copiar cor   ·   Espaço: mover   ·   Shift: quadrado   ·   Z: ampliar   ·   Ctrl: devagar   ·   L: lupa   ·   Esc: cancelar",
    };

    /// <summary>A dica do OCR, com o que vai ser copiado e a tecla que troca.</summary>
    private static string TextHint(bool table) =>
        (table ? "Selecione a tabela a copiar   ·   T: copiar como texto corrido" : "Selecione o texto a copiar   ·   T: copiar como tabela (Excel)")
        + "   ·   Clique: janela inteira   ·   Enter: tela   ·   Esc: cancelar";

    private void Open()
    {
        _ctrlReleased = !CtrlDown;
        var cursor = Displays.CursorPosition();
        foreach (var monitor in Snapshot.Monitors)
        {
            var window = new OverlayWindow(this, monitor, cursor);
            window.Closed += (_, _) => Complete(null); // Alt+F4 ou fechamento por fora
            _windows.Add(window);
        }

        var main = _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(cursor.X, cursor.Y)) ?? _windows[0];
        _active = main.Surface;
        main.ContentRendered += (_, _) =>
            Log.Info($"Seleção ({Mode}) aberta em {_clock.ElapsedMilliseconds} ms ({_windows.Count} monitor(es), {Snapshot.Windows.Count} janelas para encaixe)");
        foreach (var window in _windows)
            window.Show();
        // Aberta por atalho, a janela pode tomar o foco; assim Esc, Enter e C funcionam de cara.
        main.Activate();
        NativeMethods.SetForegroundWindow(main.Handle);
        main.Surface.Focus();
    }

    /// <summary>O cursor entrou num monitor: os outros escondem a lupa.</summary>
    public void CursorOn(OverlaySurface surface)
    {
        if (_active == surface)
            return;
        _active = surface;
        foreach (var window in _windows)
        {
            if (window.Surface != surface)
            {
                window.Surface.ZoomOut(moveCursor: false); // o zoom fica só no monitor onde começou
                window.Surface.ClearCursor();
            }
        }
    }

    private static bool CtrlDown => Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);

    /// <summary>
    /// Ctrl segurado: o ponteiro anda a um quarto da velocidade (<see cref="SlowPointer"/>). Chamado a cada
    /// movimento do mouse; devolve onde o cursor foi posto (coordenadas virtuais), ou null se ficou onde estava.
    /// O Ctrl que vem apertado do atalho (Ctrl+Shift+2) só passa a valer depois de solto uma vez.
    /// </summary>
    public (int X, int Y)? SlowDown()
    {
        if (Detached)
            return null;
        var ctrl = CtrlDown;
        if (!ctrl)
            _ctrlReleased = true;
        var target = _slow.Move(Displays.CursorPosition(), ctrl && _ctrlReleased, Snapshot.Bounds);
        if (target is { } t)
            NativeMethods.SetCursorPos(t.X, t.Y);
        return target;
    }

    /// <summary>Põe o cursor num ponto (coordenadas virtuais) sem atrapalhar o ponteiro lento.</summary>
    public void MoveCursor(int x, int y)
    {
        if (Detached)
            return; // testes: nunca mexe no mouse de quem usa o PC
        NativeMethods.SetCursorPos(x, y);
        _slow.Reset((x, y));
    }

    private void ToggleLoupe()
    {
        LoupeVisible = !LoupeVisible;
        if (!Detached)
        {
            LoupeHidden = !LoupeVisible;
            LoupeHiddenChanged?.Invoke(LoupeHidden);
        }
        foreach (var window in _windows)
            window.Surface.InvalidateVisual();
    }

    public bool HandleKey(Key key)
    {
        // Com o zoom, o pixel da imagem sob o mouse não é o da tela onde o cursor está.
        var (x, y) = _active?.ZoomedPixel() ?? Displays.CursorPosition();
        switch (key)
        {
            case Key.Escape:
                Complete(null);
                return true;
            case Key.Enter:
                var monitor = Displays.At(Snapshot.Monitors, x, y).Bounds;
                Complete(Mode switch
                {
                    SelectionMode.Color => new SelectionResult(default, Snapshot.ColorAt(x, y)),
                    SelectionMode.Measure => new SelectionResult(default, Measurement: Ruler.Measure(Snapshot, x, y, monitor)),
                    _ => new SelectionResult(monitor),
                });
                return true;
            case Key.C:
                Complete(new SelectionResult(default, Snapshot.ColorAt(x, y)));
                return true;
            case Key.L:
                ToggleLoupe();
                return true;
            case Key.T when _table is { } table:
                _table = !table;
                Hint = TextHint(!table);
                foreach (var window in _windows)
                    window.Surface.InvalidateVisual();
                return true;
            case Key.Z:
                // Segurado: a tela do monitor do mouse fica 10× maior em volta dele; soltar volta (HandleKeyUp).
                _active?.ZoomIn();
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.A or Key.D or Key.W or Key.S:
                // Setas (ou WASD, como no Shottr) movem o cursor 1 px (10 com Shift) para acertar a borda com precisão.
                var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                var dx = key is Key.Left or Key.A ? -step : key is Key.Right or Key.D ? step : 0;
                var dy = key is Key.Up or Key.W ? -step : key is Key.Down or Key.S ? step : 0;
                if (_active?.Nudge(dx, dy) != true) // com zoom, anda 1 pixel da imagem (10 da tela)
                    MoveCursor(x + dx, y + dy);
                return true;
            default:
                return false;
        }
    }

    public bool HandleKeyUp(Key key)
    {
        if (key != Key.Z)
            return false;
        foreach (var window in _windows)
            window.Surface.ZoomOut(moveCursor: true);
        return true;
    }

    public void Complete(SelectionResult? result)
    {
        if (_done)
            return;
        _done = true;
        foreach (var window in _windows)
            window.Close();
        _result.TrySetResult(result is null ? null : result with { AsTable = _table == true });
    }
}
