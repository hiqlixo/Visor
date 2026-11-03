using Captura.Scrolling;

namespace Captura.Tests;

/// <summary>
/// Uma "página" de 3.000 linhas vista por uma janela de 300×400: cabeçalho fixo (40 linhas),
/// rodapé fixo (20), linhas em branco a cada 7 e uma barra de rolagem na borda direita que
/// muda de posição a cada quadro, como num navegador. E o caso real que falhava: a janela
/// inteira do Chrome, com a barra de abas parada à esquerda e um vídeo tocando na página.
/// </summary>
public class ScrollStitcherTests
{
    private const int Width = 300;
    private const int Height = 400;
    private const int Header = 40;
    private const int Footer = 20;
    private const int Content = Height - Header - Footer; // 340 linhas de conteúdo visíveis
    private const int PageRows = 3000;
    private const int Scrollbar = 14;

    private static uint PageColor(int row, int x)
    {
        if (row % 7 == 0)
            return 0xFFFFFF; // linha em branco: repetida, não serve de âncora
        var h = (uint)(row * 73856093) ^ (uint)((x / 8) * 19349663);
        return h & 0xFFFFFF;
    }

    private static byte[] Frame(int offset)
    {
        var pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                uint color;
                if (x >= Width - Scrollbar)
                {
                    // Barra de rolagem: o "polegar" desce conforme a página rola.
                    var thumbTop = offset * Height / PageRows;
                    color = y >= thumbTop && y < thumbTop + 40 ? 0x888888u : 0xEEEEEEu;
                }
                else if (y < Header)
                {
                    color = (uint)(0x203040 + (x / 20) * 0x010101);
                }
                else if (y >= Height - Footer)
                {
                    color = (uint)(0x404040 + (x / 30) * 0x020202);
                }
                else
                {
                    color = PageColor(offset + y - Header, x);
                }
                Put(pixels, Width, x, y, color);
            }
        }
        return pixels;
    }

    /// <summary>Confere a imagem costurada contra a página (a barra de rolagem fica de fora).</summary>
    private static void AssertMatchesPage(byte[] image, int width, int height, int lastOffset)
    {
        Assert.Equal(Width - Scrollbar, width);
        Assert.Equal(Header + lastOffset + Content + Footer, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x += 7)
            {
                var actual = Get(image, width, x, y);
                uint expected;
                if (y < Header)
                    expected = (uint)(0x203040 + (x / 20) * 0x010101);
                else if (y >= height - Footer)
                    expected = (uint)(0x404040 + (x / 30) * 0x020202);
                else
                    expected = PageColor(y - Header, x);
                Assert.True(expected == actual, $"linha {y}, coluna {x}: esperado {expected:X6}, veio {actual:X6}");
            }
        }
    }

    [Fact]
    public void StitchesAScrollSessionWithPausesBackScrollAndAJump()
    {
        var stitcher = new ScrollStitcher(Width, Height, Frame(0));
        Assert.Equal(StitchOutcome.NoChange, stitcher.Add(Frame(0)));
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(37)));
        Assert.Equal(37, stitcher.LastShift);
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(90)));
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(91)));     // 1 px
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(150)));
        Assert.Equal(StitchOutcome.ScrolledBack, stitcher.Add(Frame(140)));
        Assert.Equal(StitchOutcome.NoChange, stitcher.Add(Frame(150)));
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(290)));    // 140 de uma vez
        Assert.Equal(StitchOutcome.Lost, stitcher.Add(Frame(900)));     // pulou mais que a tela
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(300)));    // voltou para perto: retoma
        for (var offset = 400; offset <= 1200; offset += 100)
            Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(offset)));

        var image = stitcher.Compose(out var width, out var height);
        AssertMatchesPage(image, width, height, lastOffset: 1200);
    }

    [Fact]
    public void WithoutMovementTheResultIsTheFirstFrame()
    {
        var first = Frame(500);
        var stitcher = new ScrollStitcher(Width, Height, first);
        Assert.Equal(StitchOutcome.NoChange, stitcher.Add(Frame(500)));
        var image = stitcher.Compose(out var width, out var height);
        Assert.Equal(Width, width);
        Assert.Equal(Height, height);
        Assert.Equal(first, image);
    }

    [Fact]
    public void StopsAtTheMaximumHeight()
    {
        var stitcher = new ScrollStitcher(Width, Height, Frame(0), maxHeight: 700);
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(200)));   // 600 linhas
        Assert.Equal(StitchOutcome.Full, stitcher.Add(Frame(400)));    // passaria de 700
        Assert.Equal(600, stitcher.Height);
    }

    // A janela inteira do Chrome com as abas na vertical: barra lateral parada (com os títulos das
    // abas), a página rolando, um vídeo tocando no meio dela e a barra de rolagem por cima da borda.

    private const int ChromeWidth = 480;
    private const int ChromeHeight = 360;
    private const int Sidebar = 70;   // colunas 0–69: abas; a 70 é a linha que separa
    private const int PageLeft = 71;
    private const int VideoTop = 500; // linhas da página com o vídeo
    private const int VideoBottom = 700;
    private const int VideoLeft = 200;
    private const int VideoRight = 360;

    private static byte[] ChromeFrame(int offset, int videoFrame)
    {
        var pixels = new byte[ChromeWidth * ChromeHeight * 4];
        var random = new Random(videoFrame);
        for (var y = 0; y < ChromeHeight; y++)
        {
            var row = offset + y;
            for (var x = 0; x < ChromeWidth; x++)
            {
                uint color;
                if (x < Sidebar)
                    color = y < 200 && y % 20 < 14 ? ((uint)(y / 20) * 2654435761u ^ (uint)(x / 6) * 40503u) & 0x7F7F7F : 0x202020u;
                else if (x == Sidebar)
                    color = 0x3A3A3A;
                else if (x >= ChromeWidth - Scrollbar)
                    color = y >= offset * ChromeHeight / PageRows && y < offset * ChromeHeight / PageRows + 30 ? 0x9A9A9Au : 0xF0F0F0u;
                else if (row >= VideoTop && row < VideoBottom && x >= VideoLeft && x < VideoRight)
                    color = (uint)random.Next() & 0xFFFFFF;
                else
                    color = PageColor(row, x);
                Put(pixels, ChromeWidth, x, y, color);
            }
        }
        return pixels;
    }

    [Fact]
    public void ChromeWithTabsSidebarAndAPlayingVideoStillStitches()
    {
        var video = 0;
        var stitcher = new ScrollStitcher(ChromeWidth, ChromeHeight, ChromeFrame(0, video++));
        // Parado, com o vídeo tocando: não é "rolou rápido demais", é parado.
        Assert.Equal(StitchOutcome.NoChange, stitcher.Add(ChromeFrame(0, video++)));
        for (var offset = 70; offset <= 1400; offset += 70)
        {
            Assert.Equal(StitchOutcome.Added, stitcher.Add(ChromeFrame(offset, video++)));
            Assert.Equal(StitchOutcome.NoChange, stitcher.Add(ChromeFrame(offset, video++)));
        }

        // A barra de abas e a barra de rolagem saíram; a linha lisa que separa pode ficar.
        var (left, right) = stitcher.Columns;
        Assert.InRange(left, Sidebar, PageLeft);
        Assert.Equal(ChromeWidth - Scrollbar, right);
        var image = stitcher.Compose(out var width, out var height);
        Assert.Equal(right - left, width);
        Assert.Equal(ChromeHeight + 1400, height);
        for (var y = 0; y < height; y++)
        {
            if (y >= VideoTop && y < VideoBottom)
                continue; // o vídeo sai com o quadro que estava passando
            for (var x = Math.Max(0, PageLeft - left); x < width; x += 5)
            {
                var expected = PageColor(y, x + left);
                var actual = Get(image, width, x, y);
                Assert.True(expected == actual, $"linha {y}, coluna {x + left}: esperado {expected:X6}, veio {actual:X6}");
            }
        }
    }

    [Fact]
    public void WhiteSpaceAtTheBottomDoesNotBecomeAFixedFooter()
    {
        // Sem cabeçalho nem rodapé de verdade; a página tem um trecho em branco que, no começo,
        // ocupa a parte de baixo da janela inteira.
        static uint Page(int row, int x) => row is >= 250 and < 420 ? 0xFFFFFFu : PageColor(row, x);
        byte[] Frame(int offset)
        {
            var pixels = new byte[Width * Height * 4];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                    Put(pixels, Width, x, y, Page(offset + y, x));
            }
            return pixels;
        }

        var stitcher = new ScrollStitcher(Width, Height, Frame(0));
        Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(12)));
        Assert.Equal((0, 0), stitcher.Fixed);          // antes, as linhas brancas viravam rodapé
        Assert.Equal(Height, stitcher.BandHeight);
        for (var offset = 100; offset <= 900; offset += 100)
            Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(offset)));
        var image = stitcher.Compose(out var width, out var height);
        Assert.Equal(Height + 900, height);
        for (var y = 0; y < height; y += 3)
        {
            for (var x = 0; x < width; x += 11)
                Assert.Equal(Page(y, x), Get(image, width, x, y));
        }
    }

    [Fact]
    public void ColumnsThatGetContentLaterAreNotCutOff()
    {
        // Um botão fixo perto da borda direita (separado dela por 7 px) e, no começo, só um texto
        // estreito à esquerda; mais abaixo, o conteúdo ocupa a largura toda e passa em volta do botão.
        const int width = 400, height = 300;
        static bool Button(int x, int y) => x is >= 370 and < 393 && y is >= 250 and < 280;
        static uint Page(int row, int x) => row < 500 ? (x < 150 ? PageColor(row, x) : 0xFFFFFFu) : x < 390 ? PageColor(row, x) : 0xFFFFFFu;
        byte[] Frame(int offset)
        {
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                    Put(pixels, width, x, y, Button(x, y) ? 0x2266DDu : Page(offset + y, x));
            }
            return pixels;
        }

        var stitcher = new ScrollStitcher(width, height, Frame(0));
        for (var offset = 40; offset <= 1000; offset += 40)
            Assert.Equal(StitchOutcome.Added, stitcher.Add(Frame(offset)));
        var (left, right) = stitcher.Columns;
        Assert.Equal(0, left);
        Assert.Equal(390, right);                       // sai só o botão (e o que fica além dele)
        var image = stitcher.Compose(out var outWidth, out var outHeight);
        Assert.Equal(390, outWidth);
        Assert.Equal(height + 1000, outHeight);
        // O conteúdo largo de baixo chegou (antes o corte era decidido no 1º movimento, em x = 370).
        // As linhas que passaram por trás do botão fixo saem com o botão: só as outras são conferidas.
        for (var y = 600; y < 1000; y++)
        {
            if (y % 40 < 20)
                Assert.Equal(Page(y, 380), Get(image, outWidth, 380, y));
        }
    }

    private static void Put(byte[] pixels, int width, int x, int y, uint color)
    {
        var i = (y * width + x) * 4;
        pixels[i] = (byte)color;
        pixels[i + 1] = (byte)(color >> 8);
        pixels[i + 2] = (byte)(color >> 16);
    }

    private static uint Get(byte[] image, int width, int x, int y)
    {
        var i = (y * width + x) * 4;
        return (uint)(image[i] | image[i + 1] << 8 | image[i + 2] << 16);
    }
}
