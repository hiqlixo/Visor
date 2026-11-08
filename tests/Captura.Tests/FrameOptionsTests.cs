using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>Moldura com fundos, margem, cantos, sombra desfocada e proporção fixa.</summary>
[Collection(WindowTests.Name)]
public class FrameOptionsTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Captura-testes");

    [Fact]
    public void SquareFrameWithWhiteBackgroundAndStrongShadow()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorWindowTests.SampleImage(), null); // 1200×700
            document.SetFrame(new FrameStyle(Background: 8, Margin: 2, Corners: 2, Shadow: 2, Ratio: 1));
            var (width, height) = document.OutputSize;
            Assert.Equal(width, height);                       // 1:1
            var (x, y) = document.FrameInset;
            Assert.Equal(120, x);                              // margem grande: 10% de 1200
            Assert.Equal((height - 700) / 2, y);               // o que falta para ficar quadrada, metade em cima e metade embaixo

            var image = EditorRenderer.Render(document);
            Assert.Equal(Colors.White, Pixel(image, 3, 3));
            var shadow = Pixel(image, x + 600, y + 700 + 12);  // logo abaixo da imagem
            Assert.True(shadow.R < 225, $"a sombra deveria escurecer o fundo: {shadow}");
            Assert.Equal(Colors.White, Pixel(image, x + 600, height - 3)); // longe dela, branco
            Assert.Equal(Pixel(EditorWindowTests.SampleImage(), 600, 350), Pixel(image, x + 600, y + 350)); // a imagem intacta
            Save(image, "moldura-quadrada.png");

            // Retrato: 16:9 vira 9:16.
            var tall = new EditorDocument(Solid(300, 600, Colors.SteelBlue), null);
            tall.SetFrame(new FrameStyle(Ratio: 3));
            var (tw, th) = tall.OutputSize;
            Assert.Equal(9 / 16.0, tw / (double)th, 2);
        });
    }

    [Fact]
    public void ThinImagesAndLongCapturesStillGetAFrame()
    {
        Sta.Run(() =>
        {
            // A barra de favoritos (1920 × 28), uma faixa com cantos redondos e um ícone de 15 px: o raio
            // dos cantos passava da metade da altura e a sombra lançava exceção a cada desenho.
            foreach (var (width, height, corners, shadow) in new[] { (1920, 28, 1, 1), (600, 24, 2, 2), (15, 15, 2, 1), (31, 2000, 2, 2) })
            {
                var document = new EditorDocument(Solid(width, height, Colors.SteelBlue), null);
                document.SetFrame(new FrameStyle(Corners: corners, Shadow: shadow));
                Assert.True(Framing.CornerRadius(document.Frame!, document.Crop) <= Math.Min(width, height) / 2.0);
                var image = EditorRenderer.Render(document);
                Assert.Equal(document.OutputSize.Width, image.PixelWidth);
                var (x, y) = document.FrameInset;
                Assert.Equal(Colors.SteelBlue, Pixel(image, x + width / 2, y + height / 2));
            }

            // Captura com rolagem bem longa e 1:1: daria 16.000 × 16.000 px (quase tudo fundo); a proporção fica de fora.
            var tall = new EditorDocument(Solid(1000, 16000, Colors.White), null);
            tall.SetFrame(new FrameStyle(Ratio: 1));
            var (tw, th) = tall.OutputSize;
            Assert.True((long)tw * th <= 150_000_000, $"{tw} × {th}");
        });
    }

    [Fact]
    public void BlurredBackgroundUsesTheImageColors()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorWindowTests.SampleImage(), null);
            document.SetFrame(new FrameStyle(Background: 11));
            var image = EditorRenderer.Render(document);
            var corner = Pixel(image, 4, 4);
            // O canto de cima da imagem é o cabeçalho escuro azulado: o fundo desfocado começa escuro e azulado.
            Assert.True(corner.R < 120 && corner.B > corner.R, $"fundo desfocado: {corner}");
            var bottom = Pixel(image, 4, image.PixelHeight - 4);
            Assert.True(bottom.R > 150, $"embaixo a imagem é clara: {bottom}");
            Save(image, "moldura-da-imagem.png");
        });
    }

    [Fact]
    public void FramePanelTurnsTheFrameOnAndShowsTheCurrentOptions()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                window.ChangeFrame(f => f with { Background = 5, Shadow = 2 });
                Assert.Equal(new FrameStyle(Background: 5, Shadow: 2), window.Document.Frame);
                window.ChangeFrame(f => f with { Ratio = 2 });
                Assert.Equal(2, window.Document.Frame!.Ratio);
                window.HandleKeyPress(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.None);
                Assert.Null(window.Document.Frame);
                window.HandleKeyPress(System.Windows.Input.Key.F, System.Windows.Input.ModifierKeys.None);
                Assert.Equal(new FrameStyle(Background: 5, Shadow: 2, Ratio: 2), window.Document.Frame); // F volta com a última

                var panel = window.FramePanelContent;
                panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                panel.UpdateLayout();
                var target = new RenderTargetBitmap((int)panel.ActualWidth + 20, (int)panel.ActualHeight + 20, 96, 96, PixelFormats.Pbgra32);
                target.Render(panel);
                Save(target, "moldura-painel.png");
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "moldura-editor.png");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    private static Color Pixel(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static void Save(BitmapSource image, string name)
    {
        Directory.CreateDirectory(Folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(Folder, name));
        encoder.Save(stream);
    }
}
