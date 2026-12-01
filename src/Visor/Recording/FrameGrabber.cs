using System.ComponentModel;
using System.Runtime.InteropServices;
using Visor.Capture;
using static Visor.Native.NativeMethods;

namespace Visor.Recording;

/// <summary>
/// Copia uma região da tela várias vezes por segundo para a gravação: o mesmo BitBlt das capturas, mas com o DIB
/// criado uma vez só, o ponteiro do mouse desenhado por cima (o BitBlt não pega o ponteiro) e, se a saída for menor
/// que a região (vídeo grande demais para o H.264), reduzida pelo próprio GDI (StretchBlt com HALFTONE). O desenho na
/// tela (<see cref="Ink.ScreenInk.Layers"/>) entra por cima da imagem e por baixo do ponteiro.
/// Criar, usar e descartar na mesma thread.
/// </summary>
internal sealed class FrameGrabber : IDisposable
{
    private readonly PixelRect _area;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _cursor;
    private readonly IntPtr _memoryDc;
    private readonly IntPtr _dib;
    private readonly IntPtr _previous;
    private readonly IntPtr _bits;
    private readonly Dictionary<IntPtr, (int X, int Y)> _hotspots = [];
    private readonly List<InkBitmap> _ink = [];

    /// <param name="width">Largura da saída (a da região, ou menor para reduzir).</param>
    /// <param name="height">Altura da saída.</param>
    public FrameGrabber(PixelRect area, int width, int height, bool cursor)
    {
        _area = area;
        _width = width;
        _height = height;
        _cursor = cursor;
        _memoryDc = CreateCompatibleDC(IntPtr.Zero);
        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = width,
            Height = -height, // de cima para baixo
            Planes = 1,
            BitCount = 32,
        };
        _dib = CreateDIBSection(_memoryDc, header, 0, out _bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero)
        {
            DeleteDC(_memoryDc);
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateDIBSection falhou");
        }
        _previous = SelectObject(_memoryDc, _dib);
        if (Scaled)
        {
            SetStretchBltMode(_memoryDc, HalfTone);
            SetBrushOrgEx(_memoryDc, 0, 0, IntPtr.Zero); // o HALFTONE pede isso depois de ligado
        }
    }

    public int FrameBytes => _width * _height * 4;

    private bool Scaled => _width != _area.Width || _height != _area.Height;

    /// <summary>Copia a região agora para <paramref name="target"/> (BGRA, <see cref="FrameBytes"/> bytes).</summary>
    public void Grab(byte[] target)
    {
        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            // Sem CAPTUREBLT, como na rolagem: com ele o ponteiro pisca a cada cópia, e aqui são 15 a 60 por segundo.
            var copied = Scaled
                ? StretchBlt(_memoryDc, 0, 0, _width, _height, screenDc, _area.X, _area.Y, _area.Width, _area.Height, SrcCopy)
                : BitBlt(_memoryDc, 0, 0, _width, _height, screenDc, _area.X, _area.Y, SrcCopy);
            if (!copied)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "BitBlt falhou");
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
        DrawInk();
        if (_cursor)
            DrawCursor();
        GdiFlush();
        Marshal.Copy(_bits, target, 0, FrameBytes);
    }

    private void DrawCursor()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & CursorShowing) == 0 || info.Cursor == IntPtr.Zero)
            return;
        if (!_hotspots.TryGetValue(info.Cursor, out var hotspot))
        {
            if (!GetIconInfo(info.Cursor, out var icon))
                return;
            // O GetIconInfo cria cópias dos bitmaps do ponteiro; sem apagar, vazam a cada ponteiro novo.
            if (icon.Mask != IntPtr.Zero)
                DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero)
                DeleteObject(icon.Color);
            hotspot = (icon.HotspotX, icon.HotspotY);
            _hotspots[info.Cursor] = hotspot;
        }
        var x = info.Position.X - hotspot.X - _area.X;
        var y = info.Position.Y - hotspot.Y - _area.Y;
        if (!Scaled)
        {
            DrawIconEx(_memoryDc, x, y, info.Cursor, 0, 0, 0, IntPtr.Zero, DiNormal);
            return;
        }
        // Reduzido junto com a imagem: posição e tamanho na escala da saída (o tamanho do ponteiro no monitor).
        var scale = (double)_width / _area.Width;
        var size = (int)Math.Max(8, Math.Round(GetSystemMetrics(SmCxCursor) * scale));
        DrawIconEx(_memoryDc, (int)Math.Round(x * scale), (int)Math.Round(y * scale), info.Cursor, size, size, 0, IntPtr.Zero, DiNormal);
    }

    /// <summary>O desenho na tela por cima do quadro (AlphaBlend do GDI, que também reduz junto com a imagem).</summary>
    private void DrawInk()
    {
        var layers = Ink.ScreenInk.Layers;
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (layer.Bounds.Intersect(_area).IsEmpty)
                continue;
            while (_ink.Count <= i) // uma camada antes desta pode ter ficado de fora da região
                _ink.Add(new InkBitmap());
            var surface = _ink[i];
            if (!surface.Load(layer))
                continue;
            double sx = (double)_width / _area.Width, sy = (double)_height / _area.Height;
            var b = layer.Bounds;
            int left = (int)Math.Round((b.X - _area.X) * sx), top = (int)Math.Round((b.Y - _area.Y) * sy);
            int right = (int)Math.Round((b.Right - _area.X) * sx), bottom = (int)Math.Round((b.Bottom - _area.Y) * sy);
            if (right > left && bottom > top)
                GdiAlphaBlend(_memoryDc, left, top, right - left, bottom - top, surface.Dc, 0, 0, b.Width, b.Height, BlendFunction.PerPixel);
        }
    }

    public void Dispose()
    {
        foreach (var surface in _ink)
            surface.Dispose();
        SelectObject(_memoryDc, _previous);
        DeleteObject(_dib);
        DeleteDC(_memoryDc);
    }
}

/// <summary>Uma camada do desenho num DIB próprio, recopiada só quando a versão muda.</summary>
internal sealed class InkBitmap : IDisposable
{
    private IntPtr _dib;
    private IntPtr _previous;
    private IntPtr _bits;
    private long _version = -1;
    private int _width;
    private int _height;

    public InkBitmap() => Dc = CreateCompatibleDC(IntPtr.Zero);

    public IntPtr Dc { get; }

    /// <summary>False se não deu para criar o DIB (memória do GDI).</summary>
    public bool Load(Ink.InkLayer layer)
    {
        if (layer.Version == _version)
            return _dib != IntPtr.Zero;
        var (width, height) = (layer.Bounds.Width, layer.Bounds.Height);
        if (_dib == IntPtr.Zero || width != _width || height != _height)
        {
            Release();
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
            };
            _dib = CreateDIBSection(Dc, header, 0, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero)
                return false;
            _previous = SelectObject(Dc, _dib);
            (_width, _height) = (width, height);
        }
        GdiFlush();
        Marshal.Copy(layer.Pixels, 0, _bits, width * height * 4);
        _version = layer.Version;
        return true;
    }

    private void Release()
    {
        if (_dib == IntPtr.Zero)
            return;
        SelectObject(Dc, _previous);
        DeleteObject(_dib);
        _dib = IntPtr.Zero;
    }

    public void Dispose()
    {
        Release();
        DeleteDC(Dc);
    }
}
