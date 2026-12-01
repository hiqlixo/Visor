using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Ink;
using Visor.Recording;
using Visor.Settings;
using Visor.Tray;

namespace Visor.Tests;

/// <summary>
/// Desenho ao vivo na tela segurando Alt (seção 30 do CLAUDE.md). Nada aparece na tela: o desenho é dirigido sem
/// janelas (<c>new ScreenInk(live: false)</c>, o Alt vem do SetHeld) e a janela de verdade é criada sem ser mostrada.
/// Na mesma coleção da gravação: as camadas do desenho (<see cref="ScreenInk.Layers"/>) são lidas pelo FrameGrabber.
/// </summary>
[Collection(WindowTests.Name)]
public class ScreenInkTests
{
    private static readonly Color Red = EditorPalette.Swatches[0];

    [Fact]
    public void OnlyTheLeftAltWithoutCtrlOrWinDraws()
    {
        Assert.True(ScreenInk.IsDrawChord(leftAlt: true, ctrl: false, win: false));
        Assert.False(ScreenInk.IsDrawChord(leftAlt: false, ctrl: false, win: false));
        Assert.False(ScreenInk.IsDrawChord(leftAlt: true, ctrl: true, win: false)); // AltGr do ABNT2 (Ctrl+Alt)
        Assert.False(ScreenInk.IsDrawChord(leftAlt: true, ctrl: false, win: true));
    }

    [Fact]
    public void TheStrokeNeedsTheAltAndStaysAfterIt() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Enabled = true, Level = 2 };
        Assert.False(ink.PointerDown(null, new Point(100, 100), 1));
        Assert.Empty(ink.Strokes);

        ink.SetHeld(true);
        Assert.True(ink.Armed);
        Assert.True(ink.PointerDown(null, new Point(100, 100), 1.5));
        for (var x = 102; x <= 200; x += 2)
            ink.PointerMove(new Point(x, 100 + (x - 100) / 2.0));
        ink.SetHeld(false); // soltou o Alt no meio: o risco continua até soltar o botão
        Assert.True(ink.Armed);
        ink.PointerUp();
        Assert.False(ink.Armed);

        var stroke = Assert.Single(ink.Strokes);
        Assert.Equal(Red, stroke.Color);
        Assert.Equal(EditorPalette.Stroke[2] * 1.5, stroke.Thickness, 6); // em DIPs do monitor
        Assert.Equal(new Point(100, 100), stroke.Points[0]);
        Assert.Equal(new Point(200, 150), stroke.Points[^1]); // vai até onde o mouse parou, com qualquer suavização
        Assert.InRange(stroke.Points.Length, 2, 10); // simplificado

        // Desfazer, apagar tudo e desligar.
        ink.SetHeld(true);
        ink.Undo();
        Assert.Empty(ink.Strokes);
        Draw(ink, 10, 10, 60, 10);
        Draw(ink, 10, 20, 60, 20);
        Assert.Equal(2, ink.Strokes.Count);
        ink.SetHeld(false);
        ink.Clear();
        Assert.Empty(ink.Strokes);
        Draw(ink, 10, 10, 60, 10, release: true);
        ink.Enabled = false;
        Assert.Empty(ink.Strokes);
        Assert.False(ink.Armed);
        ink.SetHeld(true);
        Assert.False(ink.Armed); // desligado, o Alt é só o Alt
    });

    [Fact]
    public void TheRecordingGetsTheDrawingAsALayer() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Enabled = true, Level = 2 };
        Draw(ink, 20, 30, 120, 30, release: true);
        Assert.Empty(ScreenInk.Layers); // fora da gravação, nada

        ink.BeginCapture();
        try
        {
            var layer = Assert.Single(ScreenInk.Layers);
            var screen = Displays.VirtualScreen();
            Assert.True(layer.Bounds.Contains(20, 30) && layer.Bounds.Contains(119, 30), layer.Bounds.ToString());
            Assert.True(layer.Bounds.Width < 140 && layer.Bounds.Height < 30, layer.Bounds.ToString()); // só em volta do risco
            Assert.Equal(screen.Intersect(layer.Bounds), layer.Bounds);
            var (b, g, r, a) = Pixel(layer, 70, 30);
            Assert.Equal((Red.B, Red.G, Red.R, (byte)255), (b, g, r, a));
            Assert.Equal(0, Pixel(layer, 70, layer.Bounds.Y).A); // fora do risco, transparente

            Draw(ink, 20, 60, 120, 60, release: true);
            var both = Assert.Single(ScreenInk.Layers);
            Assert.True(both.Version > layer.Version);
            Assert.True(both.Bounds.Contains(70, 60));
            ink.Clear();
            Assert.Empty(ScreenInk.Layers);
        }
        finally
        {
            ink.EndCapture();
        }
        Draw(ink, 20, 30, 120, 30, release: true);
        Assert.Empty(ScreenInk.Layers);
    });

    [Fact]
    public void TheFrameGrabberDrawsTheInkOverTheScreen() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Enabled = true, Level = 2 };
        ink.BeginCapture();
        try
        {
            ink.SetHeld(true);
            Assert.True(ink.PointerDown(null, new Point(2, 24), 2)); // 16 px de espessura
            ink.PointerMove(new Point(62, 24));
            ink.PointerUp();
            Assert.Single(ScreenInk.Layers);

            using var grabber = new FrameGrabber(new PixelRect(0, 0, 64, 48), 64, 48, cursor: false);
            var buffer = new byte[grabber.FrameBytes];
            grabber.Grab(buffer);
            Assert.Equal((Red.B, Red.G, Red.R), Bgr(buffer, 64, 32, 24));
            grabber.Grab(buffer); // a camada já carregada
            Assert.Equal((Red.B, Red.G, Red.R), Bgr(buffer, 64, 32, 24));

            // Reduzido pelo GDI (vídeo grande demais para o H.264): o desenho acompanha.
            using var smaller = new FrameGrabber(new PixelRect(0, 0, 128, 96), 64, 48, cursor: false);
            smaller.Grab(buffer);
            Assert.Equal((Red.B, Red.G, Red.R), Bgr(buffer, 64, 16, 12));

            // Os riscos prontos fora da região e um em andamento dentro dela: a 2ª camada sozinha também entra.
            ink.Clear();
            Draw(ink, 300, 300, 400, 300);
            Assert.True(ink.PointerDown(null, new Point(2, 24), 2));
            ink.PointerMove(new Point(62, 24));
            ink.PointerMove(new Point(62, 24));
            ink.PointerMove(new Point(62, 24));
            var limit = DateTime.UtcNow.AddSeconds(5);
            while (ScreenInk.Layers.Count < 2 && DateTime.UtcNow < limit)
            {
                Thread.Sleep(10);
                EditorWindowTests.Pump(); // o em andamento vai para a gravação a cada 33 ms
            }
            Assert.Equal(2, ScreenInk.Layers.Count);
            using var other = new FrameGrabber(new PixelRect(0, 0, 64, 48), 64, 48, cursor: false);
            other.Grab(buffer);
            Assert.Equal((Red.B, Red.G, Red.R), Bgr(buffer, 64, 32, 24));
            ink.PointerUp();
        }
        finally
        {
            ink.EndCapture();
        }
    });

    [Fact]
    public void TheWindowDrawsInPixelsOfItsMonitor() => Sta.Run(() =>
    {
        // Monitor a 200% em (1000, 500): o pixel (1100, 600) da tela é o DIP (50, 50) da janela.
        var surface = new InkSurface();
        surface.SetTransform(InkWindow.LocalTransform(new PixelRect(1000, 500, 400, 200), 2));
        surface.Add(new FreehandAnnotation([new Point(1100, 600), new Point(1300, 600)], Red, 10));
        Assert.Equal(1, surface.Count);
        var image = Render(surface, 200, 100);
        Assert.Equal(Red.R, ColorAt(image, 75, 50).R);
        Assert.Equal(255, ColorAt(image, 75, 50).A);
        Assert.Equal(0, ColorAt(image, 75, 40).A); // 10 px de espessura = 5 DIPs: 2,5 para cada lado
        Assert.Equal(0, ColorAt(image, 30, 50).A);

        surface.ShowLive(new FreehandAnnotation([new Point(1100, 700), new Point(1300, 700)], Red, 10));
        Assert.True(ColorAt(Render(surface, 200, 100), 75, 99).A > 0); // o em andamento, por cima
        surface.ShowLive(null);
        surface.RemoveLast();
        Assert.Equal(0, surface.Count);
        Assert.Equal(0, ColorAt(Render(surface, 200, 100), 75, 50).A);
        surface.Add(new FreehandAnnotation([new Point(1100, 600), new Point(1300, 600)], Red, 10));
        surface.Clear();
        Assert.Equal(0, surface.Count);

        // A janela de verdade, criada sem aparecer: os cliques só deixam de passar com o Alt.
        using var ink = new ScreenInk(live: false);
        var window = new InkWindow(ink, new MonitorInfo(new PixelRect(-20000, -20000, 400, 300), new PixelRect(-20000, -20000, 400, 300), false, 1));
        try
        {
            window.Prepare(excluded: false);
            Assert.True(window.ClickThrough);
            window.SetArmed(true);
            Assert.False(window.ClickThrough);
            window.SetArmed(false);
            Assert.True(window.ClickThrough);
            window.SetExcluded(true);
            window.SetExcluded(false);
            Assert.False(window.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void SettingsMenuAndDefaults()
    {
        var settings = new AppSettings();
        Assert.False(settings.LiveDraw); // a leitura do Alt fica desligada de fábrica (antivírus, seção 27)
        Assert.Equal((0, 1), (settings.LiveDrawColor, settings.LiveDrawSize));
        Assert.Equal(["Ctrl+Shift+0"], settings.Hotkeys["drawClear"]);
        Assert.Empty(settings.Hotkeys["drawToggle"]);
        var fixedUp = AppSettings.Parse("""{ "liveDrawColor": 9, "liveDrawSize": -3 }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal((5, 0), (fixedUp.LiveDrawColor, fixedUp.LiveDrawSize));
        Assert.Contains(MenuCommands.Tools, c => c.Command == "drawToggle" && !c.Capture);
        Assert.Contains(MenuCommands.Tools, c => c.Command == "drawClear" && !c.Capture);
        Assert.Equal("Desligar o desenho na tela", MenuCommands.DrawLabel(true));
        Assert.Equal("Desenhar na tela (Alt)", MenuCommands.DrawLabel(false));
    }

    /// <summary>Um risco reto com o Alt seguro; com <paramref name="release"/>, solta o Alt depois.</summary>
    private static void Draw(ScreenInk ink, double x1, double y1, double x2, double y2, bool release = false)
    {
        ink.SetHeld(true);
        Assert.True(ink.PointerDown(null, new Point(x1, y1), 1));
        for (var t = 0.1; t <= 1.0001; t += 0.1)
            ink.PointerMove(new Point(x1 + (x2 - x1) * t, y1 + (y2 - y1) * t));
        ink.PointerUp();
        if (release)
            ink.SetHeld(false);
    }

    private static (byte B, byte G, byte R, byte A) Pixel(InkLayer layer, int x, int y)
    {
        var i = ((y - layer.Bounds.Y) * layer.Bounds.Width + (x - layer.Bounds.X)) * 4;
        return (layer.Pixels[i], layer.Pixels[i + 1], layer.Pixels[i + 2], layer.Pixels[i + 3]);
    }

    private static (byte B, byte G, byte R) Bgr(byte[] pixels, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (pixels[i], pixels[i + 1], pixels[i + 2]);
    }

    private static BitmapSource Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static Color ColorAt(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }
}
