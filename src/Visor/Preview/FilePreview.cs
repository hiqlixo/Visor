using System.Globalization;
using System.Text;
using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Infrastructure;

namespace Visor.Preview;

internal enum PreviewKind
{
    Image,
    /// <summary>Vídeo: toca na janela (MediaElement, o Windows Media Player por baixo), com a miniatura do Explorer até começar.</summary>
    Video,
    Pdf,
    Text,
    /// <summary>Qualquer outro arquivo, ou uma pasta: a miniatura do Explorer (ou o ícone), o tipo e o tamanho.</summary>
    Other,
}

/// <summary>O que a janela de pré-visualização mostra de um arquivo, já decodificado.</summary>
/// <param name="Picture">A imagem, a página do PDF ou a miniatura do Explorer.</param>
/// <param name="Text">O começo do arquivo de texto (até <see cref="FilePreview.MaxTextBytes"/>).</param>
internal sealed record PreviewContent(
    string Path,
    PreviewKind Kind,
    string Details,
    BitmapSource? Picture = null,
    GifAnimation? Animation = null,
    string? Text = null,
    PdfPages? Pdf = null,
    VideoInfo? Video = null);

/// <summary>
/// Lê um arquivo para a pré-visualização (Espaço no Explorer, nas capturas recentes e no converter/PDF): imagens
/// pelo mesmo caminho do editor (WIC, GIF animado), PDF pelo Windows.Data.Pdf, texto em UTF-8, UTF-16 ou
/// Windows-1252, e o resto pela miniatura do Explorer.
/// </summary>
internal static class FilePreview
{
    /// <summary>Do texto, só o começo: um log de 200 MB não precisa entrar inteiro na memória.</summary>
    public const int MaxTextBytes = 512 * 1024;

    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Extensões que são texto mesmo quando o começo do arquivo engana (ou é vazio).</summary>
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".jsonc", ".xml", ".xaml", ".yml", ".yaml",
        ".ini", ".cfg", ".conf", ".toml", ".html", ".htm", ".css", ".js", ".mjs", ".ts", ".tsx", ".jsx",
        ".cs", ".csproj", ".slnx", ".sln", ".props", ".targets", ".py", ".ps1", ".psm1", ".bat", ".cmd", ".sh",
        ".c", ".h", ".cpp", ".hpp", ".java", ".kt", ".go", ".rs", ".rb", ".php", ".sql", ".lua", ".r",
        ".srt", ".vtt", ".tex", ".bib", ".reg", ".iss", ".gitignore", ".gitattributes", ".editorconfig", ".svg",
    };

    /// <summary>Formatos que nunca são texto, para nem ler o começo (vídeo, áudio, Office, compactados, programas).</summary>
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".msi", ".sys", ".zip", ".7z", ".rar", ".gz", ".tar", ".iso", ".mp4", ".mkv", ".mov",
        ".avi", ".wmv", ".webm", ".mp3", ".wav", ".flac", ".m4a", ".ogg", ".aac", ".docx", ".xlsx", ".pptx",
        ".doc", ".xls", ".ppt", ".odt", ".ods", ".lnk", ".psd", ".ai", ".ttf", ".otf", ".woff", ".woff2",
    };

    static FilePreview() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static PreviewKind KindOf(string path)
    {
        if (Directory.Exists(path))
            return PreviewKind.Other;
        var extension = System.IO.Path.GetExtension(path);
        if (ImageFiles.IsImage(path))
            return PreviewKind.Image;
        if (VideoFiles.IsVideo(path))
            return PreviewKind.Video;
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return PreviewKind.Pdf;
        if (TextExtensions.Contains(extension))
            return PreviewKind.Text;
        if (BinaryExtensions.Contains(extension))
            return PreviewKind.Other;
        try
        {
            using var stream = File.OpenRead(path);
            var start = new byte[Math.Min(8192, stream.Length)];
            stream.ReadExactly(start);
            return start.Length > 0 && LooksLikeText(start) ? PreviewKind.Text : PreviewKind.Other;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PreviewKind.Other;
        }
    }

    /// <summary>
    /// O começo de um arquivo parece texto: tem marca de UTF-16, ou não tem byte zero e quase nenhum caractere de
    /// controle (fora tabulação, quebras de linha, avanço de página e Esc, das cores de log).
    /// </summary>
    public static bool LooksLikeText(ReadOnlySpan<byte> start)
    {
        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || start.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            return true;
        var control = 0;
        foreach (var b in start)
        {
            if (b == 0)
                return false;
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0C or 0x1B))
                control++;
        }
        return control * 100 <= start.Length;
    }

    /// <summary>
    /// Texto com marca (UTF-8, UTF-16) sai por ela; sem marca, UTF-8 se for válido, senão Windows-1252 (os
    /// arquivos antigos do Bloco de Notas em português). <paramref name="truncated"/>: os bytes foram cortados no
    /// fim, e uma letra de UTF-8 pode ter ficado pela metade.
    /// </summary>
    public static string DecodeText(ReadOnlySpan<byte> bytes, bool truncated = false)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            return Encoding.Unicode.GetString(bytes[2..(2 + (bytes.Length - 2) / 2 * 2)]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            return Encoding.BigEndianUnicode.GetString(bytes[2..(2 + (bytes.Length - 2) / 2 * 2)]);
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        // Cortado no meio de uma letra: até 3 bytes do fim podem ser o começo dela.
        for (var cut = 0; cut <= (truncated ? 3 : 0) && cut < bytes.Length; cut++)
        {
            try
            {
                return strict.GetString(bytes[..^cut]);
            }
            catch (DecoderFallbackException)
            {
            }
        }
        return Encoding.GetEncoding(1252).GetString(bytes);
    }

    /// <summary>Decodifica o arquivo. Fora da thread da interface; a miniatura do Explorer roda numa thread STA própria.</summary>
    public static async Task<PreviewContent> LoadAsync(string path, int pdfWidth)
    {
        // Fora da thread da interface: numa pasta de rede lenta, até o Directory.Exists demora.
        var kind = await Task.Run(() => KindOf(path));
        try
        {
            return kind switch
            {
                PreviewKind.Image => await Task.Run(() => LoadImage(path)),
                PreviewKind.Pdf => await LoadPdf(path, pdfWidth),
                PreviewKind.Video => await LoadVideo(path),
                PreviewKind.Text => await Task.Run(() => LoadText(path)),
                _ => await LoadOther(path),
            };
        }
        catch (Exception ex) when (kind != PreviewKind.Other)
        {
            // Imagem com defeito, PDF com senha: fica a miniatura do Explorer, com o motivo.
            Log.Warn($"Pré-visualização de {path} sem {kind}: {ex.Message}");
            var other = await LoadOther(path);
            return other with { Details = $"{other.Details} · não deu para abrir ({ex.Message})" };
        }
    }

    private static PreviewContent LoadImage(string path)
    {
        var image = ImageFiles.Load(path);
        var details = $"{image.Pixels.Width} × {image.Pixels.Height} · {Size(path)}";
        if (image.Animation is { } animation)
            details += $" · {animation.Count} quadros · {Seconds(animation.Duration)}";
        else if (image.Pages > 1)
            details += $" · {image.Pages} páginas (mostra a 1ª)";
        return new PreviewContent(path, PreviewKind.Image, details, image.Pixels.Bitmap, image.Animation);
    }

    /// <summary>A miniatura do Explorer (o quadro que aparece antes de tocar), o tamanho e a duração.</summary>
    private static async Task<PreviewContent> LoadVideo(string path)
    {
        var info = await VideoFiles.InfoAsync(path);
        var poster = await LoadOther(path, 1024);
        var details = info is { } v
            ? $"{(v.Width > 0 ? $"{v.Width} × {v.Height} · " : "")}{VideoFiles.Clock(v.Duration)} · {Size(path)}"
            : $"Vídeo · {Size(path)}";
        return new PreviewContent(path, PreviewKind.Video, details, poster.Picture, Video: info);
    }

    private static PreviewContent LoadText(string path)
    {
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        var bytes = new byte[Math.Min(length, MaxTextBytes)];
        stream.ReadExactly(bytes);
        var truncated = length > bytes.Length;
        var text = DecodeText(bytes, truncated);
        var lines = text.Count(c => c == '\n') + (text.Length > 0 && !text.EndsWith('\n') ? 1 : 0);
        var details = truncated
            ? $"{Size(path)} · mostrando os primeiros {MaxTextBytes / 1024} KB"
            : $"{lines.ToString("N0", Portuguese)} {(lines == 1 ? "linha" : "linhas")} · {Size(path)}";
        return new PreviewContent(path, PreviewKind.Text, details, Text: text);
    }

    private static async Task<PreviewContent> LoadPdf(string path, int width)
    {
        var pdf = await PdfPages.OpenAsync(path);
        var first = await pdf.RenderAsync(0, width);
        var details = $"{pdf.Count} {(pdf.Count == 1 ? "página" : "páginas")} · {Size(path)}";
        return new PreviewContent(path, PreviewKind.Pdf, details, first, Pdf: pdf);
    }

    private static Task<PreviewContent> LoadOther(string path, int size = 256)
    {
        var done = new TaskCompletionSource<PreviewContent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var thumbnail = ShellInterop.Thumbnail(path, size);
                done.SetResult(new PreviewContent(path, PreviewKind.Other, DescribeOther(path), thumbnail));
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }) { IsBackground = true, Name = "Pré-visualização" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static string DescribeOther(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                var count = Directory.EnumerateFileSystemEntries(path).Take(10_000).Count();
                return count switch
                {
                    0 => "Pasta vazia",
                    1 => "Pasta · 1 item",
                    10_000 => "Pasta · mais de 10.000 itens",
                    _ => $"Pasta · {count.ToString("N0", Portuguese)} itens",
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "Pasta";
            }
        }
        var file = new FileInfo(path);
        var type = ShellInterop.TypeName(path) ?? file.Extension.TrimStart('.').ToUpperInvariant();
        return $"{type} · {Size(path)} · modificado em {file.LastWriteTime.ToString("d 'de' MMMM 'de' yyyy, HH:mm", Portuguese)}";
    }

    /// <summary>"3,2 s" ou, de um minuto para cima, "1:05".</summary>
    internal static string Seconds(TimeSpan time) =>
        time.TotalSeconds < 60 ? $"{time.TotalSeconds.ToString("0.#", Portuguese)} s" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private static string Size(string path)
    {
        try
        {
            return EditorWindow.FormatSize(new FileInfo(path).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}

/// <summary>Um PDF aberto pelo Windows.Data.Pdf, para desenhar as páginas conforme a pessoa passa por elas.</summary>
internal sealed class PdfPages
{
    private readonly global::Windows.Data.Pdf.PdfDocument _document;

    private PdfPages(global::Windows.Data.Pdf.PdfDocument document) => _document = document;

    public int Count => (int)_document.PageCount;

    public static async Task<PdfPages> OpenAsync(string path)
    {
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        return new PdfPages(await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file));
    }

    /// <summary>A página (a partir de 0) com <paramref name="width"/> pixels de largura, fundo branco.</summary>
    public async Task<BitmapSource> RenderAsync(int index, int width)
    {
        using var page = _document.GetPage((uint)index);
        using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        var options = new global::Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Clamp(width, 200, 4000) };
        await page.RenderToStreamAsync(stream, options);
        using var memory = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(memory);
        memory.Position = 0;
        var frame = BitmapFrame.Create(memory, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}
