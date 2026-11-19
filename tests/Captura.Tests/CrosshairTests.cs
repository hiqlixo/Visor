using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;
using Captura.Selection;

namespace Captura.Tests;

/// <summary>
/// A cruz que acompanha o mouse na seleção de área aparece em fundo branco e em fundo preto, e o ponteiro
/// da seleção tem o ponto do mouse no meio da linha, em cima da guia.
/// </summary>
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

    /// <summary>
    /// O ponteiro da seleção (um .cur feito pelo app): o ponto do mouse cai no pixel escuro do meio, e a cruz é
    /// simétrica em volta dele nas duas direções. A do Windows tinha linhas de 2 px com o ponto no segundo.
    /// </summary>
    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    [InlineData(64)]
    public void TheSelectionPointerIsCenteredOnTheMousePixel(int size)
    {
        var bytes = CrossCursor.Build(size);
        Assert.Equal(2, BitConverter.ToUInt16(bytes, 2)); // cursor, não ícone
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 4));
        int hx = BitConverter.ToUInt16(bytes, 10), hy = BitConverter.ToUInt16(bytes, 12);
        var offset = BitConverter.ToInt32(bytes, 18);
        Assert.Equal(size, BitConverter.ToInt32(bytes, offset + 4));
        Assert.Equal(2 * size, BitConverter.ToInt32(bytes, offset + 8));
        Assert.Equal(32, BitConverter.ToUInt16(bytes, offset + 14));
        Assert.Equal(offset + 40 + size * size * 4 + (size + 31) / 32 * 4 * size, bytes.Length);

        // 0 transparente, 1 escuro, 2 claro; o DIB vem de baixo para cima.
        int Kind(int x, int y)
        {
            var i = offset + 40 + ((size - 1 - y) * size + x) * 4;
            return bytes[i + 3] == 0 ? 0 : bytes[i] < 128 ? 1 : 2;
        }
        Assert.Equal(hx, hy);
        Assert.Equal(1, Kind(hx, hy));
        var arm = 0;
        while (hy - arm - 1 >= 0 && Kind(hx, hy - arm - 1) == 1)
            arm++;
        Assert.True(arm >= size / 4, $"braço de {arm} px");
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var kind = Kind(x, y);
                if (kind == 1)
                    Assert.True(x == hx || y == hy, $"pixel escuro fora das linhas do ponto do mouse em ({x}, {y})");
                if (kind == 0)
                    continue;
                // Espelhada em volta do ponto do mouse, a cruz é a mesma: o centro das linhas é o ponto.
                int mx = 2 * hx - x, my = 2 * hy - y;
                Assert.True(mx >= 0 && mx < size && my >= 0 && my < size, $"a cruz não cabe espelhada em ({x}, {y})");
                Assert.Equal(kind, Kind(mx, y));
                Assert.Equal(kind, Kind(x, my));
            }
        }
        // Linha escura de 1 px com contorno claro dos dois lados.
        Assert.Equal(2, Kind(hx - 1, hy - arm / 2));
        Assert.Equal(2, Kind(hx + 1, hy - arm / 2));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void TheSelectionPointerLoadsInWpf(double scale)
    {
        Sta.Run(() =>
        {
            var cursor = CrossCursor.For(scale);
            Assert.NotSame(System.Windows.Input.Cursors.Cross, cursor); // a do Windows só fica se o .cur falhar
            Assert.Same(cursor, CrossCursor.For(scale));
        });
    }
}
