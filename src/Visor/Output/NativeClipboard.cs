using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Visor.Native.NativeMethods;

namespace Visor.Output;

/// <summary>
/// Área de transferência pela API do Windows. O DataObject do WPF descarta formatos
/// personalizados como "PNG" ao persistir os dados e acrescenta formatos que só apps
/// .NET entendem.
/// </summary>
internal static class NativeClipboard
{
    private const uint CfDib = 8;
    private const uint GmemMoveable = 0x2;
    private const uint CfHdrop = 15;
    private static readonly uint CfPng = RegisterClipboardFormat("PNG");
    private static readonly uint CfPreferredDropEffect = RegisterClipboardFormat("Preferred DropEffect");
    private static HwndSource? _owner;

    /// <summary>
    /// Precisa rodar na thread da interface. Grava CF_DIB em 24 bits (o Windows gera
    /// CF_BITMAP e CF_DIBV5 a partir dele; sem canal alfa, nenhum app mostra o print
    /// transparente) e "PNG" para quem prefere o arquivo original (Chrome, Discord).
    /// </summary>
    public static void SetImage(BitmapSource bitmap, byte[] png)
    {
        // Sem uma janela dona, o Windows recusa o SetClipboardData depois do EmptyClipboard.
        _owner ??= new HwndSource(new HwndSourceParameters("VisorClipboard") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });

        IntPtr dib = IntPtr.Zero, pngData = IntPtr.Zero;
        var opened = false;
        try
        {
            dib = ToGlobal(BuildDib(bitmap));
            pngData = ToGlobal(png);
            Open(_owner.Handle);
            opened = true;
            EmptyClipboard();
            // Quando SetClipboardData dá certo, a memória passa a ser do Windows.
            if (SetClipboardData(CfDib, dib) != IntPtr.Zero)
                dib = IntPtr.Zero;
            else
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Falha ao copiar a imagem");
            if (SetClipboardData(CfPng, pngData) != IntPtr.Zero)
                pngData = IntPtr.Zero;
        }
        finally
        {
            // Também quando a área de transferência estava ocupada: a memória já tinha sido reservada.
            if (opened)
                CloseClipboard();
            if (dib != IntPtr.Zero)
                GlobalFree(dib);
            if (pngData != IntPtr.Zero)
                GlobalFree(pngData);
        }
    }

    /// <summary>
    /// Copia arquivos (CF_HDROP, como o Ctrl+C do Explorer), com "copiar" como efeito preferido: colar no Explorer
    /// copia em vez de mover, e o WhatsApp, o Discord e o e-mail recebem o arquivo (o GIF continua animado).
    /// </summary>
    public static void SetFiles(IReadOnlyList<string> paths)
    {
        _owner ??= new HwndSource(new HwndSourceParameters("VisorClipboard") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });

        // DROPFILES (20 bytes: deslocamento da lista, ponto, fNC, fWide) + caminhos em UTF-16 terminados em nulo + um nulo no fim.
        const int headerSize = 20;
        var list = string.Concat(paths.Select(p => p + '\0')) + '\0';
        var drop = new byte[headerSize + list.Length * 2];
        BinaryPrimitives.WriteInt32LittleEndian(drop, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(drop.AsSpan(16), 1); // Unicode
        System.Text.Encoding.Unicode.GetBytes(list, drop.AsSpan(headerSize));
        var effect = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(effect, 1); // DROPEFFECT_COPY

        IntPtr files = IntPtr.Zero, preferred = IntPtr.Zero;
        var opened = false;
        try
        {
            files = ToGlobal(drop);
            preferred = ToGlobal(effect);
            Open(_owner.Handle);
            opened = true;
            EmptyClipboard();
            if (SetClipboardData(CfHdrop, files) != IntPtr.Zero)
                files = IntPtr.Zero;
            else
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Falha ao copiar o arquivo");
            if (SetClipboardData(CfPreferredDropEffect, preferred) != IntPtr.Zero)
                preferred = IntPtr.Zero;
        }
        finally
        {
            if (opened)
                CloseClipboard();
            if (files != IntPtr.Zero)
                GlobalFree(files);
            if (preferred != IntPtr.Zero)
                GlobalFree(preferred);
        }
    }

    private static void Open(IntPtr owner)
    {
        // Outro programa pode estar segurando a área de transferência por alguns milissegundos.
        for (var attempt = 1; !OpenClipboard(owner); attempt++)
        {
            if (attempt == 10)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "A área de transferência está ocupada por outro programa");
            Thread.Sleep(30);
        }
    }

    /// <summary>BITMAPINFOHEADER + pixels BGR de baixo para cima, linhas alinhadas em 4 bytes.</summary>
    private static byte[] BuildDib(BitmapSource bitmap)
    {
        var source = bitmap.Format == PixelFormats.Bgr24 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var stride = (width * 3 + 3) & ~3;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);

        const int headerSize = 40;
        var dib = new byte[headerSize + pixels.Length];
        var header = dib.AsSpan(0, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[0..], headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], height); // positivo = de baixo para cima
        BinaryPrimitives.WriteInt16LittleEndian(header[12..], 1);     // planos
        BinaryPrimitives.WriteInt16LittleEndian(header[14..], 24);    // bits por pixel
        BinaryPrimitives.WriteInt32LittleEndian(header[20..], pixels.Length);
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(pixels, y * stride, dib, headerSize + (height - 1 - y) * stride, stride);
        return dib;
    }

    private static IntPtr ToGlobal(byte[] data)
    {
        var handle = GlobalAlloc(GmemMoveable, (nuint)data.Length);
        if (handle == IntPtr.Zero)
            throw new OutOfMemoryException("GlobalAlloc falhou");
        Marshal.Copy(data, 0, GlobalLock(handle), data.Length);
        GlobalUnlock(handle);
        return handle;
    }
}
