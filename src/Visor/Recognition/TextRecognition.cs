using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using ZXing;
using ZXing.Common;

namespace Visor.Recognition;

/// <summary>Uma linha lida pelo OCR e o retângulo que as palavras dela ocupam na imagem.</summary>
internal readonly record struct OcrLineBox(string Text, System.Windows.Rect Box);

/// <summary>Com que dicionário o OCR lê. O automático lê em português e, se o texto for inglês, relê em inglês.</summary>
internal enum OcrLanguage
{
    Auto,
    Portuguese,
    English,
}

/// <summary>
/// Texto e códigos numa imagem. O OCR é o do próprio Windows (offline, nos idiomas instalados:
/// português e inglês, se instalados, escolhidos pelo texto); os códigos (QR, Data Matrix etc.) são lidos pelo ZXing.
/// </summary>
internal static class TextRecognition
{
    private const int UpscaleBelow = 2000; // prints de tela têm letra pequena; ampliar 2× melhora o OCR

    /// <param name="joinLines">Junta as linhas quebradas no meio da frase (ver <see cref="Reflow"/>).</param>
    /// <param name="language">Português, inglês ou automático (ver <see cref="LooksEnglish"/>). Sem o idioma pedido instalado, usa o outro.</param>
    public static async Task<string> RecognizeAsync(BitmapSource bitmap, bool joinLines = false, OcrLanguage language = OcrLanguage.Auto)
    {
        var (result, _, _) = await ReadAsync(bitmap, language);
        if (!joinLines)
            return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text));
        var lines = new List<OcrLineBox>();
        foreach (var line in result.Lines)
        {
            var box = System.Windows.Rect.Empty;
            foreach (var word in line.Words)
                box.Union(BoxOf(word));
            if (!box.IsEmpty)
                lines.Add(new OcrLineBox(line.Text, box));
        }
        return Reflow(lines);
    }

    /// <summary>
    /// O texto como tabela, com as colunas montadas pela posição das palavras (<see cref="TableLayout"/>). As células
    /// que o OCR pulou são relidas uma a uma (<see cref="CellReader"/>).
    /// </summary>
    public static async Task<OcrTable> RecognizeTableAsync(BitmapSource bitmap, OcrLanguage language = OcrLanguage.Auto)
    {
        var (result, engine, scale) = await ReadAsync(bitmap, language);
        var grid = TableLayout.Arrange(result.Lines.SelectMany(line => line.Words).Select(word =>
        {
            var box = BoxOf(word);
            box.Scale(1 / scale, 1 / scale);
            return new OcrWordBox(word.Text, box);
        }));
        return grid.Table.IsTable ? await Task.Run(() => FillEmptyAsync(bitmap, grid, engine)) : grid.Table;
    }

    private static async Task<OcrTable> FillEmptyAsync(BitmapSource bitmap, TableGrid grid, OcrEngine engine)
    {
        var empty = grid.Empty(bitmap.PixelWidth).ToList();
        if (empty.Count == 0)
            return grid.Table;
        var (pixels, width, height) = ToBgra(bitmap);
        var reader = new CellReader(pixels, width, height);
        var written = empty.Select(cell => (Cell: cell, Ink: reader.InkIn(cell.Area, grid.Letter)))
            .Where(c => c.Ink is not null).Select(c => (c.Cell, Ink: c.Ink!.Value)).ToList();
        if (written.Count is 0 or > CellReader.MaxCells)
            return grid.Table with { Unread = written.Count };

        var rows = grid.Table.Rows.Select(row => row.ToArray()).ToArray();
        var unread = 0;
        foreach (var (cell, ink) in written)
        {
            if (AnchorFor(grid, cell.Row) is not var (row, column) || reader.InkIn(Around(grid.Boxes[row][column]), grid.Letter) is not { } anchor)
            {
                unread++;
                continue;
            }
            string[] others = cell.Row == 0 ? [] : [.. grid.Table.Rows.Skip(1).Select(r => r[cell.Column]).Where(text => text.Length > 0)];
            var readings = new List<string>();
            string? agreed = null;
            foreach (var (anchors, zoom) in CellReader.Readings)
            {
                var strip = reader.Compose(anchor, Middle(grid.Lines[row]), ink, Middle(grid.Lines[cell.Row]), anchors);
                readings.Add(await ReadStripAsync(engine, strip, zoom * Math.Min(1, UsualLetter / grid.Letter)));
                if ((agreed = CellReader.Agree(readings, others)) is not null)
                    break;
            }
            if (agreed is null)
                unread++;
            else
                rows[cell.Row][cell.Column] = agreed;
        }
        return new OcrTable(rows) { Unread = unread };

        static double Middle((double Top, double Bottom) line) => (line.Top + line.Bottom) / 2;

        System.Windows.Rect Around(System.Windows.Rect box)
        {
            box.Inflate(1, grid.Letter * 0.25);
            return box;
        }
    }

    private const double UsualLetter = 16; // altura, em pixels, até a qual as ampliações do CellReader valem inteiras

    /// <summary>A célula que serve de âncora: um texto com letras e não muito comprido, da mesma linha se houver.</summary>
    private static (int Row, int Column)? AnchorFor(TableGrid grid, int row)
    {
        var cells = grid.Table.Rows.SelectMany((texts, r) => texts.Select((text, c) => (Text: text, Row: r, Column: c))).Where(c => c.Text.Length > 0).ToList();
        var words = cells.Where(c => c.Text.Count(char.IsLetter) is >= 4 and <= 30).ToList();
        return (words.Count > 0 ? words : cells)
            .OrderByDescending(c => c.Row == row).ThenByDescending(c => c.Text.Count(char.IsLetter)).ThenByDescending(c => c.Text.Length)
            .Select(c => ((int, int)?)(c.Row, c.Column)).FirstOrDefault();
    }

    /// <summary>O que o OCR leu no lugar da célula, numa linha montada pelo <see cref="CellReader"/>.</summary>
    private static async Task<string> ReadStripAsync(OcrEngine engine, CellReader.Strip strip, double scale)
    {
        scale = Math.Min(scale, (double)OcrEngine.MaxImageDimension / Math.Max(strip.Width, strip.Height));
        var image = BitmapSource.Create(strip.Width, strip.Height, 96, 96, PixelFormats.Bgra32, null, strip.Pixels, strip.Width * 4);
        var (pixels, width, height) = ToBgra(new TransformedBitmap(image, new ScaleTransform(scale, scale)));
        using var software = SoftwareBitmap.CreateCopyFromBuffer(
            CryptographicBuffer.CreateFromByteArray(pixels), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(software);
        return string.Join(' ', result.Lines.SelectMany(line => line.Words).Select(word => (word.Text, Box: BoxOf(word)))
            .Where(word => (word.Box.X + word.Box.Width / 2) / scale is var middle && middle >= strip.From && middle <= strip.To)
            .OrderBy(word => word.Box.X).Select(word => word.Text));
    }

    private static System.Windows.Rect BoxOf(OcrWord word) =>
        new(word.BoundingRect.X, word.BoundingRect.Y, word.BoundingRect.Width, word.BoundingRect.Height);

    /// <summary>O que foi lido, com que idioma e em que ampliação (as posições das palavras vêm nela).</summary>
    private static async Task<(OcrResult Result, OcrEngine Engine, double Scale)> ReadAsync(BitmapSource bitmap, OcrLanguage language)
    {
        var portuguese = Engine("pt");
        var english = Engine("en");
        var engine = (language == OcrLanguage.English ? english ?? portuguese : portuguese ?? english)
            ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Nenhum idioma com OCR instalado no Windows");
        var (pixels, width, height) = await Task.Run(() => PrepareForOcr(bitmap));
        using var software = SoftwareBitmap.CreateCopyFromBuffer(
            CryptographicBuffer.CreateFromByteArray(pixels), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(software);
        // O dicionário do português troca palavras em inglês ("Hello" vira "Helio"): texto em inglês é lido de novo.
        if (language == OcrLanguage.Auto && english is not null && engine != english && LooksEnglish(result.Text))
            (engine, result) = (english, await english.RecognizeAsync(software));
        return (result, engine, (double)width / bitmap.PixelWidth);
    }

    /// <summary>
    /// Junta numa frase só as linhas que o texto original quebrou por falta de espaço, como num
    /// parágrafo de PDF ou slide. Uma linha continua na seguinte quando ela vai até perto da margem
    /// direita do bloco, a seguinte vem logo embaixo (sem o espaço de um parágrafo novo) e não começa
    /// um item de lista. Linhas curtas (títulos, o fim de um parágrafo, itens de menu) ficam como estão.
    /// "pa-" + "lavra" vira "palavra".
    /// </summary>
    internal static string Reflow(IReadOnlyList<OcrLineBox> lines)
    {
        if (lines.Count == 0)
            return "";
        var right = lines.Max(l => l.Box.Right);
        var width = Math.Max(1, right - lines.Min(l => l.Box.Left));
        var heights = lines.Select(l => l.Box.Height).Order().ToArray();
        var height = Math.Max(1, heights[heights.Length / 2]);
        var text = new System.Text.StringBuilder(lines[0].Text);
        for (var i = 1; i < lines.Count; i++)
        {
            var (previous, line) = (lines[i - 1], lines[i]);
            var gap = line.Box.Top - previous.Box.Bottom;
            var continues = previous.Box.Right >= right - width * 0.2  // a de cima chega perto da margem direita
                && gap > -height * 0.5 && gap < height * 0.8           // logo embaixo, sem espaço de parágrafo (nem outra coluna)
                && !StartsListItem(line.Text);
            if (!continues)
            {
                text.Append(Environment.NewLine).Append(line.Text);
            }
            else if (previous.Text.Length > 1 && previous.Text[^1] is ('-' or '‐') && char.IsLetter(previous.Text[^2])
                && line.Text.Length > 0 && char.IsLower(line.Text[0]))
            {
                text.Length--; // palavra partida com hífen no fim da linha
                text.Append(line.Text);
            }
            else
            {
                text.Append(' ').Append(line.Text);
            }
        }
        return text.ToString();
    }

    /// <summary>O OCR de um idioma instalado no Windows ("pt", "en"), ou null.</summary>
    private static OcrEngine? Engine(string prefix) =>
        OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } found
            ? OcrEngine.TryCreateFromLanguage(found)
            : null;

    /// <summary>Há algum idioma com OCR instalado no Windows.</summary>
    public static bool IsAvailable => OcrEngine.AvailableRecognizerLanguages.Count > 0;

    /// <summary>O inglês está instalado para o OCR.</summary>
    public static bool HasEnglish => OcrEngine.AvailableRecognizerLanguages.Any(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));

    // Palavras curtas e frequentes que só existem num dos dois idiomas ("a", "as", "do", "no" e "me" ficam de fora: existem nos dois).
    private static readonly HashSet<string> EnglishWords =
    [
        "the", "of", "and", "to", "in", "is", "that", "for", "it", "with", "was", "on", "are", "be", "by", "this", "from", "or",
        "an", "at", "which", "not", "have", "has", "were", "but", "can", "their", "these", "been", "we", "you", "your", "they",
        "there", "what", "when", "will", "would", "should", "may", "after", "before", "than", "into", "about", "patients", "patient",
        "between", "during", "without", "also", "other", "more", "most", "such", "only", "its", "our", "who", "how", "if",
    ];

    private static readonly HashSet<string> PortugueseWords =
    [
        "de", "que", "e", "o", "da", "em", "um", "para", "com", "não", "uma", "os", "na", "por", "mais", "dos", "como", "mas",
        "ao", "das", "à", "seu", "sua", "ou", "ser", "quando", "muito", "há", "nos", "já", "está", "também", "só", "pelo", "pela",
        "até", "isso", "entre", "depois", "sem", "mesmo", "aos", "seus", "quem", "nas", "esse", "eles", "você", "essa", "nem",
        "suas", "às", "qual", "este", "esta", "são", "é", "foi", "pode", "paciente", "pacientes", "após", "durante", "sobre",
    ];

    /// <summary>
    /// O texto é inglês? Conta as palavras frequentes de cada idioma: precisa de pelo menos duas do inglês
    /// e o dobro das do português (texto em português com termos em inglês continua português).
    /// </summary>
    internal static bool LooksEnglish(string text)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant(), @"\p{L}+").Select(m => m.Value).ToArray();
        int english = words.Count(EnglishWords.Contains), portuguese = words.Count(PortugueseWords.Contains);
        return english >= 2 && english > 2 * portuguese;
    }

    /// <summary>"• item", "- item", "1. item", "2) item", "a) item".</summary>
    private static bool StartsListItem(string line) =>
        System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*([•·▪‣◦●○■□►▶✓✔*\-–—]|\d{1,3}[.)]|[a-zA-Z]\))\s");

    /// <summary>Conteúdo do primeiro código (QR, Data Matrix, Aztec, PDF417) na imagem, ou null.</summary>
    public static string? ReadCode(BitmapSource bitmap)
    {
        var (pixels, width, height) = ToBgra(bitmap);
        var reader = new BarcodeReaderGeneric
        {
            // Sem girar: os detectores de QR, Data Matrix e Aztec acham o código em qualquer posição (e o de PDF417,
            // de ponta-cabeça). Girando, sem código na área (o caso comum do OCR) a busca completa rodava 4 vezes,
            // com uma cópia girada da imagem a cada vez, antes de o OCR começar.
            AutoRotate = false,
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = [BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.AZTEC, BarcodeFormat.PDF_417],
            },
        };
        return reader.Decode(new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
    }

    private static (byte[] Pixels, int Width, int Height) PrepareForOcr(BitmapSource bitmap)
    {
        var largest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
        double scale = largest < UpscaleBelow ? 2 : 1;
        // O OCR do Windows recusa imagens maiores que MaxImageDimension (10000 px).
        scale = Math.Min(scale, (double)OcrEngine.MaxImageDimension / largest);
        var source = scale == 1 ? bitmap : new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        return ToBgra(source);
    }

    private static (byte[] Pixels, int Width, int Height) ToBgra(BitmapSource bitmap)
    {
        var converted = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth, height = converted.PixelHeight;
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);
        return (pixels, width, height);
    }
}
