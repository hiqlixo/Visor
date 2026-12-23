using System.Net;
using System.Text;
using System.Windows;

namespace Visor.Recognition;

/// <summary>Uma palavra lida pelo OCR e onde ela está na imagem.</summary>
internal readonly record struct OcrWordBox(string Text, Rect Box);

/// <summary>
/// Uma tabela montada pelas posições das palavras: linhas com o mesmo número de colunas (célula sem texto = vazia).
/// </summary>
internal sealed record OcrTable(IReadOnlyList<string[]> Rows)
{
    /// <summary>As células que têm alguma coisa desenhada e ficaram vazias, porque o OCR não leu com segurança.</summary>
    public int Unread { get; init; }

    /// <summary>O aviso para a pessoa conferir, ou null se todas foram lidas.</summary>
    public string? UnreadNote => Unread switch
    {
        0 => null,
        1 => "1 célula ficou vazia porque não deu para ler: confira.",
        _ => $"{Unread} células ficaram vazias porque não deu para ler: confira.",
    };

    public int Columns => Rows.Count == 0 ? 0 : Rows[0].Length;

    /// <summary>Com uma coluna ou uma linha só, não há o que alinhar: é texto comum.</summary>
    public bool IsTable => Columns > 1 && Rows.Count > 1;

    /// <summary>Texto com tabulação entre as colunas (Excel, Planilhas, Bloco de Notas).</summary>
    public string ToText() => string.Join(Environment.NewLine, Rows.Select(row => string.Join('\t', row)));

    /// <summary>A tabela em HTML (Word, e-mail, Documentos).</summary>
    public string ToHtml()
    {
        var html = new StringBuilder("<table>");
        foreach (var row in Rows)
        {
            html.Append("<tr>");
            foreach (var cell in row)
                html.Append("<td>").Append(WebUtility.HtmlEncode(cell)).Append("</td>");
            html.Append("</tr>");
        }
        return html.Append("</table>").ToString();
    }

    /// <summary>
    /// O formato "HTML Format" da área de transferência: um cabeçalho com as posições, em bytes UTF-8, do documento e do
    /// trecho a colar.
    /// </summary>
    public string ToClipboardHtml()
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html><body>\r\n<!--StartFragment-->";
        const string after = "<!--EndFragment-->\r\n</body></html>";
        var table = ToHtml();
        var start = string.Format(header, 0, 0, 0, 0).Length; // os números têm sempre 10 algarismos
        var fragment = start + before.Length;
        var end = fragment + Encoding.UTF8.GetByteCount(table);
        return string.Format(header, start, end + after.Length, fragment, end) + before + table + after;
    }
}

/// <summary>Uma célula vazia da tabela e a área em que o texto dela estaria.</summary>
internal readonly record struct EmptyCell(int Row, int Column, Rect Area);

/// <summary>
/// A tabela e onde ficou o texto de cada célula (<see cref="Rect.Empty"/> nas vazias), a faixa de cada linha, as
/// colunas e a altura da letra.
/// </summary>
internal sealed record TableGrid(OcrTable Table, IReadOnlyList<Rect[]> Boxes, IReadOnlyList<(double Top, double Bottom)> Lines, IReadOnlyList<(double Left, double Right)> Columns, double Letter)
{
    /// <summary>As células vazias, numa imagem de <paramref name="width"/> pixels de largura.</summary>
    public IEnumerable<EmptyCell> Empty(double width)
    {
        for (var r = 0; r < Boxes.Count; r++)
        {
            // Um pouco acima e abaixo da linha (acentos, vírgulas), sem entrar nas vizinhas.
            var top = Lines[r].Top - Letter * 0.35;
            var bottom = Lines[r].Bottom + Letter * 0.35;
            if (r > 0)
                top = Math.Max(top, (Lines[r - 1].Bottom + Lines[r].Top) / 2);
            if (r < Boxes.Count - 1)
                bottom = Math.Min(bottom, (Lines[r].Bottom + Lines[r + 1].Top) / 2);
            for (var c = 0; c < Columns.Count; c++)
            {
                if (!Boxes[r][c].IsEmpty)
                    continue;
                // Até o meio do caminho para as colunas ao lado, ou até o texto delas: um título passa por cima de várias.
                var left = c == 0 ? 0 : (Columns[c - 1].Right + Columns[c].Left) / 2;
                var right = c == Columns.Count - 1 ? width : (Columns[c].Right + Columns[c + 1].Left) / 2;
                var before = Boxes[r].Take(c).Where(b => !b.IsEmpty).Select(b => b.Right + Letter * 0.3).ToList();
                var after = Boxes[r].Skip(c + 1).Where(b => !b.IsEmpty).Select(b => b.Left - Letter * 0.3).ToList();
                if (before.Count > 0)
                    left = c > 0 && !Boxes[r][c - 1].IsEmpty ? before.Max() : Math.Max(left, before.Max());
                if (after.Count > 0)
                    right = c < Columns.Count - 1 && !Boxes[r][c + 1].IsEmpty ? after.Min() : Math.Min(right, after.Min());
                if (right - left > 2 && bottom - top > 2)
                    yield return new EmptyCell(r, c, new Rect(left, top, right - left, bottom - top));
            }
        }
    }
}

/// <summary>
/// Monta uma tabela com as palavras do OCR, só pela posição delas (as linhas desenhadas da grade não são lidas):
/// palavras na mesma altura são uma linha, um espaço maior que a altura da letra separa duas células, e as células
/// que ficam umas embaixo das outras são uma coluna. Um texto que quebra dentro da célula sai em duas linhas.
/// </summary>
internal static class TableLayout
{
    private const double CellGap = 1.0; // em alturas de letra; o espaço entre palavras fica perto de 0,4

    private sealed class Cell(Rect box, string text)
    {
        public Rect Box { get; set; } = box;
        public double Left => Box.Left;
        public double Right => Box.Right;
        public string Text { get; set; } = text;

        public double Overlap(double left, double right) => Math.Min(Right, right) - Math.Max(Left, left);
    }

    public static OcrTable Build(IEnumerable<OcrWordBox> read) => Arrange(read).Table;

    /// <summary>A tabela de <see cref="Build"/> e onde cada célula está na imagem.</summary>
    public static TableGrid Arrange(IEnumerable<OcrWordBox> read)
    {
        // A grade às vezes é lida como uma barra solta.
        var words = read.Where(w => w.Box.Width > 0 && w.Box.Height > 0 && w.Text.Trim() is not ("" or "|" or "│" or "¦")).ToList();
        if (words.Count == 0)
            return new TableGrid(new OcrTable([]), [], [], [], 0);
        var heights = words.Select(w => w.Box.Height).Order().ToArray();
        var height = heights[heights.Length / 2];
        var lines = Rows(words, height);
        var rows = lines.Select(row => Cells(row, height)).ToList();
        var columns = Columns(rows, height * 0.25);

        var table = new List<string[]>();
        var boxes = new List<Rect[]>();
        foreach (var row in rows)
        {
            var places = new Rect[columns.Count];
            Array.Fill(places, Rect.Empty);
            var line = new string[columns.Count];
            Array.Fill(line, "");
            foreach (var cell in row)
            {
                var column = ColumnOf(cell, columns);
                line[column] = line[column].Length == 0 ? cell.Text : line[column] + " " + cell.Text;
                places[column] = Rect.Union(places[column], cell.Box);
            }
            table.Add(line);
            boxes.Add(places);
        }
        var bands = lines.Select(row => (row.Min(w => w.Box.Top), row.Max(w => w.Box.Bottom))).ToList();
        return new TableGrid(new OcrTable(table), boxes, bands, columns, height);
    }

    /// <summary>As palavras de cada linha: o meio de uma palavra fica perto do meio das que já estão nela.</summary>
    private static List<List<OcrWordBox>> Rows(List<OcrWordBox> words, double height)
    {
        var rows = new List<(double Middle, List<OcrWordBox> Words)>();
        foreach (var word in words.OrderBy(Middle))
        {
            if (rows.Count > 0 && Middle(word) - rows[^1].Middle < height * 0.6)
            {
                var row = rows[^1].Words;
                row.Add(word);
                rows[^1] = (row.Average(Middle), row);
            }
            else
            {
                rows.Add((Middle(word), [word]));
            }
        }
        return [.. rows.Select(r => r.Words)];

        static double Middle(OcrWordBox word) => word.Box.Top + word.Box.Height / 2;
    }

    private static List<Cell> Cells(List<OcrWordBox> row, double height)
    {
        var cells = new List<Cell>();
        foreach (var word in row.OrderBy(w => w.Box.Left))
        {
            if (cells.Count > 0 && word.Box.Left - cells[^1].Right < height * CellGap)
            {
                cells[^1].Text += " " + word.Text.Trim();
                cells[^1].Box = Rect.Union(cells[^1].Box, word.Box);
            }
            else
            {
                cells.Add(new Cell(word.Box, word.Text.Trim()));
            }
        }
        return cells;
    }

    /// <summary>As faixas das colunas, da esquerda para a direita.</summary>
    private static List<(double Left, double Right)> Columns(List<List<Cell>> rows, double touch)
    {
        // Um título, ou uma célula mesclada, passa por cima de várias colunas e juntaria todas: fica de fora da conta.
        // Uma célula que o OCR partiu em duas não tira as outras: ela só conta em uma linha.
        bool Spans(Cell cell)
        {
            int one = 0, many = 0;
            foreach (var row in rows)
            {
                var under = row.Contains(cell) ? 0 : row.Count(c => c.Overlap(cell.Left, cell.Right) > touch);
                if (under == 1)
                    one++;
                else if (under > 1)
                    many++;
            }
            return many > one;
        }

        var cells = rows.SelectMany(r => r).ToList();
        var single = cells.Where(c => !Spans(c)).ToList();
        var columns = new List<(double Left, double Right)>();
        foreach (var cell in (single.Count > 0 ? single : cells).OrderBy(c => c.Left))
        {
            if (columns.Count > 0 && columns[^1].Right - cell.Left > touch)
                columns[^1] = (columns[^1].Left, Math.Max(columns[^1].Right, cell.Right));
            else
                columns.Add((cell.Left, cell.Right));
        }

        // Título à esquerda e números à direita da mesma coluna não se tocam: duas faixas vizinhas que nunca têm texto
        // na mesma linha são uma só (débito e crédito, cada um com o seu título, continuam duas).
        for (var i = columns.Count - 1; i > 0; i--)
        {
            var (left, right) = (columns[i - 1], columns[i]);
            var together = rows.Any(row => row.Any(c => ColumnOf(c, columns) == i - 1) && row.Any(c => ColumnOf(c, columns) == i));
            if (together)
                continue;
            columns[i - 1] = (left.Left, Math.Max(left.Right, right.Right));
            columns.RemoveAt(i);
        }
        return columns;
    }

    /// <summary>A primeira coluna que a célula toca, ou a mais perto.</summary>
    private static int ColumnOf(Cell cell, List<(double Left, double Right)> columns)
    {
        var best = 0;
        var distance = double.MaxValue;
        for (var i = 0; i < columns.Count; i++)
        {
            var overlap = cell.Overlap(columns[i].Left, columns[i].Right);
            if (overlap >= Math.Min(cell.Right - cell.Left, columns[i].Right - columns[i].Left) * 0.3)
                return i;
            if (-overlap < distance)
                (best, distance) = (i, -overlap);
        }
        return best;
    }
}
