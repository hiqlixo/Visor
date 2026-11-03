using System.Runtime.InteropServices;
using System.Windows.Interop;
using Captura.Infrastructure;
using Captura.Native;

namespace Captura.Hotkeys;

/// <summary>
/// Atalhos globais via RegisterHotKey numa janela só de mensagens. Nada de hook de
/// teclado: hooks globais pesam em toda tecla digitada e parecem keylogger para antivírus.
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _window;
    private readonly Dictionary<int, (Hotkey Key, CaptureAction Action)> _registered = [];
    private int _nextId = 1;

    public HotkeyService()
    {
        _window = new HwndSource(new HwndSourceParameters("CapturaHotkeys") { ParentWindow = HwndMessage, WindowStyle = 0 });
        _window.AddHook(WndProc);
    }

    public event Action<CaptureAction>? Pressed;

    /// <summary>Retorna false se o Windows recusar, normalmente porque outro programa já usa o atalho.</summary>
    public bool Register(Hotkey hotkey, CaptureAction action)
    {
        var id = _nextId++;
        if (!NativeMethods.RegisterHotKey(_window.Handle, id, hotkey.Modifiers | ModNoRepeat, hotkey.VirtualKey))
        {
            Log.Warn($"Atalho {hotkey.Text} recusado pelo Windows (erro {Marshal.GetLastPInvokeError()}); outro programa deve estar usando.");
            return false;
        }
        _registered[id] = (hotkey, action);
        Log.Info($"Atalho {hotkey.Text} -> {action}");
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered.Keys)
            NativeMethods.UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var entry))
        {
            handled = true;
            Log.Info($"Atalho {entry.Key.Text} pressionado");
            // Sai do WndProc antes de capturar.
            _window.Dispatcher.InvokeAsync(() => Pressed?.Invoke(entry.Action));
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
