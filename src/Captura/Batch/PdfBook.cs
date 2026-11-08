using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using static System.FormattableString;

namespace Captura.Batch;

/// <summary>Opções do "Juntar em PDF": página A4 (ou do tamanho da imagem), margem, modo documento, lado maior (0 = sem reduzir) e qualidade.</summary>
internal sealed record PdfOptions(bool A4 = true, bool Margin = true, bool Document = false, int MaxSide = 2560, int Quality = 80);

/// <summary>Quantas páginas o PDF ficou e as imagens que não deu para ler (ficaram de fora).</summary>
internal sealed record PdfResult(int Pages, IReadOnlyList<(string File, Exception Error)> Failed);

/// <summary>
/// Junta imagens num PDF, uma por página, na ordem dada. O PDF é escrito à mão (é texto com as
/// imagens dentro; não precisa de biblioteca): JPEG que não precisa mudar entra do jeito que está,
/// sem perder nada; PNG e prints entram sem perda, compactados como no PNG; o resto vira JPEG.
/// Precisa de thread STA (redimensionar usa o WPF).
/// </summary>
internal static class PdfBook
{
    private const double A4Width = 595.28, A4Height = 841.89; // em pontos (1/72 de polegada)
    private const double MarginPoints = 28.35;                  // 1 cm
    private const double NaturalScale = 0.75;                    // 96 dpi: imagem pequena fica do tamanho que tem na tela, sem ampliar
    private const double MaxPagePoints = 14400;                  // maior página que o Acrobat abre (200 polegadas)

    private static readonly HashSet<string> Lossless = new(StringComparer.OrdinalIgnoreCase) { ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".ico" };

    /// <summary>Uma imagem pronta para entrar no PDF: os bytes já no formato do filtro (JPEG ou zlib).</summary>
    private sealed record PageImage(int Width, int Height, int Colors, string Filter, byte[] Data);

    public static PdfResult Create(IReadOnlyList<string> files, Stream output, string title, PdfOptions options,
        Action<int>? progress = null, CancellationToken cancel = default)
    {
        var pdf = new PdfWriter(output);
        int catalog = pdf.Reserve(), pages = pdf.Reserve();
        var kids = new List<int>();
        var failed = new List<(string, Exception)>();
        for (var i = 0; i < files.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                foreach (var image in Prepare(files[i], options)) // um TIFF de várias páginas vira várias páginas
                    kids.Add(WritePage(pdf, pages, image, options));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                or FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                failed.Add((files[i], ex)); // imagem ilegível fica de fora; as outras entram
            }
            progress?.Invoke(i + 1);
        }
        if (kids.Count == 0)
            throw new InvalidOperationException("Nenhuma das imagens pôde ser lida.");

        pdf.WriteObject(pages, $"<< /Type /Pages /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] /Count {kids.Count} >>");
        pdf.WriteObject(catalog, $"<< /Type /Catalog /Pages {pages} 0 R >>");
        var info = pdf.Reserve();
        pdf.WriteObject(info, $"<< /Producer ({Infrastructure.AppInfo.Name}) /Title {PdfWriter.Text(title)} /CreationDate {PdfWriter.Date(DateTimeOffset.Now)} >>");
        pdf.Finish(catalog, info);
        return new PdfResult(kids.Count, failed);
    }

    private static IEnumerable<PageImage> Prepare(string path, PdfOptions options)
    {
        // JPEG de pé que já cabe no tamanho pedido: a imagem entra sem recomprimir, mas sem os metadados
        // (GPS, câmera, miniatura) e sem o que vem depois do fim dela (o vídeo das fotos com movimento):
        // o PDF é o arquivo que vai para outras pessoas.
        if (ImageFiles.IsJpeg(path) && !options.Document)
        {
            var bytes = File.ReadAllBytes(path);
            if (ImageFiles.JpegFrame(bytes) is { Components: 1 or 3 } frame
                && (options.MaxSide <= 0 || Math.Max(frame.Width, frame.Height) <= options.MaxSide)
                && ImageFiles.Orientation(ImageFiles.MetadataOf(path)) == 1)
            {
                yield return new PageImage(frame.Width, frame.Height, frame.Components, "/DCTDecode",
                    ImageFiles.ImageOnly(bytes) ?? ImageFiles.WithoutLocation(bytes) ?? bytes);
                yield break;
            }
        }

        var loaded = ImageFiles.Load(path);
        yield return Page(loaded.Pixels, path, options);
        // Documento escaneado em TIFF de várias páginas: todas entram, na ordem (antes só a primeira, calada).
        if (loaded.Pages > 1)
        {
            foreach (var page in ImageFiles.OtherPages(path))
                yield return Page(page, path, options);
        }
    }

    private static PageImage Page(ImagePixels image, string path, PdfOptions options)
    {
        var pixels = ImageBatch.Fit(image, options.MaxSide);
        if (options.Document)
            pixels = new Adjustments(Document: true).Apply(pixels);
        var gray = options.Document || IsGray(pixels);
        var samples = Flatten(pixels, gray);
        return Lossless.Contains(Path.GetExtension(path)) && !options.Document
            ? Deflate(samples, pixels.Width, pixels.Height, gray ? 1 : 3)
            : Jpeg(samples, pixels.Width, pixels.Height, gray, options.Quality);
    }

    /// <summary>Escreve a página: a imagem centralizada, inteira, no A4 (deitado se ela é larga) ou numa página do tamanho dela.</summary>
    private static int WritePage(PdfWriter pdf, int parent, PageImage image, PdfOptions options)
    {
        double width, height, scale;
        if (options.A4)
        {
            var landscape = image.Width > image.Height;
            (width, height) = landscape ? (A4Height, A4Width) : (A4Width, A4Height);
            var margin = options.Margin ? MarginPoints : 0;
            scale = Math.Min(NaturalScale, Math.Min((width - 2 * margin) / image.Width, (height - 2 * margin) / image.Height));
        }
        else
        {
            scale = Math.Min(NaturalScale, MaxPagePoints / Math.Max(image.Width, image.Height));
            (width, height) = (image.Width * scale, image.Height * scale);
        }
        double w = image.Width * scale, h = image.Height * scale;

        int page = pdf.Reserve(), content = pdf.Reserve(), picture = pdf.Reserve();
        var colors = image.Colors == 1 ? "/DeviceGray" : "/DeviceRGB";
        var parameters = image.Filter == "/FlateDecode"
            ? $" /DecodeParms << /Predictor 15 /Colors {image.Colors} /BitsPerComponent 8 /Columns {image.Width} >>"
            : "";
        pdf.WriteStream(picture, $"/Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /ColorSpace {colors} /BitsPerComponent 8 /Filter {image.Filter}{parameters}", image.Data);
        pdf.WriteStream(content, "", Encoding.ASCII.GetBytes(Invariant($"q {w:0.###} 0 0 {h:0.###} {(width - w) / 2:0.###} {(height - h) / 2:0.###} cm /Im0 Do Q")));
        pdf.WriteObject(page, Invariant($"<< /Type /Page /Parent {parent} 0 R /MediaBox [0 0 {width:0.##} {height:0.##}] /Resources << /XObject << /Im0 {picture} 0 R >> >> /Contents {content} 0 R >>"));
        return page;
    }

    private static bool IsGray(ImagePixels pixels)
    {
        var bgra = pixels.Bgra;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i] != bgra[i + 1] || bgra[i + 1] != bgra[i + 2])
                return false;
        }
        return true;
    }

    /// <summary>Os pixels em RGB (ou só cinza), com o que é transparente sobre fundo branco.</summary>
    private static byte[] Flatten(ImagePixels pixels, bool gray)
    {
        var bgra = pixels.Bgra;
        var channels = gray ? 1 : 3;
        var output = new byte[pixels.Width * pixels.Height * channels];
        for (int i = 0, o = 0; i < bgra.Length; i += 4, o += channels)
        {
            var alpha = pixels.HasAlpha ? bgra[i + 3] : 255;
            if (gray)
            {
                output[o] = OnWhite(bgra[i + 1], alpha);
                continue;
            }
            output[o] = OnWhite(bgra[i + 2], alpha);
            output[o + 1] = OnWhite(bgra[i + 1], alpha);
            output[o + 2] = OnWhite(bgra[i], alpha);
        }
        return output;
    }

    private static byte OnWhite(byte value, int alpha) => (byte)((value * alpha + 255 * (255 - alpha) + 127) / 255);

    /// <summary>
    /// Compactação sem perda igual à do PNG: cada linha vira a diferença para os vizinhos (o filtro
    /// que der números menores) e depois zlib. O leitor de PDF desfaz pelo /Predictor 15.
    /// </summary>
    private static PageImage Deflate(byte[] samples, int width, int height, int colors)
    {
        var stride = width * colors;
        var none = new byte[stride];
        // Filtros do PNG: 0 nenhum, 1 esquerda, 2 cima, 4 Paeth (o 3, média, quase nunca ganha).
        byte[] types = [0, 1, 2, 4];
        var rows = types.Select(_ => new byte[stride + 1]).ToArray();
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                var current = samples.AsSpan(y * stride, stride);
                var previous = y > 0 ? samples.AsSpan((y - 1) * stride, stride) : none;
                var best = 0;
                var bestScore = long.MaxValue;
                for (var f = 0; f < types.Length; f++)
                {
                    var row = rows[f];
                    row[0] = types[f];
                    long score = 0;
                    for (var x = 0; x < stride; x++)
                    {
                        int a = x >= colors ? current[x - colors] : 0, b = previous[x], c = x >= colors ? previous[x - colors] : 0;
                        var predicted = types[f] switch
                        {
                            1 => a,
                            2 => b,
                            4 => Paeth(a, b, c),
                            _ => 0,
                        };
                        var value = (byte)(current[x] - predicted);
                        row[x + 1] = value;
                        score += Math.Abs((int)(sbyte)value); // em int: o Abs de sbyte estoura no -128
                    }
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = f;
                    }
                }
                zlib.Write(rows[best]);
            }
        }
        return new PageImage(width, height, colors, "/FlateDecode", buffer.ToArray());
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static PageImage Jpeg(byte[] samples, int width, int height, bool gray, int quality)
    {
        BitmapSource source = BitmapSource.Create(width, height, 96, 96, gray ? PixelFormats.Gray8 : PixelFormats.Rgb24, null, samples, width * (gray ? 1 : 3));
        if (!gray)
            source = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0); // o codificador de JPEG do Windows quer BGR
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new PageImage(width, height, gray ? 1 : 3, "/DCTDecode", stream.ToArray());
    }
}

/// <summary>Escreve os objetos de um PDF e, no fim, a tabela com a posição de cada um no arquivo (o "xref").</summary>
internal sealed class PdfWriter
{
    private readonly Stream _stream;
    private readonly List<long> _offsets = [];

    public PdfWriter(Stream stream)
    {
        _stream = stream;
        Write("%PDF-1.4\n%âãÏÓ\n"); // a 2ª linha avisa que o arquivo tem dados binários
    }

    /// <summary>Separa o número do próximo objeto (começa em 1), para ele ser citado antes de ser escrito.</summary>
    public int Reserve()
    {
        _offsets.Add(-1);
        return _offsets.Count;
    }

    public void WriteObject(int number, string body)
    {
        Begin(number);
        Write(body);
        Write("\nendobj\n");
    }

    public void WriteStream(int number, string dictionary, ReadOnlySpan<byte> data)
    {
        Begin(number);
        Write($"<< {dictionary} /Length {data.Length} >>\nstream\n");
        _stream.Write(data);
        Write("\nendstream\nendobj\n");
    }

    public void Finish(int root, int info)
    {
        if (_offsets.Contains(-1))
            throw new InvalidOperationException("Objeto do PDF reservado e não escrito");
        var start = _stream.Position;
        var table = new StringBuilder(Invariant($"xref\n0 {_offsets.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in _offsets)
            table.Append(Invariant($"{offset:D10} 00000 n \n"));
        table.Append(Invariant($"trailer\n<< /Size {_offsets.Count + 1} /Root {root} 0 R /Info {info} 0 R >>\nstartxref\n{start}\n%%EOF\n"));
        Write(table.ToString());
        _stream.Flush();
    }

    /// <summary>Texto com acentos para o PDF: UTF-16 em hexadecimal, com a marca de ordem dos bytes.</summary>
    public static string Text(string value) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";

    /// <summary>Data no formato do PDF: (D:20261102143000-03'00').</summary>
    public static string Date(DateTimeOffset when)
    {
        var offset = when.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        return Invariant($"(D:{when:yyyyMMddHHmmss}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}')");
    }

    private void Begin(int number)
    {
        _offsets[number - 1] = _stream.Position;
        Write(Invariant($"{number} 0 obj\n"));
    }

    private void Write(string text) => _stream.Write(Encoding.Latin1.GetBytes(text));
}
