using System.Text;
using System.Windows;
using Visor.Recognition;

namespace Visor.Tests;

/// <summary>A tabela montada pelas posições das palavras do OCR (sem OCR de verdade).</summary>
public class TableLayoutTests
{
    /// <summary>Palavras de uma linha de texto: letra de 20 px de altura e 10 de largura, espaço de 8.</summary>
    private static IEnumerable<OcrWordBox> At(double x, double y, string text)
    {
        foreach (var word in text.Split(' '))
        {
            yield return new OcrWordBox(word, new Rect(x, y, word.Length * 10, 20));
            x += word.Length * 10 + 8;
        }
    }

    private static IEnumerable<OcrWordBox> EndingAt(double right, double y, string text) =>
        At(right - text.Length * 10 + text.Count(c => c == ' ') * 2, y, text);

    private static string Text(params IEnumerable<OcrWordBox>[] words) =>
        TableLayout.Build(words.SelectMany(w => w)).ToText().ReplaceLineEndings("\n");

    [Fact]
    public void WordsBecomeRowsAndColumns()
    {
        var text = Text(
            At(10, 10, "Item"), At(200, 12, "Quantidade"), EndingAt(500, 10, "Valor"),
            At(10, 50, "Café em pó"), At(200, 50, "2"), EndingAt(500, 49, "1.234,50"),
            At(10, 90, "Pão"), At(200, 91, "10"), EndingAt(500, 90, "7,00"));
        Assert.Equal("Item\tQuantidade\tValor\nCafé em pó\t2\t1.234,50\nPão\t10\t7,00", text);
    }

    [Fact]
    public void AnEmptyCellKeepsItsColumn()
    {
        var text = Text(
            At(10, 10, "Dia"), At(150, 10, "Débito"), At(300, 10, "Crédito"),
            At(10, 50, "Segunda"), At(150, 50, "50,00"),
            At(10, 90, "Terça"), At(300, 90, "80,00"));
        Assert.Equal("Dia\tDébito\tCrédito\nSegunda\t50,00\t\nTerça\t\t80,00", text);
    }

    [Fact]
    public void ATitleOverTheTableDoesNotJoinTheColumns()
    {
        var text = Text(
            At(10, 10, "Resumo das despesas da viagem de dezembro"),
            At(10, 50, "Hotel"), EndingAt(300, 50, "900"), EndingAt(420, 50, "3"),
            At(10, 90, "Trem"), EndingAt(300, 90, "120"), EndingAt(420, 90, "2"));
        Assert.Equal("Resumo das despesas da viagem de dezembro\t\t\nHotel\t900\t3\nTrem\t120\t2", text);
    }

    [Fact]
    public void AHeadingOnTheLeftAndNumbersOnTheRightAreOneColumn()
    {
        var text = Text(
            At(10, 10, "Cidade"), At(200, 10, "Km"),
            At(10, 50, "Santos"), EndingAt(400, 50, "72"),
            At(10, 90, "Campinas"), EndingAt(400, 90, "99"));
        Assert.Equal("Cidade\tKm\nSantos\t72\nCampinas\t99", text);
    }

    [Fact]
    public void GridLinesReadAsBarsAreIgnored()
    {
        var text = Text(At(10, 10, "a |"), At(200, 10, "b"), At(10, 50, "c │"), At(200, 50, "d"));
        Assert.Equal("a\tb\nc\td", text);
    }

    [Fact]
    public void AParagraphIsNotATable()
    {
        var table = TableLayout.Build([.. At(10, 10, "um texto comum"), .. At(10, 40, "em duas linhas")]);
        Assert.False(table.IsTable);
        Assert.Equal("um texto comum\nem duas linhas", table.ToText().ReplaceLineEndings("\n"));
        Assert.Empty(TableLayout.Build([]).Rows);
    }

    [Fact]
    public void TheClipboardHtmlPointsAtTheTable()
    {
        var html = new OcrTable([["Pão & café", "<7>"], ["", "é"]]).ToClipboardHtml();
        var bytes = Encoding.UTF8.GetBytes(html);
        int Offset(string name) => int.Parse(html.Substring(html.IndexOf(name, StringComparison.Ordinal) + name.Length + 1, 10));
        Assert.Equal("<table><tr><td>P&#227;o &amp; caf&#233;</td><td>&lt;7&gt;</td></tr><tr><td></td><td>&#233;</td></tr></table>",
            Encoding.UTF8.GetString(bytes[Offset("StartFragment")..Offset("EndFragment")]));
        Assert.StartsWith("<html>", Encoding.UTF8.GetString(bytes[Offset("StartHTML")..]));
        Assert.Equal(bytes.Length, Offset("EndHTML"));
    }
}
