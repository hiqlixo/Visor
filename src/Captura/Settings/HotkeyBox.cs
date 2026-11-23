using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Captura.Hotkeys;
using Captura.Ui;

namespace Captura.Settings;

/// <summary>
/// Caixa que grava um atalho: clique nela e aperte a combinação. Delete ou Backspace apagam,
/// Esc desiste. Sem Ctrl, Alt, Shift ou Win, só vale tecla que não serve para digitar (F1–F24,
/// PrtSc, Pause), para o atalho não roubar letras de outros programas.
/// </summary>
internal sealed class HotkeyBox : Border
{
    private static readonly Brush Idle = Frozen(Color.FromRgb(0x4A, 0x4A, 0x4A));
    private static readonly Brush Field = Frozen(Color.FromRgb(0x1E, 0x1E, 0x1E));

    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private bool _recording;
    private bool _refused;
    private string? _partial; // modificadores já apertados enquanto grava ("Ctrl+Shift+…")

    /// <param name="singleKey">
    /// Grava uma tecla só (A–Z ou 0–9, sem Ctrl nem Alt), para as ferramentas do editor; sem isso, um atalho global.
    /// </param>
    public HotkeyBox(string? value, bool singleKey = false)
    {
        SingleKey = singleKey;
        Value = value;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        Height = 30;
        CornerRadius = new CornerRadius(5);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 0, 10, 0);
        Background = Field;
        Child = _text;
        Refresh();
    }

    /// <summary>Uma tecla só, de ferramenta do editor ("V", "1").</summary>
    public bool SingleKey { get; }

    /// <summary>O atalho no formato do settings.json ("Ctrl+Shift+2"), ou null.</summary>
    public string? Value { get; private set; }

    /// <summary>O Windows recusou este atalho (outro programa já usa).</summary>
    public bool Refused
    {
        get => _refused;
        set
        {
            _refused = value;
            Refresh();
        }
    }

    /// <summary>A pessoa gravou (ou apagou, com null) um atalho.</summary>
    public event Action<HotkeyBox>? Recorded;

    public event Action? RecordingStarted;

    public event Action? RecordingEnded;

    /// <summary>Troca o valor sem avisar (quando o mesmo atalho vai para outra ação).</summary>
    public void Clear() => SetValue(null);

    /// <summary>Põe um valor sem avisar (voltar às teclas de fábrica).</summary>
    public void SetValue(string? value)
    {
        Value = value;
        Refused = false;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        StartRecording();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        StopRecording();
    }

    /// <summary>Começa a gravar (o foco chama; os testes também, já que a janela deles não tem foco).</summary>
    internal void StartRecording()
    {
        if (_recording)
            return;
        _recording = true;
        _partial = null;
        RecordingStarted?.Invoke();
        Refresh();
    }

    private void StopRecording()
    {
        if (!_recording)
            return;
        _recording = false;
        _partial = null;
        Refresh();
        RecordingEnded?.Invoke();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Tab (também Shift+Tab e Ctrl+Tab) continua passando de campo, e Alt+F4 fecha a janela: gravados,
        // virariam atalhos globais e deixariam de funcionar em todo programa.
        if (key == Key.Tab || (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt))
            return;
        e.Handled = Press(key, Keyboard.Modifiers);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        // O Windows só manda o PrtSc ao soltar a tecla.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Snapshot)
        {
            e.Handled = true;
            Press(key, Keyboard.Modifiers);
        }
        else if (_recording && IsModifier(key))
        {
            _partial = Keyboard.Modifiers == ModifierKeys.None ? null : Describe(Keyboard.Modifiers) + "…";
            Refresh();
        }
    }

    /// <summary>Uma tecla durante a gravação (o teclado chama; os testes também). True = foi usada.</summary>
    internal bool Press(Key key, ModifierKeys modifiers)
    {
        if (!_recording)
            return false;
        switch (key)
        {
            case Key.Escape:
                Finish();
                return true;
            case Key.Delete or Key.Back when modifiers == ModifierKeys.None:
                Value = null;
                _refused = false;
                Recorded?.Invoke(this);
                Finish();
                return true;
        }
        if (SingleKey)
        {
            if (IsModifier(key))
                return true;
            if (modifiers != ModifierKeys.None || Editor.EditorShortcuts.Name(key) is not { } single)
            {
                _partial = "Só uma letra ou um número";
                Refresh();
                return true;
            }
            Value = single;
            Recorded?.Invoke(this);
            Finish();
            return true;
        }
        if (IsModifier(key))
        {
            _partial = Describe(modifiers) + "…";
            Refresh();
            return true;
        }
        if (Format(key, modifiers) is not { } text)
        {
            _partial = modifiers == ModifierKeys.Shift ? "Só com Shift é digitação: use Ctrl, Alt ou Win junto" : "Use Ctrl, Alt, Shift ou Win junto";
            Refresh();
            return true;
        }
        Value = text;
        _refused = false;
        Recorded?.Invoke(this);
        Finish();
        return true;
    }

    /// <summary>"Ctrl+Shift+2", "Alt+F9", "PrintScreen"; null se a combinação não serve de atalho.</summary>
    internal static string? Format(Key key, ModifierKeys modifiers)
    {
        var name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.A and <= Key.Z => key.ToString(),
            Key.Snapshot => "PrintScreen",
            Key.LWin or Key.RWin or Key.Apps or Key.Capital or Key.NumLock or Key.ImeProcessed or Key.DeadCharProcessed => null,
            _ => key.ToString(),
        };
        if (name is null)
            return null;
        var free = key is >= Key.F1 and <= Key.F24 or Key.Snapshot or Key.Pause or Key.Scroll;
        // Tecla comum sozinha ou só com Shift é digitação (maiúscula, "@" no ABNT2, Shift+Tab, Shift+setas).
        if ((modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift) && !free)
            return null;
        // Do próprio Windows: o menu da janela, fechar e trocar de janela.
        if (modifiers == ModifierKeys.Alt && key is Key.Space or Key.F4 or Key.Tab or Key.Escape)
            return null;
        var text = modifiers == ModifierKeys.None ? name : $"{Describe(modifiers)}+{name}";
        return Hotkey.TryParse(text, out _) ? text : null;
    }

    /// <summary>Mesmo atalho escrito de jeitos diferentes ("ctrl+shift+2" e "Ctrl+Shift+2")?</summary>
    internal static bool Same(string? a, string? b) =>
        a is not null && b is not null && Hotkey.TryParse(a, out var x) && Hotkey.TryParse(b, out var y)
        && x.Modifiers == y.Modifiers && x.VirtualKey == y.VirtualKey;

    private void Finish()
    {
        // Tira o foco da caixa: a gravação acaba e os atalhos voltam a valer.
        if (IsKeyboardFocused)
            Keyboard.ClearFocus();
        StopRecording();
    }

    private void Refresh()
    {
        if (_recording)
        {
            _text.Text = _partial ?? (SingleKey ? "Aperte a tecla…" : "Aperte o atalho…");
            _text.Foreground = Brushes.White;
            BorderBrush = Theme.Accent;
            ToolTip = "Delete apaga · Esc desiste";
            return;
        }
        _text.Text = Value is null ? "Nenhum" : Display(Value);
        _text.Foreground = Value is null ? Theme.Faint : Brushes.White;
        BorderBrush = _refused ? Theme.Warning : Idle;
        ToolTip = _refused ? "Outro programa já usa este atalho: escolha outro" : SingleKey ? "Clique e aperte uma letra ou um número" : "Clique e aperte a combinação";
    }

    private static string Display(string value) => value.Replace("PrintScreen", "PrtSc", StringComparison.OrdinalIgnoreCase);

    private static string Describe(ModifierKeys modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(ModifierKeys.Control))
            parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift))
            parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows))
            parts.Add("Win");
        return string.Join('+', parts);
    }

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
