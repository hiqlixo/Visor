using Captura.Capture;
using Captura.Hotkeys;

namespace Captura.Tests;

public class PixelRectTests
{
    [Fact]
    public void IntersectKeepsTheOverlap()
    {
        Assert.Equal(new PixelRect(5, 5, 5, 5), new PixelRect(0, 0, 10, 10).Intersect(new PixelRect(5, 5, 10, 10)));
    }

    [Fact]
    public void IntersectOfSeparateRectsIsEmpty()
    {
        Assert.True(new PixelRect(0, 0, 10, 10).Intersect(new PixelRect(10, 0, 10, 10)).IsEmpty);
    }
}

public class ScreenSnapshotTests
{
    // Monitor à esquerda do principal: a área de trabalho virtual começa em x = -4.
    private static ScreenSnapshot MakeSnapshot()
    {
        var bounds = new PixelRect(-4, 0, 8, 2);
        var pixels = new byte[8 * 2 * 4];
        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 8; x++)
                pixels[(y * 8 + x) * 4] = (byte)(x * 10 + y); // o canal azul identifica o pixel
        }
        return ScreenSnapshot.FromPixels(bounds, pixels, []);
    }

    [Fact]
    public void CropUsesVirtualCoordinatesWithNegativeOrigin()
    {
        var crop = MakeSnapshot().Crop(new PixelRect(-1, 1, 3, 1)); // x virtual -1, 0, 1 → colunas 3, 4, 5
        Assert.Equal(3, crop.PixelWidth);
        Assert.Equal(1, crop.PixelHeight);
        var row = new byte[12];
        crop.CopyPixels(row, 12, 0);
        Assert.Equal(new byte[] { 31, 41, 51 }, new[] { row[0], row[4], row[8] });
    }

    [Fact]
    public void CropIsClampedToTheScreen()
    {
        var crop = MakeSnapshot().Crop(new PixelRect(2, -5, 100, 100));
        Assert.Equal(2, crop.PixelWidth); // x virtual 2 e 3
        Assert.Equal(2, crop.PixelHeight);
    }

    [Fact]
    public void ColorAtReadsVirtualCoordinates()
    {
        var snapshot = MakeSnapshot();
        Assert.Equal(31u, snapshot.ColorAt(-1, 1));
        Assert.Equal(0u, snapshot.ColorAt(-5, 0)); // fora da tela
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Shift+1", Hotkey.ModControl | Hotkey.ModShift, 0x31u)]
    [InlineData("PrintScreen", 0u, 0x2Cu)]
    [InlineData("alt + f9", Hotkey.ModAlt, 0x78u)]
    [InlineData("Win+Shift+A", Hotkey.ModWin | Hotkey.ModShift, 0x41u)]
    public void ParsesValidCombinations(string text, uint modifiers, uint key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(modifiers, hotkey.Modifiers);
        Assert.Equal(key, hotkey.VirtualKey);
    }

    [Theory]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+1+2")]
    [InlineData("12")]
    [InlineData("Ctrl+Banana")]
    public void RejectsInvalidCombinations(string text)
    {
        Assert.False(Hotkey.TryParse(text, out _));
    }
}
