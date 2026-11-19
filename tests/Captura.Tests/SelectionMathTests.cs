using Captura.Capture;
using Captura.Selection;

namespace Captura.Tests;

public class SelectionMathTests
{
    [Fact]
    public void DragFrom100To199GivesExactly100Pixels()
    {
        Assert.Equal(new PixelRect(100, 100, 100, 100), SelectionMath.FromPixels(100, 100, 199, 199));
    }

    [Fact]
    public void DragBackwardsIncludesBothPixels()
    {
        Assert.Equal(new PixelRect(100, 50, 100, 101), SelectionMath.FromPixels(199, 150, 100, 50));
    }

    [Fact]
    public void ClickWithoutMovingIsOnePixel()
    {
        Assert.Equal(new PixelRect(7, 9, 1, 1), SelectionMath.FromPixels(7, 9, 7, 9));
    }

    [Fact]
    public void SquareFollowsTheLargerSide()
    {
        Assert.Equal(new PixelRect(10, 10, 41, 41), SelectionMath.FromPixels(10, 10, 50, 20, square: true));
        Assert.Equal(new PixelRect(-30, -30, 41, 41), SelectionMath.FromPixels(10, 10, -30, 0, square: true));
    }

    /// <summary>
    /// O WPF entrega a posição do mouse em DIPs (pixel inteiro × 1/escala). De volta em pixels, tem de dar o
    /// mesmo pixel em qualquer escala: a 150% o Floor puro errava 1 px em ~15% das posições.
    /// </summary>
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    [InlineData(216)]
    [InlineData(240)]
    [InlineData(288)]
    public void MousePositionComesBackToTheSamePixel(int dpi)
    {
        var scale = dpi / 96.0;
        var fromDevice = 1.0 / scale; // o HwndTarget.TransformFromDevice do WPF
        for (var x = 0; x < 7680; x++)
            Assert.Equal(x, SelectionMath.ToPixel(x * fromDevice, scale, 7680));
    }

    [Fact]
    public void ToPixelKeepsThePixelUnderAFractionalPointAndStaysInside()
    {
        Assert.Equal(10, SelectionMath.ToPixel(10.6, 1.0, 100));
        Assert.Equal(15, SelectionMath.ToPixel(10.6, 1.5, 100));
        Assert.Equal(0, SelectionMath.ToPixel(-3, 1.0, 100));
        Assert.Equal(99, SelectionMath.ToPixel(250, 1.0, 100));
    }

    [Fact]
    public void ClampMoveStopsAtTheEdges()
    {
        var bounds = new PixelRect(0, 0, 100, 100);
        var rect = new PixelRect(80, 5, 10, 10);
        Assert.Equal((10, -5), SelectionMath.ClampMove(rect, 50, -50, bounds));
        Assert.Equal((-3, 4), SelectionMath.ClampMove(rect, -3, 4, bounds));
    }

    [Fact]
    public void PlaceBesideFlipsNearTheEdges()
    {
        var bounds = new PixelRect(0, 0, 1000, 800);
        Assert.Equal((120, 120), SelectionMath.PlaceBeside(100, 100, 150, 170, 20, bounds));
        // Cursor no canto inferior direito: a lupa vai para cima e para a esquerda.
        Assert.Equal((829, 609), SelectionMath.PlaceBeside(999, 799, 150, 170, 20, bounds));
    }

    [Fact]
    public void WindowAtReturnsTheTopmostWindowUnderThePoint()
    {
        var windows = new List<WindowInfo>
        {
            new(new PixelRect(50, 50, 100, 100), "Dialog", "#32770"),
            new(new PixelRect(0, 0, 500, 500), "Editor", "Notepad"),
        };
        Assert.Equal("Dialog", SelectionMath.WindowAt(windows, 60, 60)?.Title);
        Assert.Equal("Editor", SelectionMath.WindowAt(windows, 200, 200)?.Title);
        Assert.Null(SelectionMath.WindowAt(windows, 600, 600));
    }
}
