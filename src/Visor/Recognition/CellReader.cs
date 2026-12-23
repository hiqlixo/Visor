using System.Windows;

namespace Visor.Recognition;

/// <summary>
/// As células que o OCR do Windows pulou numa tabela. Ele descarta texto curto e sozinho na linha ("€ 60", "5", "12%"),
/// sempre os mesmos, e lê o mesmo texto quando ele vem logo depois de uma palavra. Então cada célula vazia que tem
/// alguma coisa desenhada é relida assim: um recorte com o texto de outra célula (a âncora) e, a um espaço dele, o da
/// vazia. Só vale o que duas leituras deram igual: uma célula vazia a pessoa nota, e um número trocado, não.
/// Aqui só há contas com pixels (BGRA) e textos; quem chama o OCR é o <see cref="TextRecognition"/>.
/// </summary>
internal sealed class CellReader(byte[] bgra, int width, int height)
{
    /// <summary>Mais que isso, não é tabela com falhas: é uma imagem cheia de coisas que não são texto.</summary>
    public const int MaxCells = 200;

    /// <summary>
    /// As leituras de cada célula: quantas vezes a âncora vem antes dela e a ampliação. Medidas em 150 tabelas de letra
    /// de 12 a 18 px; a terceira só acontece se as duas primeiras não dão igual.
    /// </summary>
    public static readonly (int Anchors, double Scale)[] Readings = [(1, 2), (2, 3), (1, 1.5)];

    private const int Contrast = 60;   // soma das diferenças de B, G e R que separa a letra do fundo
    private const string Symbols = "%€$£";

    /// <summary>Uma linha montada para o OCR; a célula vai de <paramref name="From"/> a <paramref name="To"/>, em pixels dela.</summary>
    internal readonly record struct Strip(byte[] Pixels, int Width, int Height, double From, double To);

    /// <summary>
    /// O retângulo justo do que está desenhado em <paramref name="area"/>, sem as linhas da grade; null se não há nada
    /// da altura de uma letra (a célula está vazia mesmo, ou tem só um traço).
    /// </summary>
    public Int32Rect? InkIn(Rect area, double letter)
    {
        int left = Math.Max(0, (int)Math.Floor(area.Left)), top = Math.Max(0, (int)Math.Floor(area.Top));
        int right = Math.Min(width, (int)Math.Ceiling(area.Right)), bottom = Math.Min(height, (int)Math.Ceiling(area.Bottom));
        if (right - left < 2 || bottom - top < 2)
            return null;
        var back = Background(left, top, right, bottom);
        var columns = new int[right - left];
        var rows = new int[bottom - top];
        bool Ink(int x, int y)
        {
            var i = (y * width + x) * 4;
            return Math.Abs(bgra[i] - back.B) + Math.Abs(bgra[i + 1] - back.G) + Math.Abs(bgra[i + 2] - back.R) >= Contrast;
        }
        for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
                if (Ink(x, y))
                    rows[y - top]++;
        // Uma linha da grade atravessa a célula de ponta a ponta; uma letra, não.
        bool Rule(int y) => rows[y - top] >= (right - left) * 0.9;
        var open = Enumerable.Range(top, bottom - top).Count(y => !Rule(y));
        for (var x = left; x < right; x++)
        {
            for (var y = top; y < bottom; y++)
                if (!Rule(y) && Ink(x, y))
                    columns[x - left]++;
            if (columns[x - left] >= open * 0.95)
                columns[x - left] = 0;
        }
        int x0 = Array.FindIndex(columns, c => c > 0), x1 = Array.FindLastIndex(columns, c => c > 0);
        if (x0 < 0)
            return null;
        (x0, x1) = (x0 + left, x1 + left);
        int y0 = bottom, y1 = top;
        for (var y = top; y < bottom; y++)
        {
            if (Rule(y))
                continue;
            for (var x = x0; x <= x1; x++)
            {
                if (columns[x - left] == 0 || !Ink(x, y))
                    continue;
                (y0, y1) = (Math.Min(y0, y), Math.Max(y1, y));
            }
        }
        if (y1 - y0 + 1 < letter * 0.4)
            return null;
        // Um pixel de folga: a borda suavizada das letras.
        (x0, y0, x1, y1) = (Math.Max(0, x0 - 1), Math.Max(0, y0 - 1), Math.Min(width - 1, x1 + 1), Math.Min(height - 1, y1 + 1));
        return new Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>
    /// A âncora repetida <paramref name="anchors"/> vezes e a célula, numa linha só, com o fundo da célula em volta.
    /// Cada parte fica na altura que tinha na linha dela (<paramref name="anchorMiddle"/> e <paramref name="cellMiddle"/>).
    /// </summary>
    public Strip Compose(Int32Rect anchor, double anchorMiddle, Int32Rect cell, double cellMiddle, int anchors)
    {
        var gap = (int)Math.Max(3, Math.Round(cell.Height * 0.7));
        var margin = Math.Max(4, cell.Height);
        double above = Math.Min(anchor.Y - anchorMiddle, cell.Y - cellMiddle);
        double below = Math.Max(anchor.Y + anchor.Height - anchorMiddle, cell.Y + cell.Height - cellMiddle);
        var w = margin * 2 + anchors * (anchor.Width + gap) + cell.Width;
        var h = margin * 2 + (int)Math.Ceiling(below - above) + 1;
        var pixels = new byte[w * h * 4];
        // Com a volta da célula: no recorte justo de uma letra grossa há mais letra do que fundo.
        var around = Math.Max(2, cell.Height / 2);
        var back = Background(Math.Max(0, cell.X - around), Math.Max(0, cell.Y - around),
            Math.Min(width, cell.X + cell.Width + around), Math.Min(height, cell.Y + cell.Height + around));
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (back.B, back.G, back.R, 255);

        void Paste(Int32Rect part, double middle, int x)
        {
            var y = margin + (int)Math.Round(part.Y - middle - above);
            for (var row = 0; row < part.Height; row++)
                Buffer.BlockCopy(bgra, ((part.Y + row) * width + part.X) * 4, pixels, ((y + row) * w + x) * 4, part.Width * 4);
        }

        var at = margin;
        for (var i = 0; i < anchors; i++, at += anchor.Width + gap)
            Paste(anchor, anchorMiddle, at);
        Paste(cell, cellMiddle, at);
        return new Strip(pixels, w, h, at - gap / 2.0, at + cell.Width + gap / 2.0);
    }

    /// <summary>
    /// O texto em que duas leituras concordam (os espaços não contam) e que combina com a coluna, ou null.
    /// <paramref name="column"/> são as outras células dela, sem a primeira linha; numa célula do cabeçalho, nenhuma.
    /// </summary>
    public static string? Agree(IReadOnlyList<string> readings, IReadOnlyCollection<string> column) =>
        readings.Where(r => r.Length > 0 && Fits(r, column)).GroupBy(Plain).FirstOrDefault(g => g.Count() > 1)?.First();

    /// <summary>
    /// Trocas comuns do OCR que duas leituras repetem: o "%" vira "96", o "€" some e o "0" vira "O". Numa coluna com um
    /// desses símbolos o texto tem de trazer um; numa em que outro número também termina em "96", nenhum dos dois
    /// merece confiança; e numa sem letra nenhuma ele não pode ter letras.
    /// </summary>
    private static bool Fits(string text, IReadOnlyCollection<string> column)
    {
        var symbols = column.SelectMany(c => c).Where(Symbols.Contains).ToHashSet();
        if (symbols.Count > 0 && !text.Any(symbols.Contains))
            return false;
        if (LikePercent(text) && column.Any(LikePercent))
            return false;
        return column.Count == 0 || !text.Any(char.IsLetter) || column.Any(c => c.Any(char.IsLetter));
    }

    private static bool LikePercent(string text) => text.Length > 2 && text.EndsWith("96", StringComparison.Ordinal) && text.All(char.IsDigit);

    private static string Plain(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>A cor que mais aparece no retângulo (5 bits por canal, para os tons quase iguais contarem juntos).</summary>
    private (byte B, byte G, byte R) Background(int left, int top, int right, int bottom)
    {
        var counts = new Dictionary<int, (int Count, int Index)>();
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var i = (y * width + x) * 4;
                var key = bgra[i] >> 3 | (bgra[i + 1] >> 3) << 5 | (bgra[i + 2] >> 3) << 10;
                counts[key] = (counts.GetValueOrDefault(key).Count + 1, i);
            }
        }
        var at = counts.Values.MaxBy(c => c.Count).Index;
        return (bgra[at], bgra[at + 1], bgra[at + 2]);
    }
}
