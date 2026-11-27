using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Infrastructure;

namespace Captura.Preview;

/// <summary>
/// O pouco do Shell do Windows que a pré-visualização usa: a seleção de uma janela do Explorer (ou da área
/// de trabalho) e a miniatura que o Explorer mostra de qualquer arquivo. Tudo COM, sem DLL de fora.
/// </summary>
internal static class ShellInterop
{
    private static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static readonly Guid IidShellItemArray = new("B63EA76D-1F85-456F-A19C-48159EFA858B");
    private static readonly Guid IidShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    private const int SwcDesktop = 8;           // ShellWindowTypeConstants.SWC_DESKTOP
    private const int SwfoNeedDispatch = 1;
    private const uint SvgioSelection = 1;
    private const uint SvgioFlagViewOrder = 0x80000000;
    private const uint SigdnFileSysPath = 0x80058000;

    /// <summary>
    /// O caminho do primeiro item selecionado (na ordem da vista) na lista <paramref name="view"/>
    /// (a janela SHELLDLL_DefView da aba ativa do Explorer ou da área de trabalho). Null sem seleção, ou
    /// quando o item não é um arquivo de verdade (Este Computador, Lixeira, bibliotecas).
    /// </summary>
    public static string? SelectedPath(IntPtr view, bool desktop)
    {
        IShellWindows? windows = null;
        try
        {
            windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(ClsidShellWindows, throwOnError: true)!)!;
            if (desktop)
            {
                object location = 0; // CSIDL_DESKTOP
                object root = null!;
                var browser = windows.FindWindowSW(ref location, ref root, SwcDesktop, out _, SwfoNeedDispatch);
                return browser is null ? null : SelectedIn(browser, view);
            }
            var count = windows.Count;
            for (var i = 0; i < count; i++)
            {
                var browser = windows.Item(i);
                if (browser is null)
                    continue;
                try
                {
                    // Com abas (Windows 11), cada aba é uma janela do ShellWindows, todas com o mesmo HWND:
                    // a certa é a que tem a lista que está com o foco.
                    if (SelectedIn(browser, view, out var found))
                        return found;
                }
                finally
                {
                    Marshal.ReleaseComObject(browser);
                }
            }
            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn($"Não consegui ler a seleção do Explorer: {ex.Message}");
            return null;
        }
        finally
        {
            if (windows is not null)
                Marshal.ReleaseComObject(windows);
        }
    }

    private static string? SelectedIn(object browser, IntPtr view) => SelectedIn(browser, view, out var found) ? found : null;

    /// <returns>True se <paramref name="browser"/> é a janela da lista <paramref name="view"/> (mesmo sem seleção).</returns>
    private static bool SelectedIn(object browser, IntPtr view, out string? path)
    {
        path = null;
        if (browser is not IServiceProvider provider)
            return false;
        var service = SidTopLevelBrowser;
        var iid = IidShellBrowser;
        if (provider.QueryService(ref service, ref iid, out var pointer) < 0 || pointer == IntPtr.Zero)
            return false;
        var shellBrowser = (IShellBrowser)Marshal.GetObjectForIUnknown(pointer);
        Marshal.Release(pointer);
        try
        {
            if (shellBrowser.QueryActiveShellView(out var shellView) < 0 || shellView is null)
                return false;
            try
            {
                if (shellView.GetWindow(out var hwnd) < 0 || hwnd != view)
                    return false;
                path = FirstSelected(shellView as IFolderView);
                return true;
            }
            finally
            {
                Marshal.ReleaseComObject(shellView);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shellBrowser);
        }
    }

    private static string? FirstSelected(IFolderView? folderView)
    {
        if (folderView is null)
            return null;
        var iid = IidShellItemArray;
        if (folderView.Items(SvgioSelection | SvgioFlagViewOrder, ref iid, out var pointer) < 0 || pointer == IntPtr.Zero)
            return null; // nada selecionado
        var items = (IShellItemArray)Marshal.GetObjectForIUnknown(pointer);
        Marshal.Release(pointer);
        try
        {
            if (items.GetCount(out var count) < 0 || count == 0 || items.GetItemAt(0, out var item) < 0 || item is null)
                return null;
            try
            {
                return PathOf(item);
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    private static string? PathOf(IShellItem item)
    {
        if (item.GetDisplayName(SigdnFileSysPath, out var text) < 0 || text == IntPtr.Zero)
            return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    /// <summary>
    /// A miniatura do Explorer (a foto, a 1ª página, o quadro do vídeo) ou, sem ela, o ícone grande do tipo.
    /// Precisa de uma thread STA. Null se o Windows não tiver nenhuma das duas.
    /// </summary>
    public static BitmapSource? Thumbnail(string path, int size)
    {
        var iid = IidShellItemImageFactory;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var pointer) < 0 || pointer == IntPtr.Zero)
            return null;
        var factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(pointer);
        Marshal.Release(pointer);
        try
        {
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, 0, out var bitmap) < 0 || bitmap == IntPtr.Zero)
                return null;
            try
            {
                return FromHBitmap(bitmap);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// HBITMAP de 32 bits com alfa (o do Shell) para um bitmap do WPF. O CreateBitmapSourceFromHBitmap perde o
    /// alfa: os ícones ficavam com fundo preto.
    /// </summary>
    private static unsafe BitmapSource? FromHBitmap(IntPtr bitmap)
    {
        BitmapInfo info = default;
        if (GetObject(bitmap, sizeof(BitmapInfo), &info) == 0 || info.Width <= 0 || info.Height == 0)
            return null;
        int width = info.Width, height = Math.Abs(info.Height);
        var header = new BitmapInfoHeader
        {
            Size = sizeof(BitmapInfoHeader),
            Width = width,
            Height = -height, // de cima para baixo
            Planes = 1,
            BitCount = 32,
        };
        var pixels = new byte[width * height * 4];
        var dc = GetDC(IntPtr.Zero);
        try
        {
            fixed (byte* bits = pixels)
            {
                if (GetDIBits(dc, bitmap, 0, (uint)height, bits, &header, 0) == 0)
                    return null;
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
        // Bitmaps sem alfa (miniaturas de foto) vêm com o 4º byte zerado: aí todos são opacos.
        var anyAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                anyAlpha = true;
                break;
            }
        }
        var result = BitmapSource.Create(width, height, 96, 96, anyAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, width * 4);
        result.Freeze();
        return result;
    }

    /// <summary>O nome do tipo que o Explorer mostra ("Documento do Microsoft Word", "Arquivo ZIP").</summary>
    public static string? TypeName(string path)
    {
        var info = default(FileInfoW);
        // SHGFI_USEFILEATTRIBUTES: só pela extensão, sem abrir o arquivo.
        if (SHGetFileInfo(path, 0x80, ref info, (uint)Marshal.SizeOf<FileInfoW>(), 0x400 | 0x10) == IntPtr.Zero)
            return null;
        return string.IsNullOrWhiteSpace(info.TypeName) ? null : info.TypeName;
    }

    // Interop

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoW
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfoW info, uint size, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
        public uint Colors; // um RGBQUAD de folga (BITMAPINFO)
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, out IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern unsafe int GetObject(IntPtr handle, int size, void* buffer);

    [DllImport("gdi32.dll")]
    private static extern unsafe int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, void* bits, BitmapInfoHeader* info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }

        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? Item([MarshalAs(UnmanagedType.Struct)] object index);

        [return: MarshalAs(UnmanagedType.IUnknown)]
        object NewEnum();

        // Register, RegisterPending, Revoke, OnNavigate, OnActivated: não usados, só ocupam o lugar na tabela.
        void Register();

        void RegisterPending();

        void Revoke();

        void OnNavigate();

        void OnActivated();

        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object location, [MarshalAs(UnmanagedType.Struct)] ref object root,
            int windowClass, out int hwnd, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid service, ref Guid riid, out IntPtr result);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(int enter);
        [PreserveSig] int InsertMenusSB();
        [PreserveSig] int SetMenuSB();
        [PreserveSig] int RemoveMenusSB();
        [PreserveSig] int SetStatusTextSB();
        [PreserveSig] int EnableModelessSB();
        [PreserveSig] int TranslateAcceleratorSB();
        [PreserveSig] int BrowseObject();
        [PreserveSig] int GetViewStateStream();
        [PreserveSig] int GetControlWindow();
        [PreserveSig] int SendControlMsg();
        [PreserveSig] int QueryActiveShellView(out IShellView? view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        [PreserveSig] int GetFolder(ref Guid riid, out IntPtr folder);
        [PreserveSig] int Item(int index, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        [PreserveSig] int Items(uint flags, ref Guid riid, out IntPtr items);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler();
        [PreserveSig] int GetPropertyStore();
        [PreserveSig] int GetPropertyDescriptionList();
        [PreserveSig] int GetAttributes();
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, out IShellItem? item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler();
        [PreserveSig] int GetParent();
        [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }
}
