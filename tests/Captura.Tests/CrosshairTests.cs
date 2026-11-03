using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Selection;

namespace Captura.Tests;

/// <summary>A cruz que acompanha o mouse na seleção de área aparece em fundo branco e em fundo preto.</summary>
public class CrosshairTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Captura-testes");

    /// <summary>Para revisão visual: a cruz sobre a página de exemplo do README (fundo branco, texto e gráfico).</summary>
    [Fact]
    public void SavesTheCrosshairOverAPageForReview()
    {
        Sta.Run(() =>
        {
            var page = ReadmeImages.Page();
            var pixels = new byte[page.PixelWidth * page.PixelHeight * 4];
            new FormatConvertedBitmap(page, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, page.PixelWidth * 4, 0);
            var bounds = new PixelRect(0, 0, page.PixelWidth, page.PixelHeight);
            var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
            var snapshot = ScreenSnapshot.FromPixels(bounds, pixels, [monitor]);
            var surface = new OverlaySurface(SelectionSession.CreateDetached(snapshot, SelectionMode.Area), monitor, (520, 430));
            surface.Measure(new Size(bounds.Width, bounds.Height));
            surface.Arrange(new Rect(0, 0, bounds.Width, bounds.Height));
            var target = new RenderTargetBitmap(bounds.Width, bounds.Height, 96, 96, PixelFormats.Pbgra32);
            target.Render(surface);
            Directory.CreateDirectory(Folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var stream = File.Create(Path.Combine(Folder, "cruz-pagina.png"));
            encoder.Save(stream);
        });
    }

    [Theory]
    [InlineData((byte)255)]
    [InlineData((byte)0)]
    public void TheGuidesShowOnWhiteAndOnBlack(byte shade)
    {
        Sta.Run(() =>
        {
            const int width = 400, height = 300;
            var pixels = new byte[width * height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = shade;
                pixels[i + 3] = 255;
            }
            var bounds = new PixelRect(0, 0, width, height);
            var monitor = new MonitorInfo(bounds, bounds, true, 1.0);
            var snapshot = ScreenSnapshot.FromPixels(bounds, pixels, [monitor]);
            var surface = new OverlaySurface(SelectionSession.CreateDetached(snapshot, SelectionMode.Area), monitor, (200, 150));
            surface.Measure(new Size(width, height));
            surface.Arrange(new Rect(0, 0, width, height));
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(surface);
            var output = new byte[width * height * 4];
            new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0).CopyPixels(output, width * 4, 0);
            int Gray(int x, int y) => output[(y * width + x) * 4 + 1];

            // A cruz passa em x = 200 e y = 150. Olha 5 pixels de través, longe da lupa e do aviso.
            var s = VisualTreeHelper.GetDpi(surface).DpiScaleX;
            int[] vertical = [.. Enumerable.Range(-2, 5).Select(d => Gray((int)Math.Round(200 / s) + d, 30))];
            int[] horizontal = [.. Enumerable.Range(-2, 5).Select(d => Gray(30, (int)Math.Round(150 / s) + d))];
            if (shade == 255)
            {
                Assert.True(vertical.Min() < 0xB0, $"contorno escuro da linha vertical no branco: {string.Join(", ", vertical)}");
                Assert.True(horizontal.Min() < 0xB0, $"contorno escuro da linha horizontal no branco: {string.Join(", ", horizontal)}");
            }
            else
            {
                Assert.True(vertical.Max() > 0xC0, $"linha vertical clara no preto: {string.Join(", ", vertical)}");
                Assert.True(horizontal.Max() > 0xC0, $"linha horizontal clara no preto: {string.Join(", ", horizontal)}");
            }
        });
    }
}
