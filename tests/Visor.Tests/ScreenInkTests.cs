using System.IO;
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
/// Desenho ao vivo na tela (seções 30 e 31 do CLAUDE.md). Nada aparece na tela: o desenho é dirigido sem janelas
/// (<c>new ScreenInk(live: false)</c>, as teclas do modo vêm do Press e a roda do Resize) e a janela de verdade é criada
/// sem ser mostrada.
/// Na mesma coleção da gravação: as camadas do desenho (<see cref="ScreenInk.Layers"/>) são lidas pelo FrameGrabber.
/// </summary>
[Collection(WindowTests.Name)]
public class ScreenInkTests
{
    private static readonly Color Red = EditorPalette.Swatches[0];

    [Fact]
    public void TheShortcutTurnsTheModeOnAndTheDrawingStaysAfterIt() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Size = 3 };
        Assert.False(ink.PointerDown(new Point(100, 100), 1)); // fora do modo, os cliques são dos programas
        Assert.Empty(ink.Strokes);

        var changes = new List<bool>();
        ink.ActiveChanged += changes.Add;
        Assert.True(ink.Toggle());
        Assert.True(ink.Active);
        Assert.True(ink.PointerDown(new Point(100, 100), 1.5));
        for (var x = 102; x <= 200; x += 2)
            ink.PointerMove(new Point(x, 100 + (x - 100) / 2.0));
        ink.PointerUp();
        Assert.True(ink.Active); // o modo fica até o atalho de novo

        var stroke = Assert.Single(ink.Strokes);
        Assert.Equal(Red, stroke.Color);
        Assert.Equal(ScreenInk.Widths[3] * 1.5, stroke.Thickness, 6); // em DIPs do monitor
        Assert.Equal(new Point(100, 100), stroke.Points[0]);
        Assert.Equal(new Point(200, 150), stroke.Points[^1]); // vai até onde o mouse parou, com qualquer suavização
        Assert.InRange(stroke.Points.Length, 2, 10); // simplificado

        // Desligar no meio de um risco termina o risco; o desenho fica na tela.
        Assert.True(ink.PointerDown(new Point(10, 10), 1));
        ink.PointerMove(new Point(60, 10));
        Assert.True(ink.Toggle());
        Assert.False(ink.Active);
        Assert.False(ink.Drawing);
        Assert.Equal(2, ink.Strokes.Count);
        Assert.Equal([true, false], changes);

        // Fora do modo, as teclas não fazem nada.
        ink.Press(InkKey.Escape, 0);
        ink.Press(InkKey.Undo, 0);
        Assert.Equal(2, ink.Strokes.Count);
    });

    [Fact]
    public void EscClearsCtrlZUndoesNumbersAndTheWheelChangeThePen() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false);
        var styleChanges = 0;
        ink.StyleChanged += () => styleChanges++;
        ink.SetActive(true);
        Draw(ink, 10, 10, 60, 10);
        Draw(ink, 10, 20, 60, 20);
        ink.Press(InkKey.Undo, 0); // Ctrl+Z
        Assert.Equal(new Point(10, 10), Assert.Single(ink.Strokes).Points[0]);
        ink.Press(InkKey.Undo, 0);
        ink.Press(InkKey.Undo, 0); // sem nada, não faz nada
        Assert.Empty(ink.Strokes);

        // 1 a 6: as cores do editor, na ordem.
        ink.Press(InkKey.Color, 3);
        Assert.Equal(EditorPalette.Swatches[3], ink.Color);
        Draw(ink, 10, 10, 60, 10);
        Assert.Equal(EditorPalette.Swatches[3], ink.Strokes[^1].Color);
        ink.Press(InkKey.Color, 3); // a mesma: nada muda
        Assert.Equal(1, styleChanges);

        // A roda: um passo da lista por vez, parando nas pontas.
        Assert.Equal(ScreenInk.DefaultSize, ink.Size);
        ink.Resize(1);
        Assert.Equal(ScreenInk.DefaultSize + 1, ink.Size);
        for (var i = 0; i < 20; i++)
            ink.Resize(-1);
        Assert.Equal(0, ink.Size);
        Assert.Equal(1 + 1 + ScreenInk.DefaultSize + 1, styleChanges); // os passos que mudaram algo
        Draw(ink, 10, 30, 60, 30);
        Assert.Equal(ScreenInk.Widths[0], ink.Strokes[^1].Thickness, 6);

        // Esc apaga tudo e continua no modo; de novo, sem nada, sai do modo.
        ink.Press(InkKey.Escape, 0);
        Assert.Empty(ink.Strokes);
        Assert.True(ink.Active);
        ink.Press(InkKey.Escape, 0);
        Assert.False(ink.Active);
        ink.Resize(1); // fora do modo, a roda não muda nada
        Assert.Equal(0, ink.Size);
    });

    [Fact]
    public void TheLaserStrokeFadesAndGoesAway() => Sta.Run(() =>
    {
        long now = 1_000_000;
        using var ink = new ScreenInk(live: false) { Clock = () => now };
        ink.SetActive(true);
        Draw(ink, 10, 10, 60, 10); // sem a opção, fica
        now += 60_000;
        ink.FadeTick();
        Assert.Single(ink.Strokes);

        ink.FadeSeconds = 3;
        Assert.Empty(ink.Strokes); // o que já passou do prazo some ao ligar
        Draw(ink, 10, 10, 60, 10);
        now += 1000;
        Draw(ink, 10, 20, 60, 20);
        now += 2000; // o 1º chegou aos 3 s
        ink.FadeTick();
        Assert.Equal([1.0, 1.0], ink.Opacities);
        now += ScreenInk.FadeOutMs / 2;
        ink.FadeTick();
        Assert.Equal(0.5, ink.Opacities[0], 3);
        Assert.Equal(1, ink.Opacities[1]);

        ink.BeginCapture();
        try
        {
            // Na gravação, o que está sumindo vai meio transparente.
            var layer = Assert.Single(ScreenInk.Layers);
            Assert.InRange(Pixel(layer, 35, 10).A, 100, 150);
            Assert.Equal(255, Pixel(layer, 35, 20).A);
            now += ScreenInk.FadeOutMs / 2;
            ink.FadeTick();
            Assert.Equal(new Point(10, 20), Assert.Single(ink.Strokes).Points[0]);
            Assert.Equal(255, Pixel(Assert.Single(ScreenInk.Layers), 35, 20).A);

            // Desligar a opção no meio: o que estava sumindo volta inteiro e fica.
            now += 500 + ScreenInk.FadeOutMs / 4; // o 2º, com 2,5 s até aqui, passa a 3,125 s
            ink.FadeTick();
            Assert.Equal(0.75, ink.Opacities[0], 3);
            ink.FadeSeconds = 0;
            Assert.Equal([1.0], ink.Opacities);
            now += 60_000;
            ink.FadeTick();
            Assert.Single(ink.Strokes);
        }
        finally
        {
            ink.EndCapture();
        }
    });

    [Fact]
    public void TheRecordingGetsTheDrawingAsALayer() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Size = 3 };
        Draw(ink, 20, 30, 120, 30);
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

            Draw(ink, 20, 60, 120, 60);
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
        Draw(ink, 20, 30, 120, 30);
        Assert.Empty(ScreenInk.Layers);
    });

    [Fact]
    public void TheFrameGrabberDrawsTheInkOverTheScreen() => Sta.Run(() =>
    {
        using var ink = new ScreenInk(live: false) { Size = 3 };
        ink.BeginCapture();
        try
        {
            ink.SetActive(true);
            Assert.True(ink.PointerDown(new Point(2, 24), 2)); // 16 px de espessura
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
            Assert.True(ink.PointerDown(new Point(2, 24), 2));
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
        surface.SetOpacity(0, 0.5); // a caneta laser sumindo
        Assert.InRange(ColorAt(Render(surface, 200, 100), 75, 50).A, 120, 135);
        surface.RemoveAt(0);
        Assert.Equal(0, surface.Count);
        Assert.Equal(0, ColorAt(Render(surface, 200, 100), 75, 50).A);
        surface.Add(new FreehandAnnotation([new Point(1100, 600), new Point(1300, 600)], Red, 10));
        surface.Clear();
        Assert.Equal(0, surface.Count);

        // A janela de verdade, criada sem aparecer: os cliques só deixam de passar no modo de desenho.
        using var ink = new ScreenInk(live: false);
        var window = new InkWindow(ink, new MonitorInfo(new PixelRect(-20000, -20000, 400, 300), new PixelRect(-20000, -20000, 400, 300), false, 1));
        try
        {
            window.Prepare(excluded: false);
            Assert.True(window.ClickThrough);
            window.SetPen(Red, ScreenInk.Widths[3]);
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
        Assert.Equal((0, ScreenInk.DefaultSize, 0), (settings.LiveDrawColor, settings.LiveDrawSize, settings.LiveDrawFade));
        Assert.Equal(5, ScreenInk.Widths[ScreenInk.DefaultSize]); // a média da caneta do editor
        Assert.Equal(["Ctrl+Shift+0"], settings.Hotkeys["drawToggle"]);
        Assert.Empty(settings.Hotkeys["drawClear"]); // no modo, o Esc apaga
        var fixedUp = AppSettings.Parse("""{ "liveDrawColor": 9, "liveDrawSize": -3, "liveDrawFade": 99 }""", out var rewrite);
        Assert.True(rewrite);
        Assert.Equal((5, 0, 60), (fixedUp.LiveDrawColor, fixedUp.LiveDrawSize, fixedUp.LiveDrawFade));
        Assert.Contains(MenuCommands.Tools, c => c.Command == "drawToggle" && !c.Capture && c.Label == "Desenhar na tela");
        Assert.Contains(MenuCommands.Tools, c => c.Command == "drawClear" && !c.Capture);

        // O arquivo da 2.2.0 (segurar Alt): o Ctrl+Shift+0 do apagar passa a ligar o modo, e a espessura acompanha.
        var old = AppSettings.Parse("""{ "liveDraw": true, "liveDrawSize": 1, "hotkeys": { "drawToggle": [], "drawClear": ["Ctrl+Shift+0"] } }""", out var again);
        Assert.True(again);
        Assert.Equal(["Ctrl+Shift+0"], old.Hotkeys["drawToggle"]);
        Assert.Empty(old.Hotkeys["drawClear"]);
        Assert.Equal(5, ScreenInk.Widths[old.LiveDrawSize]);
        Assert.DoesNotContain("liveDraw\"", old.ToJson());
        // Atalhos que a pessoa trocou ficam como estão.
        var mine = AppSettings.Parse("""{ "liveDraw": false, "hotkeys": { "drawToggle": ["Ctrl+Alt+D"], "drawClear": ["Ctrl+Shift+0"] } }""", out _);
        Assert.Equal(["Ctrl+Alt+D"], mine.Hotkeys["drawToggle"]);
        Assert.Equal(["Ctrl+Shift+0"], mine.Hotkeys["drawClear"]);
    }

    [Fact]
    public void ThePointerIsADotOfThePenColorAndSize() => Sta.Run(() =>
    {
        var pixels = InkCursor.Pixels(Red, 16, out var size);
        Assert.True(size % 2 == 1 && size >= 16 + 3, $"{size}");
        var hot = size / 2; // o ponto do mouse: o meio do ponto
        Assert.Equal((Red.B, Red.G, Red.R, (byte)255), At(pixels, size, hot, hot));
        Assert.Equal((Red.B, Red.G, Red.R, (byte)255), At(pixels, size, hot + 6, hot));
        Assert.Equal((255, 255, 255, 255), At(pixels, size, hot + 9, hot)); // o anel branco em volta do vermelho
        Assert.Equal(0, At(pixels, size, 0, 0).A);
        var white = InkCursor.Pixels(EditorPalette.Swatches[5], 16, out _);
        Assert.True(At(white, size, hot + 9, hot).R < 80); // na caneta branca, o anel é escuro
        InkCursor.Pixels(Red, 2, out var small);
        Assert.Equal(15, small); // nunca menor que 15 × 15
        Assert.NotEqual(System.Windows.Input.Cursors.Pen, InkCursor.For(Red, 16)); // o .cur carrega no WPF

        static (byte B, byte G, byte R, byte A) At(byte[] p, int side, int x, int y)
        {
            var i = (y * side + x) * 4;
            return (p[i], p[i + 1], p[i + 2], p[i + 3]);
        }
    });

    /// <summary>Um risco reto no modo de desenho (liga o modo se precisar).</summary>
    private static void Draw(ScreenInk ink, double x1, double y1, double x2, double y2)
    {
        ink.SetActive(true);
        Assert.True(ink.PointerDown(new Point(x1, y1), 1));
        for (var t = 0.1; t <= 1.0001; t += 0.1)
            ink.PointerMove(new Point(x1 + (x2 - x1) * t, y1 + (y2 - y1) * t));
        ink.PointerUp();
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
