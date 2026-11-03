using static Captura.Native.NativeMethods;

namespace Captura.Native;

/// <summary>Ajustes de janela que o WPF não expõe.</summary>
internal static class NativeWindow
{
    // Para testes visuais: CAPTURA_DEBUG_SHOW_IN_CAPTURE=1 deixa a miniatura aparecer nos prints.
    private static readonly bool ShowInCaptures = Environment.GetEnvironmentVariable("CAPTURA_DEBUG_SHOW_IN_CAPTURE") == "1";

    /// <summary>
    /// Janela flutuante: não rouba o foco, não aparece no Alt+Tab e fica fora de qualquer
    /// captura de tela, inclusive das do próprio Captura.
    /// </summary>
    public static void MakeFloating(IntPtr hwnd, bool clickThrough = false)
    {
        var style = GetWindowLongPtr(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow;
        if (clickThrough)
            style |= WsExTransparent;
        SetWindowLongPtr(hwnd, GwlExStyle, style);
        if (!ShowInCaptures)
            SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture);
    }

    /// <summary>Move a janela para uma posição em pixels físicos.</summary>
    public static void MoveTo(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);

    /// <summary>Posição e tamanho em pixels físicos.</summary>
    public static void SetBounds(IntPtr hwnd, Capture.PixelRect bounds) =>
        SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SwpNoZOrder | SwpNoActivate);
}
