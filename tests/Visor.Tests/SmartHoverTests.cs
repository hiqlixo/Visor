using Visor.Capture;
using Visor.Selection;

namespace Visor.Tests;

/// <summary>
/// As caixas reconhecidas enquanto o mouse anda: entrar num cartão e ir até o botão dentro dele marca o botão, e a
/// roda não perde o que escolheu no caminho. Sem janelas na tela.
/// </summary>
[Collection(WindowTests.Name)]
public class SmartHoverTests
{
    private static readonly PixelRect Screen = new(0, 0, 600, 400);
    private static readonly WindowInfo Window = new(new PixelRect(20, 20, 560, 360), "Janela", "Teste");
    private static readonly PixelRect Card = new(60, 50, 440, 280);
    private static readonly PixelRect Button = new(320, 80, 120, 40);
    private static readonly PixelRect Field = new(100, 240, 200, 36);

    /// <summary>Fundo branco e um cartão cinza com um botão azul (e a letra dele), um campo branco com borda, um "O" de título e um ícone de 8 px.</summary>
    private static byte[] Pixels()
    {
        var pixels = new byte[Screen.Width * Screen.Height * 4];
        void Paint(PixelRect r, byte red, byte green, byte blue)
        {
            for (var y = r.Y; y < r.Bottom; y++)
                for (var x = r.X; x < r.Right; x++)
                {
                    var i = (y * Screen.Width + x) * 4;
                    (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (blue, green, red, 255);
                }
        }
        Paint(Screen, 255, 255, 255);
        Paint(Card, 225, 230, 245);
        Paint(Button, 30, 60, 140);
        Paint(new PixelRect(378, 92, 3, 16), 255, 255, 255);
        Paint(new PixelRect(99, 239, 202, 38), 120, 120, 130);
        Paint(Field, 255, 255, 255);
        Paint(new PixelRect(100, 80, 44, 44), 20, 20, 30);
        Paint(new PixelRect(110, 90, 24, 24), 225, 230, 245);
        Paint(new PixelRect(400, 200, 8, 8), 200, 40, 40);
        return pixels;
    }

    private static OverlaySurface Surface((int X, int Y) cursor)
    {
        var monitor = new MonitorInfo(Screen, Screen, true, 1.0);
        var snapshot = ScreenSnapshot.FromPixels(Screen, Pixels(), [monitor], [Window]);
        return new OverlaySurface(SelectionSession.CreateDetached(snapshot, SelectionMode.Area), monitor, cursor);
    }

    private static void WithSmartAreas(Action action) => Sta.Run(() =>
    {
        var smart = SelectionSession.SmartAreas;
        try
        {
            SelectionSession.SmartAreas = true;
            action();
        }
        finally
        {
            SelectionSession.SmartAreas = smart;
        }
    });

    [Fact]
    public void TheButtonInsideTheCardIsFoundOnTheWayThere() => WithSmartAreas(() =>
    {
        var surface = Surface((200, 160));
        Assert.Equal(Card, surface.HoverArea);
        surface.PreviewHover((379, 100)); // em cima da letra do botão
        Assert.Equal([Button, Card], surface.Areas);
        Assert.Equal(Button, surface.HoverArea);
        surface.PreviewHover((330, 85));
        Assert.Equal(Button, surface.HoverArea);
        surface.PreviewHover((300, 160)); // de volta ao cartão
        Assert.Equal(Card, surface.HoverArea);
        surface.PreviewHover((200, 258)); // o campo
        Assert.Equal(Field, surface.HoverArea);
        surface.PreviewHover((560, 360)); // fora do cartão: a janela
        Assert.Equal(Window.Bounds, surface.HoverArea);
    });

    [Fact]
    public void LettersAndTinyIconsKeepTheCard() => WithSmartAreas(() =>
    {
        var surface = Surface((200, 160));
        foreach (var point in new[] { (105, 100), (122, 102), (404, 204), (320, 200) })
        {
            surface.PreviewHover(point);
            Assert.Equal([Card], surface.Areas);
        }
    });

    [Fact]
    public void TheWheelKeepsItsChoiceAcrossTheButton() => WithSmartAreas(() =>
    {
        var surface = Surface((200, 160));
        surface.ChangeLevel(1);
        Assert.Equal(Window.Bounds, surface.HoverArea);
        foreach (var point in new[] { (330, 100), (300, 160), (200, 258), (200, 200) })
        {
            surface.PreviewHover(point);
            Assert.Equal(Window.Bounds, surface.HoverArea);
        }

        // No botão, a roda escolhe o cartão; ao sair do botão, a escolha termina e a menor de lá é o próprio cartão.
        surface.ChangeLevel(-9);
        surface.PreviewHover((330, 100));
        Assert.Equal(Button, surface.HoverArea);
        surface.ChangeLevel(1);
        Assert.Equal(Card, surface.HoverArea);
        surface.PreviewHover((300, 160));
        Assert.Equal(Card, surface.HoverArea);
        surface.PreviewHover((330, 100));
        Assert.Equal(Button, surface.HoverArea);
    });
}
