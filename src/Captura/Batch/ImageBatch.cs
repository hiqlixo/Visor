using Captura.Editor;

namespace Captura.Batch;

/// <summary>Formato dos arquivos convertidos. "Manter" grava no mesmo formato quando dá.</summary>
internal enum BatchFormat
{
    Jpeg,
    Png,
    Keep,
}

/// <summary>Opções do "Converter": formato, lado maior em pixels (0 = sem reduzir), qualidade do JPEG e tirar a localização.</summary>
internal sealed record ConvertOptions(BatchFormat Format = BatchFormat.Jpeg, int MaxSide = 0, int Quality = 85, bool RemoveLocation = true);

/// <summary>Uma imagem convertida: de onde veio, para onde foi e o tamanho do arquivo antes e depois.</summary>
internal sealed record ConvertResult(string Source, string Output, long Before, long After);

/// <summary>
/// Converte e reduz uma imagem por vez, gravando a cópia numa pasta (nunca por cima de nada).
/// Usa o editor por baixo: abre de pé, redimensiona e grava com os metadados da foto. Precisa
/// de thread STA (o redimensionamento do WPF desenha num DrawingVisual).
/// </summary>
internal static class ImageBatch
{
    public static ConvertResult Convert(string source, string folder, ConvertOptions options)
    {
        var original = File.ReadAllBytes(source);
        var loaded = ImageFiles.Load(source);
        var pixels = Fit(loaded.Pixels, options.MaxSide);
        var extension = OutputExtension(source, options.Format, loaded.Pixels.HasAlpha);
        var jpeg = ImageFiles.IsJpeg(extension);
        var bytes = ImageFiles.Encode(pixels.Bitmap, extension, loaded.Metadata, options.Quality);

        // Mesmo formato, mesmo tamanho e já de pé: se a cópia ficou maior, o original era melhor (e não perde
        // nada). Um TIFF de várias páginas também vai inteiro: a cópia teria só a primeira.
        var sameFormat = jpeg ? ImageFiles.IsJpeg(source) : string.Equals(Path.GetExtension(source), extension, StringComparison.OrdinalIgnoreCase);
        var copied = sameFormat && pixels == loaded.Pixels && ImageFiles.Orientation(loaded.Metadata) == 1
            && (bytes.Length >= original.Length || loaded.Pages > 1);
        if (copied)
            bytes = original;
        if (options.RemoveLocation && jpeg)
            bytes = ImageFiles.WithoutLocation(bytes) ?? bytes;

        var name = Path.GetFileNameWithoutExtension(source);
        var output = WriteNew(folder, name, extension, bytes);
        long after = bytes.Length;
        if (loaded.Pages > 1 && !copied)
        {
            // As outras páginas do TIFF viram arquivos ao lado ("nome (página 2).jpg"); antes ficavam de fora, caladas.
            var page = 1;
            foreach (var other in ImageFiles.OtherPages(source))
            {
                var more = ImageFiles.Encode(Fit(other, options.MaxSide).Bitmap, extension, loaded.Metadata, options.Quality);
                if (options.RemoveLocation && jpeg)
                    more = ImageFiles.WithoutLocation(more) ?? more;
                WriteNew(folder, $"{name} (página {++page})", extension, more);
                after += more.Length;
            }
        }
        return new ConvertResult(source, output, original.Length, after);
    }

    /// <summary>Reduz até o lado maior caber em <paramref name="maxSide"/> pixels (0 = como está). Nunca amplia.</summary>
    public static ImagePixels Fit(ImagePixels pixels, int maxSide)
    {
        var largest = Math.Max(pixels.Width, pixels.Height);
        if (maxSide <= 0 || largest <= maxSide)
            return pixels;
        var scale = (double)maxSide / largest;
        return pixels.Resize(Math.Max(1, (int)Math.Round(pixels.Width * scale)), Math.Max(1, (int)Math.Round(pixels.Height * scale)));
    }

    /// <summary>
    /// A extensão da cópia. "Manter" fica no formato original quando o Windows sabe gravá-lo; WebP,
    /// HEIC, AVIF e JPEG XL viram JPEG, e GIF, ícones e imagens com transparência viram PNG.
    /// </summary>
    private static string OutputExtension(string source, BatchFormat format, bool transparent) => format switch
    {
        BatchFormat.Jpeg => ".jpg",
        BatchFormat.Png => ".png",
        _ when ImageFiles.CanSave(source) => Path.GetExtension(source).ToLowerInvariant(),
        _ when transparent || Path.GetExtension(source).ToLowerInvariant() is ".gif" or ".ico" => ".png",
        _ => ".jpg",
    };

    /// <summary>Grava sem substituir nada: se o nome já existe, usa "nome (2)", "nome (3)"...</summary>
    private static string WriteNew(string folder, string name, string extension, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(folder, n == 1 ? name + extension : $"{name} ({n}){extension}");
            if (File.Exists(path))
                continue;
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            }
            catch (IOException) when (File.Exists(path))
            {
                continue; // outra thread do lote pegou este nome agora
            }
            try
            {
                using (stream)
                    stream.Write(bytes);
            }
            catch
            {
                // Disco cheio, pendrive tirado: não deixa um arquivo pela metade com o nome final.
                try
                {
                    File.Delete(path);
                }
                catch (Exception)
                {
                }
                throw;
            }
            return path;
        }
    }
}
