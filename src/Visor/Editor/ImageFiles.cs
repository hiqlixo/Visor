using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Infrastructure;
using Visor.Native;
using Visor.Output;

namespace Visor.Editor;

/// <summary>Um arquivo de imagem já decodificado e de pé (orientação da câmera aplicada); GIFs animados trazem os quadros.</summary>
/// <param name="Pages">Páginas de um TIFF (o editor mostra só a primeira e, com mais de uma, nunca grava por cima).</param>
internal sealed record LoadedImage(string Path, ImagePixels Pixels, BitmapMetadata? Metadata, GifAnimation? Animation = null, int Pages = 1);

/// <summary>
/// Abrir, listar e gravar arquivos de imagem para o editor. A leitura usa os decodificadores
/// do Windows (WIC): além de PNG, JPEG, BMP, GIF, TIFF e ICO, abre WebP, HEIC, AVIF e JPEG XL
/// quando as extensões da Microsoft Store estão instaladas.
/// </summary>
internal static class ImageFiles
{
    /// <summary>Extensões que o editor abre e percorre com ← e →.</summary>
    public static readonly string[] Extensions =
    [
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff",
        ".ico", ".webp", ".heic", ".heif", ".avif", ".jxl", ".jxr", ".wdp",
    ];

    private static readonly HashSet<string> Known = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static string OpenFilter { get; } =
        $"Imagens|{string.Join(';', Extensions.Select(e => "*" + e))}|Todos os arquivos|*.*";

    public static bool IsImage(string path) => Known.Contains(System.IO.Path.GetExtension(path));

    /// <summary>Formatos em que o "Salvar" consegue gravar por cima (o WIC só lê WebP, HEIC etc.).</summary>
    public static bool CanSave(string path) => IsJpeg(path) ||
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".bmp" or ".tif" or ".tiff";

    public static bool IsJpeg(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".jfif";

    /// <summary>
    /// Decodifica o primeiro quadro e põe a foto de pé; de um GIF animado, monta todos os quadros.
    /// Pode rodar fora da thread da interface.
    /// </summary>
    public static LoadedImage Load(string path)
    {
        var decoder = DecodeAny(path);
        var frame = decoder.Frames[0];
        var metadata = ReadMetadata(frame);
        if (decoder is GifBitmapDecoder && GifAnimation.TryCreate(decoder, path) is { } animation)
            return new LoadedImage(path, animation.Frame(0), metadata, animation);
        var pages = decoder is TiffBitmapDecoder ? decoder.Frames.Count : 1;
        return new LoadedImage(path, Orient(ImagePixels.From(frame), Orientation(metadata)), metadata, Pages: pages);
    }

    /// <summary>Só os metadados do arquivo (data, câmera, GPS), sem montar a imagem.</summary>
    public static BitmapMetadata? MetadataOf(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad).Frames[0];
        return ReadMetadata(frame);
    }

    private static BitmapDecoder DecodeAny(string path)
    {
        try
        {
            return Decode(path, BitmapCreateOptions.None);
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException))
        {
            // Perfil de cor quebrado derruba a conversão de cores; sem ele, a imagem ainda abre.
            return Decode(path, BitmapCreateOptions.IgnoreColorProfile);
        }
    }

    private static BitmapDecoder Decode(string path, BitmapCreateOptions options)
    {
        // Stream em vez de Uri: nomes com "#" ou "%" quebram a Uri. OnLoad lê tudo e solta o
        // arquivo, para o "Salvar" poder sobrescrevê-lo.
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, options, BitmapCacheOption.OnLoad);
        decoder.Frames[0].Freeze();
        return decoder;
    }

    /// <summary>
    /// Aplica a orientação EXIF (1 a 8). Celulares gravam a foto "deitada" e anotam como girar;
    /// sem isso, fotos em pé abririam de lado.
    /// </summary>
    public static ImagePixels Orient(ImagePixels pixels, int orientation) => orientation switch
    {
        2 => pixels.Flip(horizontal: true),
        3 => pixels.Flip(horizontal: true).Flip(horizontal: false),
        4 => pixels.Flip(horizontal: false),
        5 => pixels.Rotate(clockwise: true).Flip(horizontal: true),
        6 => pixels.Rotate(clockwise: true),
        7 => pixels.Rotate(clockwise: true).Flip(horizontal: false),
        8 => pixels.Rotate(clockwise: false),
        _ => pixels,
    };

    /// <summary>A mesma transformação de <see cref="Orient"/>, só o giro e o espelho, para compor orientações.</summary>
    public static Matrix OrientationMatrix(int orientation)
    {
        Matrix clockwise = new(0, 1, -1, 0, 0, 0), counterclockwise = new(0, -1, 1, 0, 0, 0);
        Matrix horizontal = new(-1, 0, 0, 1, 0, 0), vertical = new(1, 0, 0, -1, 0, 0);
        return orientation switch
        {
            2 => horizontal,
            3 => horizontal * vertical,
            4 => vertical,
            5 => clockwise * horizontal,
            6 => clockwise,
            7 => clockwise * vertical,
            8 => counterclockwise,
            _ => Matrix.Identity,
        };
    }

    /// <summary>A orientação EXIF de uma foto que tinha <paramref name="orientation"/> e foi girada ou espelhada por <paramref name="turn"/>.</summary>
    public static int Combine(int orientation, Matrix turn)
    {
        var target = OrientationMatrix(orientation) * turn;
        for (var candidate = 1; candidate <= 8; candidate++)
        {
            if (OrientationMatrix(candidate) == target)
                return candidate;
        }
        return 1;
    }

    /// <summary>
    /// O mesmo JPEG com outra marcação de orientação, sem recodificar a imagem: girar ou espelhar
    /// assim não perde qualidade nenhuma (e os pixels, a data e a câmera ficam intactos). Null quando
    /// não dá (EXIF sem o campo de orientação, arquivo estranho); aí o jeito é recodificar.
    /// </summary>
    public static byte[]? WithOrientation(byte[] jpeg, int orientation)
    {
        if (Segments(jpeg) is not { } segments)
            return null;
        var output = (byte[])jpeg.Clone();
        bool hasExif = false, changed = false;
        foreach (var (marker, start, length) in segments)
        {
            var segment = output.AsSpan(start, length);
            if (marker == 0xE1 && segment.StartsWith(ExifHeader))
            {
                hasExif = true;
                changed |= SetExifOrientation(segment[ExifHeader.Length..], orientation);
            }
            else if (marker == 0xE1 && segment.StartsWith(XmpHeader))
            {
                SetXmpOrientation(segment, orientation); // alguns programas leem a do XMP
            }
        }
        if (changed)
            return output;
        return hasExif ? null : InsertExif(output, orientation);
    }

    /// <summary>
    /// O mesmo JPEG sem o lugar onde a foto foi tirada (o GPS do EXIF e do XMP), sem recodificar:
    /// a foto, a data e a câmera ficam. Null se o arquivo não tem localização.
    /// </summary>
    public static byte[]? WithoutLocation(byte[] jpeg)
    {
        if (Segments(jpeg) is not { } segments)
            return null;
        var output = (byte[])jpeg.Clone();
        var removed = false;
        foreach (var (marker, start, length) in segments)
        {
            var segment = output.AsSpan(start, length);
            if (marker == 0xE1 && segment.StartsWith(ExifHeader))
                removed |= RemoveExifGps(segment[ExifHeader.Length..]);
            else if (marker == 0xE1 && segment.StartsWith(XmpHeader))
                removed |= BlankXmpGps(segment);
        }
        return removed ? output : null;
    }

    /// <summary>
    /// O JPEG só com o que serve para mostrar a imagem, para entrar num PDF sem recomprimir: sem EXIF e XMP
    /// (o GPS, o número de série da câmera, a miniatura), sem IPTC e comentários, e sem o que vem depois do
    /// fim da imagem (o vídeo das "fotos com movimento" dos celulares). Ficam as tabelas, o quadro, o APP0
    /// (JFIF), o APP2 (perfil de cor) e o APP14 (Adobe, que diz como ler as cores). Null se a estrutura é estranha.
    /// </summary>
    public static byte[]? ImageOnly(byte[] jpeg)
    {
        if (Segments(jpeg) is not { } segments)
            return null;
        var scan = segments.Count > 0 ? segments[^1].Start + segments[^1].Length : 2;
        while (scan + 1 < jpeg.Length && jpeg[scan] == 0xFF && jpeg[scan + 1] == 0xFF)
            scan++; // bytes de preenchimento antes do início da imagem
        if (scan + 1 >= jpeg.Length || jpeg[scan] != 0xFF || jpeg[scan + 1] != 0xDA || ImageEnd(jpeg, scan) is not { } end)
            return null;
        using var output = new MemoryStream(end);
        output.Write([0xFF, 0xD8]);
        foreach (var (marker, start, length) in segments)
        {
            if (marker is 0xE1 or (>= 0xE3 and <= 0xED) or 0xEF or 0xFE)
                continue;
            output.Write(jpeg, start - 4, length + 4);
        }
        output.Write(jpeg, scan, end - scan);
        return output.ToArray();
    }

    /// <summary>
    /// Onde a imagem termina (logo depois do marcador de fim), lendo a partir do primeiro SOS. Nos dados
    /// comprimidos todo 0xFF vem seguido de 0x00 ou de um reinício; outros marcadores (as varreduras do
    /// JPEG progressivo) são blocos com tamanho, pulados inteiros. Null se o fim não aparece.
    /// </summary>
    private static int? ImageEnd(byte[] jpeg, int scan)
    {
        var pos = scan;
        while (pos + 1 < jpeg.Length)
        {
            if (jpeg[pos] != 0xFF)
            {
                pos++;
                continue;
            }
            var marker = jpeg[pos + 1];
            if (marker == 0xD9)
                return pos + 2;
            if (marker == 0xFF)
            {
                pos++; // preenchimento
                continue;
            }
            if (marker is 0x00 or (>= 0xD0 and <= 0xD7))
            {
                pos += 2;
                continue;
            }
            if (pos + 4 > jpeg.Length)
                return null;
            pos += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(pos + 2));
        }
        return null;
    }

    /// <summary>As páginas de um TIFF depois da primeira (que vem no <see cref="Load"/>), cada uma de pé.</summary>
    public static IEnumerable<ImagePixels> OtherPages(string path)
    {
        var decoder = DecodeAny(path);
        for (var i = 1; i < decoder.Frames.Count; i++)
        {
            var frame = decoder.Frames[i];
            yield return Orient(ImagePixels.From(frame), Orientation(ReadMetadata(frame)));
        }
    }

    /// <summary>Os blocos de metadados do JPEG (os que vêm antes da imagem em si): marcador, início e tamanho do conteúdo. Null se o arquivo é estranho.</summary>
    private static List<(byte Marker, int Start, int Length)>? Segments(byte[] jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            return null;
        var segments = new List<(byte, int, int)>();
        var pos = 2;
        while (pos + 4 <= jpeg.Length && jpeg[pos] == 0xFF)
        {
            var marker = jpeg[pos + 1];
            if (marker == 0xFF)
            {
                pos++; // byte de preenchimento
                continue;
            }
            if (marker is 0xDA or 0xD9)
                break; // começou a imagem em si: os metadados ficam antes
            var end = pos + 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(pos + 2));
            if (end > jpeg.Length || marker is 0x01 or (>= 0xD0 and <= 0xD8))
                return null;
            segments.Add((marker, pos + 4, end - pos - 4));
            pos = end;
        }
        return segments;
    }

    private static ReadOnlySpan<byte> ExifHeader => "Exif\0\0"u8;

    private static ReadOnlySpan<byte> XmpHeader => "http://ns.adobe.com/xap/1.0/\0"u8;

    private static ReadOnlySpan<byte> XmpOrientation => "tiff:Orientation"u8;

    /// <summary>Onde começa o primeiro diretório (IFD0) do EXIF; -1 se o cabeçalho não faz sentido.</summary>
    private static int FirstDirectory(ReadOnlySpan<byte> tiff, out bool little)
    {
        little = tiff.Length >= 2 && tiff[0] == (byte)'I';
        if (tiff.Length < 8 || !(tiff.StartsWith("II"u8) || tiff.StartsWith("MM"u8)))
            return -1;
        var offset = Read32(tiff, 4, little);
        return offset < 8 || offset > tiff.Length - 2 ? -1 : (int)offset;
    }

    /// <summary>Troca o valor do campo 274 (Orientation) no primeiro diretório do EXIF. False se ele não existe.</summary>
    private static bool SetExifOrientation(Span<byte> tiff, int orientation)
    {
        var ifd = FirstDirectory(tiff, out var little);
        if (ifd < 0)
            return false;
        int count = Read16(tiff, ifd, little);
        for (var i = 0; i < count; i++)
        {
            var entry = ifd + 2 + i * 12;
            if (entry + 12 > tiff.Length)
                return false;
            if (Read16(tiff, entry, little) != 274)
                continue;
            if (Read16(tiff, entry + 2, little) != 3)
                return false; // não é SHORT: estranho demais para mexer
            Write16(tiff, entry + 8, (ushort)orientation, little);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Tira o campo 34853 (o diretório do GPS) do primeiro diretório do EXIF, puxando os campos
    /// seguintes para cima, e zera o diretório do GPS com os valores dele. Nada mais muda de lugar.
    /// </summary>
    private static bool RemoveExifGps(Span<byte> tiff)
    {
        var ifd = FirstDirectory(tiff, out var little);
        if (ifd < 0)
            return false;
        int count = Read16(tiff, ifd, little);
        var tail = ifd + 2 + count * 12 + 4; // fim do diretório, com o ponteiro para o próximo
        if (tail > tiff.Length)
            return false;
        for (var i = 0; i < count; i++)
        {
            var entry = ifd + 2 + i * 12;
            if (Read16(tiff, entry, little) != 34853)
                continue;
            ClearDirectory(tiff, Read32(tiff, entry + 8, little), little);
            tiff[(entry + 12)..tail].CopyTo(tiff[entry..]);
            tiff[(tail - 12)..tail].Clear();
            Write16(tiff, ifd, (ushort)(count - 1), little);
            return true;
        }
        return false;
    }

    /// <summary>Zera um diretório do EXIF e os valores que ficam fora dele (coordenadas, data do GPS).</summary>
    private static void ClearDirectory(Span<byte> tiff, uint offset, bool little)
    {
        if (offset < 8 || offset > tiff.Length - 2)
            return;
        var at = (int)offset;
        int count = Read16(tiff, at, little);
        var end = Math.Min(tiff.Length, at + 2 + count * 12 + 4);
        for (var i = 0; i < count && at + 2 + i * 12 + 12 <= tiff.Length; i++)
        {
            var entry = at + 2 + i * 12;
            var size = Read16(tiff, entry + 2, little) switch
            {
                1 or 2 or 6 or 7 => 1L,
                3 or 8 => 2L,
                4 or 9 or 11 => 4L,
                5 or 10 or 12 => 8L,
                _ => 0L,
            } * Read32(tiff, entry + 4, little);
            var value = Read32(tiff, entry + 8, little);
            if (size > 4 && value >= 8 && value + size <= tiff.Length)
                tiff.Slice((int)value, (int)size).Clear();
        }
        tiff[at..end].Clear();
    }

    private static ushort Read16(ReadOnlySpan<byte> data, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(data[at..]) : BinaryPrimitives.ReadUInt16BigEndian(data[at..]);

    private static uint Read32(ReadOnlySpan<byte> data, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(data[at..]) : BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    private static void Write16(Span<byte> data, int at, ushort value, bool little)
    {
        if (little)
            BinaryPrimitives.WriteUInt16LittleEndian(data[at..], value);
        else
            BinaryPrimitives.WriteUInt16BigEndian(data[at..], value);
    }

    /// <summary>Apaga (com espaços, para o tamanho não mudar) os valores exif:GPS... do XMP. True se havia algum.</summary>
    private static bool BlankXmpGps(Span<byte> xmp)
    {
        // Latin-1 tem um caractere por byte: as posições do texto são as posições no arquivo.
        var text = Encoding.Latin1.GetString(xmp);
        var blanked = false;
        foreach (Match match in XmpGps.Matches(text))
        {
            var value = match.Groups["v"];
            if (string.IsNullOrWhiteSpace(value.Value))
                continue;
            xmp.Slice(value.Index, value.Length).Fill((byte)' ');
            blanked = true;
        }
        return blanked;
    }

    private static readonly Regex XmpGps = new(@"exif:GPS\w+\s*=\s*""(?<v>[^""]*)""|<exif:GPS(?<n>\w+)>(?<v>[^<]*)</exif:GPS\k<n>>", RegexOptions.Compiled);

    /// <summary>Troca o dígito de tiff:Orientation="6" (ou &lt;tiff:Orientation&gt;6&lt;/...&gt;) no XMP, sem mudar o tamanho.</summary>
    private static void SetXmpOrientation(Span<byte> xmp, int orientation)
    {
        var at = 0;
        while (xmp[at..].IndexOf(XmpOrientation) is var found and >= 0)
        {
            var i = at + found + XmpOrientation.Length;
            if (i + 2 < xmp.Length && xmp[i] == (byte)'=' && xmp[i + 1] == (byte)'"')
                i += 2;
            else if (i + 1 < xmp.Length && xmp[i] == (byte)'>')
                i += 1;
            if (i < xmp.Length && xmp[i] is >= (byte)'1' and <= (byte)'8')
                xmp[i] = (byte)('0' + orientation);
            at = i;
        }
    }

    /// <summary>JPEG sem EXIF (prints, imagens da internet): acrescenta um EXIF mínimo, só com a orientação.</summary>
    private static byte[] InsertExif(byte[] jpeg, int orientation)
    {
        // Logo depois do início do arquivo; se houver o bloco JFIF, depois dele (a norma pede que ele venha primeiro).
        var at = 2;
        if (jpeg.Length > 6 && jpeg[2] == 0xFF && jpeg[3] == 0xE0)
            at = 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));
        byte[] segment =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0, 0, 0, 8,                    // TIFF, big-endian, diretório logo em seguida
            0x00, 0x01,                                                       // um campo
            0x01, 0x12, 0x00, 0x03, 0, 0, 0, 1, 0, (byte)orientation, 0, 0,   // 274 Orientation, SHORT, um valor
            0, 0, 0, 0,                                                       // sem próximo diretório
        ];
        return [.. jpeg.AsSpan(0, at), .. segment, .. jpeg.AsSpan(at)];
    }

    /// <summary>As imagens da pasta de <paramref name="path"/>, na ordem do Explorer ("2" antes de "10").</summary>
    public static string[] Siblings(string path)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (folder is null || !Directory.Exists(folder))
            return [];
        var files = new DirectoryInfo(folder).EnumerateFiles()
            .Where(f => IsImage(f.Name) && (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
            .Select(f => f.FullName)
            .ToArray();
        Array.Sort(files, (a, b) => NativeMethods.StrCmpLogicalW(System.IO.Path.GetFileName(a), System.IO.Path.GetFileName(b)));
        return files;
    }

    /// <summary>
    /// Codifica no formato da extensão. JPEG e BMP não têm transparência: o fundo vira branco.
    /// Em JPEG, regrava os metadados da foto original (data, câmera) com a orientação zerada,
    /// porque os pixels já estão de pé.
    /// </summary>
    public static byte[] Encode(BitmapSource image, string path, BitmapMetadata? metadata = null, int quality = 92)
    {
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        var jpeg = IsJpeg(path);
        Func<BitmapEncoder> create = jpeg ? () => new JpegBitmapEncoder { QualityLevel = quality } : extension switch
        {
            ".bmp" => () => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => () => new TiffBitmapEncoder(),
            _ => () => new PngBitmapEncoder(),
        };
        // Qualquer formato com alfa, não só o Bgra32 do editor: o lote manda o quadro como saiu do arquivo
        // (PNG com paleta, PNG de 16 bits, TIFF pré-multiplicado), e o codificador do JPEG jogava o alfa
        // fora, deixando o transparente preto.
        if ((jpeg || extension == ".bmp") && ImagePixels.CanBeTransparent(image))
            image = OnWhite(image);
        var photo = jpeg ? Upright(metadata) : null;
        try
        {
            return Save(create(), image, photo);
        }
        catch (Exception ex) when (photo is not null)
        {
            // Metadados que o codificador recusa: melhor salvar sem eles do que não salvar.
            Log.Warn($"Metadados recusados ao salvar {path}; salvando sem eles ({ex.Message})");
            return Save(create(), image, null);
        }
    }

    /// <summary>
    /// Manda para a Lixeira. Num pendrive, num cartão de memória ou numa pasta de rede não há Lixeira: o
    /// Windows avisa que vai apagar de vez, e quem desiste ganha OperationCanceledException. O DeleteFile
    /// do Visual Basic usado antes (OnlyErrorDialogs) apagava esses arquivos para sempre, sem aviso.
    /// </summary>
    public static void MoveToRecycleBin(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var name = System.IO.Path.GetFileName(full);
        var from = Marshal.StringToHGlobalUni(full + '\0'); // a lista termina com dois nulos
        try
        {
            var operation = new NativeMethods.ShFileOpStruct
            {
                Hwnd = NativeMethods.GetActiveWindow(),
                Func = NativeMethods.FoDelete,
                From = from,
                Flags = NativeMethods.FofRecycle,
            };
            var result = NativeMethods.SHFileOperationW(ref operation);
            const int Cancelled = 1223; // ERROR_CANCELLED
            if (operation.AnyOperationsAborted != 0 || result == Cancelled)
                throw new OperationCanceledException($"{name} não foi apagado.");
            if (result != 0)
            {
                // Até 0x70 são códigos do Win32 (32 = aberto em outro programa); acima, os antigos do Shell.
                var reason = result < 0x71 ? new System.ComponentModel.Win32Exception(result).Message : $"código 0x{result:X}";
                throw new IOException($"O Windows não apagou {name}: {reason}");
            }
            if (File.Exists(full))
                throw new IOException($"{name} continua na pasta.");
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }

    /// <summary>
    /// Imagem da área de transferência: o formato "PNG" primeiro (mantém a transparência; Chrome,
    /// Discord e o próprio Visor gravam), depois um arquivo copiado no Explorer, por último o
    /// bitmap comum. Null se não houver imagem.
    /// </summary>
    public static BitmapSource? FromClipboard()
    {
        try
        {
            if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is MemoryStream png)
            {
                var frame = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frame.Freeze();
                return frame;
            }
            if (Clipboard.ContainsFileDropList()
                && Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(f => IsImage(f) && File.Exists(f)) is { } file)
                return Load(file).Pixels.Bitmap;
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bitmap)
            {
                // O alfa do bitmap comum costuma vir zerado (tudo transparente): trata como opaco.
                var opaque = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
                opaque.Freeze();
                return opaque;
            }
        }
        catch (Exception ex) when (ex is ExternalException or IOException or NotSupportedException or FileFormatException)
        {
            Log.Warn($"Não deu para ler a imagem da área de transferência: {ex.Message}");
        }
        return null;
    }

    /// <summary>O GIF copiado como arquivo (do editor, de uma gravação, do Explorer), para abrir com a animação; null se não é isso.</summary>
    public static string? GifFromClipboard()
    {
        try
        {
            return Clipboard.ContainsFileDropList()
                ? Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(f => EditorWindow.IsGif(f) && File.Exists(f))
                : null;
        }
        catch (ExternalException ex)
        {
            Log.Warn($"Não deu para ler os arquivos da área de transferência: {ex.Message}");
            return null;
        }
    }

    private static byte[] Save(BitmapEncoder encoder, BitmapSource image, BitmapMetadata? metadata)
    {
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource OnWhite(BitmapSource image)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, area);
            dc.DrawImage(image, area);
        }
        var target = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var opaque = new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0);
        opaque.Freeze();
        return opaque;
    }

    private static BitmapMetadata? ReadMetadata(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata as BitmapMetadata;
        }
        catch (NotSupportedException)
        {
            return null; // formatos sem metadados (BMP, ICO)
        }
    }

    /// <summary>A orientação EXIF da foto (1 = de pé), lida do EXIF ou do XMP.</summary>
    public static int Orientation(BitmapMetadata? metadata)
    {
        if (metadata is null)
            return 1;
        foreach (var query in new[] { "System.Photo.Orientation", "/app1/ifd/{ushort=274}" })
        {
            try
            {
                if (metadata.GetQuery(query) is ushort value)
                    return value;
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException)
            {
                // consulta que não vale para este formato: tenta a próxima
            }
        }
        return 1;
    }

    /// <summary>
    /// Cópia dos metadados de um JPEG, de pé e sem a miniatura antiga (que mostraria a foto sem as
    /// edições). De outros formatos (HEIC, TIFF), só a data e a câmera passam para o JPEG.
    /// </summary>
    private static BitmapMetadata? Upright(BitmapMetadata? metadata)
    {
        if (metadata is null)
            return null;
        if (metadata.Format != "jpg")
            return Transplant(metadata);
        var copy = metadata.Clone();
        foreach (var action in new Action[]
        {
            () => copy.SetQuery("/app1/ifd/{ushort=274}", (ushort)1),
            () => copy.RemoveQuery("/app1/thumb"),
            // A orientação do XMP também (alguns programas leem a dele): os pixels já estão de pé.
            () =>
            {
                if (copy.ContainsQuery("/xmp/tiff:Orientation"))
                    copy.RemoveQuery("/xmp/tiff:Orientation");
            },
        })
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException)
            {
                // a foto não tem esse campo
            }
        }
        return copy;
    }

    /// <summary>
    /// EXIF novo de JPEG com a data e a câmera de uma foto em outro formato: um HEIC do iPhone
    /// convertido continua na data certa na galeria. A localização não vem junto.
    /// </summary>
    private static BitmapMetadata? Transplant(BitmapMetadata source)
    {
        var taken = PhotoInfo.TakenAt(source);
        string? make = Field(() => source.CameraManufacturer), model = Field(() => source.CameraModel);
        if (taken is null && make is null && model is null)
            return null;
        var target = new BitmapMetadata("jpg");
        if (make is not null)
            target.SetQuery("/app1/ifd/{ushort=271}", make);
        if (model is not null)
            target.SetQuery("/app1/ifd/{ushort=272}", model);
        if (taken is { } date)
            target.SetQuery("/app1/ifd/exif/{ushort=36867}", date.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        return target;

        static string? Field(Func<string?> read)
        {
            try
            {
                return read() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Largura, altura e número de canais (1 = cinza, 3 = cor, 4 = CMYK) de um JPEG, lidos do
    /// cabeçalho sem decodificar. Null se o arquivo é estranho ou não é baseline/progressivo comum.
    /// </summary>
    public static (int Width, int Height, int Components)? JpegFrame(byte[] jpeg)
    {
        if (Segments(jpeg) is not { } segments)
            return null;
        foreach (var (marker, start, length) in segments)
        {
            if (marker is not (0xC0 or 0xC1 or 0xC2) || length < 6)
                continue;
            var frame = jpeg.AsSpan(start, length);
            return (BinaryPrimitives.ReadUInt16BigEndian(frame[3..]), BinaryPrimitives.ReadUInt16BigEndian(frame[1..]), frame[5]);
        }
        return null;
    }
}
