using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Captura.Infrastructure;
using Captura.Native;

namespace Captura.Preview;

/// <summary>
/// Espaço no Explorer (e na área de trabalho) abre a pré-visualização do arquivo selecionado. Sem hook de teclado:
/// o Visor só ouve quando o foco muda (SetWinEventHook, o que os leitores de tela usam) e registra o Espaço como
/// atalho (RegisterHotKey) só enquanto o foco está na lista de arquivos. Renomear (F2), a barra de endereço e a
/// busca tiram o foco da lista, e o Espaço volta a ser só Espaço. Com a janela aberta, o Esc também é registrado,
/// e a pré-visualização acompanha a seleção quando a pessoa anda com as setas.
/// </summary>
internal sealed class ExplorerSpace : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkSpace = 0x20;
    private const uint VkEscape = 0x1B;
    private const int SpaceId = 1;
    private const int EscapeId = 2;
    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMenuPopupEnd = 0x0007;
    private const uint EventObjectFocus = 0x8005;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint GuiInMoveSize = 0x2;
    private const uint GuiInMenuMode = 0x4;
    private const uint GuiPopupMenuMode = 0x10;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _window;
    private readonly WinEventProc _callback; // guardado: o coletor de lixo não pode levar o delegado
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private IntPtr _foregroundHook;
    private IntPtr _focusHook;
    private bool _enabled;
    private bool _space;
    private bool _escape;
    private (IntPtr View, IntPtr Root, bool Desktop)? _list; // a lista com o foco, se é do Explorer
    private (IntPtr View, IntPtr Root, bool Desktop)? _previewing; // a lista de onde veio a janela aberta

    public ExplorerSpace()
    {
        _window = new HwndSource(new HwndSourceParameters("CapturaExplorerSpace") { ParentWindow = HwndMessage, WindowStyle = 0 });
        _window.AddHook(WndProc);
        _callback = OnWinEvent;
        _follow.Tick += (_, _) => FollowSelection();
    }

    /// <summary>Liga e desliga (opção "Espaço pré-visualiza no Explorer").</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled)
                return;
            _enabled = value;
            if (value)
            {
                _foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemMenuPopupEnd, IntPtr.Zero, _callback, 0, 0, WinEventOutOfContext);
                _focusHook = SetWinEventHook(EventObjectFocus, EventObjectFocus, IntPtr.Zero, _callback, 0, 0, WinEventOutOfContext);
                if (_foregroundHook == IntPtr.Zero || _focusHook == IntPtr.Zero)
                    Log.Warn("Espaço no Explorer: o Windows recusou o aviso de troca de foco");
                Update();
            }
            else
            {
                Unhook();
                Release();
                _list = null;
            }
        }
    }

    private void OnWinEvent(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time) => Update();

    /// <summary>O foco mudou: o Espaço fica registrado só com o foco na lista de arquivos de uma janela do Explorer.</summary>
    private void Update()
    {
        if (!_enabled)
            return;
        _list = FocusedList();
        SetSpace(_list is not null);
        // Esc só com a janela aberta e vinda desta lista; senão o Esc do Explorer (cancelar a seleção) continua.
        SetEscape(_list is not null && PreviewWindow.IsOpenFor(this));
        if (PreviewWindow.IsOpenFor(this))
            _follow.Start();
        else
            _follow.Stop();
    }

    /// <summary>
    /// A lista do Explorer (SHELLDLL_DefView › DirectUIHWND, ou › SysListView32 na área de trabalho) com o foco do teclado, na janela da frente. Null em
    /// qualquer outro lugar: a barra de endereço e a busca (XAML), a caixa de renomear (Edit), um menu aberto.
    /// </summary>
    private static (IntPtr View, IntPtr Root, bool Desktop)? FocusedList()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return null;
        var rootClass = ClassOf(foreground);
        var desktop = rootClass is "Progman" or "WorkerW";
        if (!desktop && rootClass != "CabinetWClass")
            return null;
        var thread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || (info.Flags & (GuiInMenuMode | GuiPopupMenuMode | GuiInMoveSize)) != 0)
            return null;
        // A lista do Explorer é DirectUIHWND; a da área de trabalho continua sendo a SysListView32 antiga.
        if (info.Focus == IntPtr.Zero || ClassOf(info.Focus) is not ("DirectUIHWND" or "SysListView32"))
            return null;
        var view = GetParent(info.Focus);
        return view != IntPtr.Zero && ClassOf(view) == "SHELLDLL_DefView" ? (view, foreground, desktop) : null;
    }

    private void SetSpace(bool on)
    {
        if (on == _space)
            return;
        if (on)
            _space = NativeMethods.RegisterHotKey(_window.Handle, SpaceId, ModNoRepeat, VkSpace);
        else
        {
            NativeMethods.UnregisterHotKey(_window.Handle, SpaceId);
            _space = false;
        }
    }

    private void SetEscape(bool on)
    {
        if (on == _escape)
            return;
        if (on)
            _escape = NativeMethods.RegisterHotKey(_window.Handle, EscapeId, ModNoRepeat, VkEscape);
        else
        {
            NativeMethods.UnregisterHotKey(_window.Handle, EscapeId);
            _escape = false;
        }
    }

    private void Release()
    {
        SetSpace(false);
        SetEscape(false);
        _follow.Stop();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey)
            return IntPtr.Zero;
        handled = true;
        var id = wParam.ToInt32();
        // Fora do WndProc: a leitura da seleção é uma chamada COM ao Explorer.
        _window.Dispatcher.InvokeAsync(() =>
        {
            if (id == EscapeId)
                PreviewWindow.CloseFor(this);
            else if (id == SpaceId)
                Toggle();
            Update();
        });
        return IntPtr.Zero;
    }

    private void Toggle()
    {
        // O foco pode ter mudado entre o Espaço e agora.
        if (FocusedList() is not { } list)
            return;
        if (PreviewWindow.IsOpenFor(this))
        {
            PreviewWindow.CloseFor(this);
            return;
        }
        var path = ShellInterop.SelectedPath(list.View, list.Desktop);
        if (path is null)
        {
            Log.Info("Espaço no Explorer sem arquivo selecionado");
            return;
        }
        Log.Info($"Pré-visualização pelo Explorer: {path}");
        _previewing = list;
        NativeMethods.GetWindowRect(list.Root, out var rect);
        PreviewWindow.Toggle(path, this, near: ((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2));
    }

    /// <summary>Com a janela aberta e o foco ainda na mesma lista: as setas mudaram a seleção, a janela acompanha.</summary>
    private void FollowSelection()
    {
        if (!PreviewWindow.IsOpenFor(this))
        {
            Update();
            return;
        }
        if (_list is not { } list || _previewing is not { } previewing || list.View != previewing.View)
            return; // a pessoa clicou na janela da pré-visualização, ou foi para outro programa: fica como está
        PreviewWindow.Follow(ShellInterop.SelectedPath(list.View, list.Desktop), this);
    }

    private void Unhook()
    {
        if (_foregroundHook != IntPtr.Zero)
            UnhookWinEvent(_foregroundHook);
        if (_focusHook != IntPtr.Zero)
            UnhookWinEvent(_focusHook);
        _foregroundHook = _focusHook = IntPtr.Zero;
    }

    public void Dispose()
    {
        Unhook();
        Release();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }

    private static unsafe string ClassOf(IntPtr hwnd)
    {
        var buffer = stackalloc char[64];
        return new string(buffer, 0, NativeMethods.GetClassName(hwnd, buffer, 64));
    }

    private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public NativeMethods.Rect32 CaretRect;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);
}
