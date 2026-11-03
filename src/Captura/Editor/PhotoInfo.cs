using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Captura.Editor;

/// <summary>O que uma foto conta sobre si nos metadados: quando, com que câmera, como e onde foi tirada.</summary>
internal sealed record PhotoInfo(string? Taken, string? Camera, string? Lens, string? Exposure, (double Latitude, double Longitude)? Location)
{
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    public static PhotoInfo Read(BitmapMetadata? metadata)
    {
        if (metadata is null)
            return new PhotoInfo(null, null, null, null, null);
        var make = Text(() => metadata.CameraManufacturer);
        var model = Text(() => metadata.CameraModel);
        // "Apple" + "iPhone 13", mas "Canon" + "Canon EOS R6" não repete a marca.
        var camera = make is null ? model : model is null ? make : model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}";

        var exposure = new List<string>();
        if (Query(metadata, "System.Photo.FNumber") is double aperture && aperture > 0)
            exposure.Add(FormattableString.Invariant($"f/{aperture:0.#}"));
        if (Query(metadata, "System.Photo.ExposureTime") is double time && time > 0)
            exposure.Add(time >= 0.5 ? FormattableString.Invariant($"{time:0.#} s") : $"1/{Math.Round(1 / time)} s");
        if (Query(metadata, "System.Photo.ISOSpeed") is (ushort or uint or int) and { } iso)
            exposure.Add($"ISO {iso}");
        if (Query(metadata, "System.Photo.FocalLength") is double focal && focal > 0)
            exposure.Add(FormattableString.Invariant($"{focal:0.#} mm"));

        return new PhotoInfo(
            DateTaken(metadata),
            camera,
            Query(metadata, "System.Photo.LensModel") is string lens && !string.IsNullOrWhiteSpace(lens) ? lens.Trim() : null,
            exposure.Count > 0 ? string.Join(" · ", exposure) : null,
            Gps(metadata));
    }

    /// <summary>"1 de novembro de 2026, 09:30".</summary>
    private static string? DateTaken(BitmapMetadata metadata) =>
        TakenAt(metadata)?.ToString("d 'de' MMMM 'de' yyyy, HH:mm", Portuguese) ?? Text(() => metadata.DateTaken);

    /// <summary>Quando a foto foi tirada (o campo DateTimeOriginal do EXIF); null se o arquivo não diz.</summary>
    public static DateTime? TakenAt(BitmapMetadata? metadata)
    {
        if (metadata is null)
            return null;
        // JPEG guarda o EXIF dentro do APP1; TIFF e HEIF, direto.
        foreach (var query in new[] { "/app1/ifd/exif/{ushort=36867}", "/ifd/exif/{ushort=36867}" })
        {
            if (Query(metadata, query) is string raw
                && DateTime.TryParseExact(raw.Trim('\0', ' '), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
                return exact;
        }
        // O WPF devolve a data já no formato do Windows (a cultura da thread).
        return Text(() => metadata.DateTaken) is { } text && DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    /// <summary>Latitude e longitude em graus (sul e oeste negativos); null sem GPS.</summary>
    private static (double, double)? Gps(BitmapMetadata metadata)
    {
        // JPEG guarda o EXIF dentro do APP1; TIFF e HEIF, direto.
        foreach (var prefix in new[] { "/app1/ifd/gps", "/ifd/gps" })
        {
            if (Query(metadata, prefix + "/{ushort=2}") is not ulong[] { Length: 3 } latitude
                || Query(metadata, prefix + "/{ushort=4}") is not ulong[] { Length: 3 } longitude)
                continue;
            var lat = Degrees(latitude) * (Query(metadata, prefix + "/{ushort=1}") is "S" ? -1 : 1);
            var lon = Degrees(longitude) * (Query(metadata, prefix + "/{ushort=3}") is "W" ? -1 : 1);
            return lat == 0 && lon == 0 ? null : (lat, lon); // zeros: o celular não tinha sinal
        }
        return null;
    }

    /// <summary>Graus, minutos e segundos, cada um uma fração do EXIF (numerador na metade de baixo, denominador na de cima).</summary>
    private static double Degrees(ulong[] parts) => Rational(parts[0]) + Rational(parts[1]) / 60 + Rational(parts[2]) / 3600;

    private static double Rational(ulong value)
    {
        var denominator = (uint)(value >> 32);
        return denominator == 0 ? 0 : (uint)value / (double)denominator;
    }

    private static object? Query(BitmapMetadata metadata, string query)
    {
        try
        {
            return metadata.GetQuery(query);
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            return null; // o formato não tem esse campo
        }
    }

    private static string? Text(Func<string?> read)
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
