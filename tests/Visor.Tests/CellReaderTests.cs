using System.Windows;
using System.Windows.Media.Imaging;
using Visor.Recognition;

namespace Visor.Tests;

/// <summary>As células que o OCR pula ("€ 60"): onde procurar, o que recortar e quando acreditar na releitura.</summary>
public class CellReaderTests
{
    private const int Width = 300, Height = 120;

    private static byte[] Page(params (Int32Rect Rect, byte Gray)[] marks)
    {
        var pixels = new byte[Width * Height * 4];
        Array.Fill(pixels, (byte)255);
        foreach (var (rect, gray) in marks)
            for (var y = rect.Y; y < rect.Y + rect.Height; y++)
                for (var x = rect.X; x < rect.X + rect.Width; x++)
                    for (var channel = 0; channel < 3; channel++)
                        pixels[(y * Width + x) * 4 + channel] = gray;
        return pixels;
    }

    private static OcrWordBox Word(string text, double x, double y, double width) => new(text, new Rect(x, y, width, 20));

    [Fact]
    public void TheEmptyCellGoesUpToItsNeighbors()
    {
        var grid = TableLayout.Arrange([
            Word("Item", 10, 10, 40), Word("Dia", 120, 10, 30), Word("Total", 220, 10, 50),
            Word("Alimentação", 10, 50, 90), Word("300", 220, 50, 30),
            Word("Compras", 10, 90, 70), Word("20", 120, 90, 20), Word("100", 220, 90, 30)]);
        Assert.Equal(["Alimentação", "", "300"], grid.Table.Rows[1]);
        var cell = Assert.Single(grid.Empty(Width));
        Assert.Equal((1, 1), (cell.Row, cell.Column));
        Assert.Equal(new Rect(106, 43, 108, 34), cell.Area); // dos textos vizinhos (com folga) e sem entrar nas outras linhas
    }

    [Fact]
    public void InkIgnoresTheGridAndDashes()
    {
        var area = new Rect(100, 40, 100, 34);
        Int32Rect? Ink(params (Int32Rect, byte)[] marks) => new CellReader(Page(marks), Width, Height).InkIn(area, 20);

        Assert.Null(Ink());
        var letters = (new Int32Rect(130, 48, 24, 16), (byte)30);
        Assert.Equal(new Int32Rect(129, 47, 26, 18), Ink(letters));
        // As linhas da tabela, em volta da célula e atravessando a área.
        Assert.Equal(new Int32Rect(129, 47, 26, 18), Ink(letters, (new Int32Rect(110, 0, 2, Height), 90), (new Int32Rect(0, 42, Width, 1), 90)));
        Assert.Null(Ink((new Int32Rect(130, 56, 12, 2), 30))); // um traço: célula vazia mesmo
    }

    [Fact]
    public void TheCellIsReadRightAfterAWord()
    {
        var reader = new CellReader(Page((new Int32Rect(10, 10, 60, 16), 0), (new Int32Rect(130, 50, 24, 16), 80)), Width, Height);
        var strip = reader.Compose(new Int32Rect(10, 10, 60, 16), 18, new Int32Rect(130, 50, 24, 16), 58, anchors: 2);
        byte At(double x, int y) => strip.Pixels[(y * strip.Width + (int)x) * 4];
        var middle = strip.Height / 2;
        Assert.Equal(0, At(20, middle));                              // a âncora
        Assert.Equal(80, At((strip.From + strip.To) / 2, middle));    // a célula, na mesma altura
        Assert.Equal(255, At(strip.From + 1, middle));                // o espaço entre as duas
        Assert.Equal(255, At((strip.From + strip.To) / 2, 0));
        Assert.InRange(strip.From, 2 * 60, strip.Width);
    }

    [Fact]
    public void OnlyWhatTwoReadingsAgreeOnCounts()
    {
        Assert.Null(CellReader.Agree(["€ 60"], ["€ 18"]));
        Assert.Null(CellReader.Agree(["€ 60", "€ 80"], ["€ 18"]));
        Assert.Equal("€ 60", CellReader.Agree(["€ 60", "€ 80", "€60"], ["€ 18"]));
        Assert.Null(CellReader.Agree(["", "", ""], []));
        Assert.Null(CellReader.Agree(["8896", "8896"], ["42%", "10096"])); // o "%" lido como "96"
        Assert.Null(CellReader.Agree(["9196", "9196"], ["8496", "1296"]));
        Assert.Equal("96", CellReader.Agree(["96", "96"], ["84", "196"]));
        Assert.Null(CellReader.Agree(["60", "60"], ["€ 18"]));
        Assert.Null(CellReader.Agree(["O", "O"], ["94", "36"]));
        Assert.Equal("Qtd", CellReader.Agree(["Qtd", "Qtd"], []));         // no cabeçalho não há com que comparar
        Assert.Equal("sim", CellReader.Agree(["sim", "sim"], ["não", "12"]));
    }

    [Fact]
    public void TheNoteCountsTheUnreadCells()
    {
        var table = new OcrTable([["a", ""], ["c", "d"]]);
        Assert.Null(table.UnreadNote);
        Assert.StartsWith("1 célula ficou", (table with { Unread = 1 }).UnreadNote);
        Assert.StartsWith("3 células ficaram", (table with { Unread = 3 }).UnreadNote);
    }
}
