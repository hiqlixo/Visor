using System.Runtime.InteropServices;
using System.Windows.Interop;
using Visor.Infrastructure;
using static Visor.Native.NativeMethods;

namespace Visor.Ink;

/// <summary>Uma tecla do modo de desenho.</summary>
internal enum InkKey
{
    Escape,
    Undo,
    Color, // com o índice da cor
}

/// <summary>
/// As teclas do modo de desenho na tela: Esc, Ctrl+Z e 1 a 6 (também no teclado numérico). Registradas com o
/// RegisterHotKey só enquanto o modo está ligado, numa janela só de mensagens, como o Espaço do Explorer
/// (seção 24): nada de hook de teclado, e fora do modo essas teclas são dos outros programas.
/// </summary>
internal sealed class InkKeys : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModControl = 0x2;
    private const uint ModNoRepeat = 0x4000;
    private const int EscapeId = 1, UndoId = 2, ColorId = 10, NumpadId = 20;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _window;
    private readonly List<int> _registered = [];

    public InkKeys()
    {
        _window = new HwndSource(new HwndSourceParameters("VisorInkKeys") { ParentWindow = HwndMessage, WindowStyle = 0 });
        _window.AddHook(WndProc);
    }

    /// <summary>A tecla e, para as cores, o índice (0 a 5).</summary>
    public event Action<InkKey, int>? Pressed;

    public bool Registered => _registered.Count > 0;

    public void Register()
    {
        if (Registered)
            return;
        Add(EscapeId, ModNoRepeat, VkEscape, "Esc");
        Add(UndoId, ModControl, 'Z', "Ctrl+Z"); // repete segurando: desfaz vários
        for (var i = 0; i < Editor.EditorPalette.Swatches.Length; i++)
        {
            Add(ColorId + i, ModNoRepeat, (uint)('1' + i), $"{i + 1}");
            Add(NumpadId + i, ModNoRepeat, VkNumpad1 + (uint)i, $"{i + 1} do teclado numérico");
        }
    }

    public void Unregister()
    {
        foreach (var id in _registered)
            UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    private void Add(int id, uint modifiers, uint key, string name)
    {
        if (RegisterHotKey(_window.Handle, id, modifiers, key))
            _registered.Add(id);
        else
            Log.Warn($"Desenho na tela: a tecla {name} está com outro programa (erro {Marshal.GetLastPInvokeError()})");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey)
            return IntPtr.Zero;
        var id = wParam.ToInt32();
        (InkKey Key, int Index)? press = id switch
        {
            EscapeId => (InkKey.Escape, 0),
            UndoId => (InkKey.Undo, 0),
            >= ColorId and < ColorId + 6 => (InkKey.Color, id - ColorId),
            >= NumpadId and < NumpadId + 6 => (InkKey.Color, id - NumpadId),
            _ => null,
        };
        if (press is { } p)
        {
            handled = true;
            _window.Dispatcher.InvokeAsync(() => Pressed?.Invoke(p.Key, p.Index));
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
