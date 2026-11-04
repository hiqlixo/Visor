using System.Diagnostics;
using System.Windows.Input;
using Captura.Capture;
using Captura.Infrastructure;
using Captura.Native;

namespace Captura.Selection;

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
internal sealed record SelectionResult(PixelRect Area, uint? Color = null, PixelRect? Measurement = null);

/// <summary>
/// Uma seleção sobre a tela congelada, com uma janela por monitor. Termina com um resultado
/// ou null (cancelado com Esc ou botão direito).
/// </summary>
internal sealed class SelectionSession
{
    private readonly TaskCompletionSource<SelectionResult?> _result = new();
    private readonly List<OverlayWindow> _windows = [];
    private readonly Stopwatch _clock;
    private bool _done;

    private SelectionSession(ScreenSnapshot snapshot, Stopwatch clock, SelectionMode mode, string? hint)
    {
        Snapshot = snapshot;
        _clock = clock;
        Mode = mode;
        Hint = hint ?? DefaultHint(mode);
    }

    public ScreenSnapshot Snapshot { get; }

    public SelectionMode Mode { get; }

    /// <summary>A dica no pé da tela.</summary>
    public string Hint { get; }

    /// <param name="clock">Iniciado no atalho, para medir quanto a seleção demora a aparecer.</param>
    /// <param name="hint">Dica própria (ex.: no OCR); sem ela, a padrão do modo.</param>
    public static Task<SelectionResult?> RunAsync(ScreenSnapshot snapshot, Stopwatch clock, SelectionMode mode = SelectionMode.Area, string? hint = null)
    {
        var session = new SelectionSession(snapshot, clock, mode, hint);
        session.Open();
        return session._result.Task;
    }

    /// <summary>Sessão sem janelas, para os testes desenharem uma <see cref="OverlaySurface"/> direto num bitmap.</summary>
    internal static SelectionSession CreateDetached(ScreenSnapshot snapshot, SelectionMode mode) =>
        new(snapshot, Stopwatch.StartNew(), mode, null) { Detached = true };

    /// <summary>
    /// Sem janelas (testes e imagens do README): não lê o teclado de verdade. Um Shift apertado por quem
    /// usa o PC na hora deixava a seleção quadrada na imagem.
    /// </summary>
    internal bool Detached { get; private init; }

    private static string DefaultHint(SelectionMode mode) => mode switch
    {
        SelectionMode.Color => "Clique para copiar a cor   ·   Setas: 1 px   ·   Esc: cancelar",
        SelectionMode.Measure => "A régua mede até a cor mudar   ·   Arraste para medir uma área   ·   Clique copia a medida   ·   Esc: cancelar",
        _ => "Arraste para selecionar   ·   Clique: janela   ·   Enter: tela   ·   C: copiar cor   ·   Espaço: mover   ·   Shift: quadrado   ·   Esc: cancelar",
    };

    private void Open()
    {
        var cursor = Displays.CursorPosition();
        foreach (var monitor in Snapshot.Monitors)
        {
            var window = new OverlayWindow(this, monitor, cursor);
            window.Closed += (_, _) => Complete(null); // Alt+F4 ou fechamento por fora
            _windows.Add(window);
        }

        var main = _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(cursor.X, cursor.Y)) ?? _windows[0];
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
        foreach (var window in _windows)
        {
            if (window.Surface != surface)
                window.Surface.ClearCursor();
        }
    }

    public bool HandleKey(Key key)
    {
        var (x, y) = Displays.CursorPosition();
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
            case Key.Left or Key.Right or Key.Up or Key.Down:
                // Setas movem o cursor 1 px (10 com Shift) para acertar a borda com precisão.
                var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                var dx = key == Key.Left ? -step : key == Key.Right ? step : 0;
                var dy = key == Key.Up ? -step : key == Key.Down ? step : 0;
                NativeMethods.SetCursorPos(x + dx, y + dy);
                return true;
            default:
                return false;
        }
    }

    public void Complete(SelectionResult? result)
    {
        if (_done)
            return;
        _done = true;
        foreach (var window in _windows)
            window.Close();
        _result.TrySetResult(result);
    }
}
