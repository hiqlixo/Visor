using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Editor;
using Captura.Infrastructure;

namespace Captura.Board;

/// <summary>O que um arquivo .quadro guarda: as anotações e onde a vista estava.</summary>
internal sealed record BoardContent(IReadOnlyList<Annotation> Items, BoardView View);

/// <summary>
/// O arquivo do quadro (.quadro): um JSON só, com as anotações no mesmo formato do edicao.json do editor
/// (<see cref="EditSessions.DescribeAnnotation"/>) mais as notas, e as imagens coladas dentro dele em PNG (base64),
/// para o arquivo poder ir para outro PC inteiro. Versão 1.
/// </summary>
internal static class BoardFile
{
    public const string Extension = ".quadro";
    public const int Version = 1;

    public static string Filter { get; } = $"Quadro do {AppInfo.Name} (*{Extension})|*{Extension}";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // O PNG de cada imagem já codificada: a gravação automática não recodifica a mesma captura a cada mudança.
    private static readonly ConditionalWeakTable<BitmapSource, byte[]> Encoded = new();

    public static bool IsBoard(string path) => string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

    public static string Serialize(BoardContent content)
    {
        var images = new JsonObject();
        var names = new Dictionary<BitmapSource, string>(ReferenceEqualityComparer.Instance);
        string Save(BitmapSource bitmap)
        {
            if (!names.TryGetValue(bitmap, out var name))
            {
                name = $"imagem{names.Count + 1}";
                names[bitmap] = name;
                images[name] = Convert.ToBase64String(Png(bitmap));
            }
            return name;
        }
        var items = new JsonArray();
        foreach (var item in content.Items)
            items.Add(Describe(item, Save));
        var root = new JsonObject
        {
            ["app"] = AppInfo.Name,
            ["version"] = Version,
            ["view"] = new JsonObject { ["x"] = content.View.X, ["y"] = content.View.Y, ["zoom"] = content.View.Zoom },
            ["items"] = items,
            ["images"] = images,
        };
        return root.ToJsonString(Json);
    }

    public static BoardContent Deserialize(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new FormatException("Arquivo vazio");
        if (root["version"]?.GetValue<int>() is not int version || version > Version)
            throw new FormatException("Quadro de uma versão mais nova do app");
        var images = root["images"]?.AsObject();
        var loaded = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);
        BitmapSource Load(string name)
        {
            if (!loaded.TryGetValue(name, out var bitmap))
            {
                var base64 = images?[name]?.GetValue<string>() ?? throw new FormatException($"Imagem que falta: {name}");
                bitmap = Decode(Convert.FromBase64String(base64));
                loaded[name] = bitmap;
            }
            return bitmap;
        }
        var items = new List<Annotation>();
        foreach (var node in root["items"]?.AsArray() ?? [])
        {
            if (node is not JsonObject o)
                continue;
            try
            {
                items.Add(Read(o, Load));
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException or NullReferenceException or KeyNotFoundException)
            {
                Log.Warn($"Item do quadro ignorado: {ex.Message}"); // um item estragado não perde o quadro todo
            }
        }
        var view = root["view"] is JsonObject v && v["zoom"]?.GetValue<double>() is double zoom && zoom > 0
            ? new BoardView(v["x"]!.GetValue<double>(), v["y"]!.GetValue<double>(), Math.Clamp(zoom, BoardView.MinZoom, BoardView.MaxZoom))
            : BoardView.Default;
        return new BoardContent(items, view);
    }

    public static void Save(string path, BoardContent content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        SafeFile.WriteAllText(path, Serialize(content));
    }

    public static BoardContent Load(string path) => Deserialize(File.ReadAllText(path));

    private static JsonObject Describe(Annotation item, Func<BitmapSource, string> save) => item switch
    {
        NoteAnnotation note => new()
        {
            ["type"] = "note", ["rect"] = new JsonArray(note.Rect.X, note.Rect.Y, note.Rect.Width, note.Rect.Height),
            ["text"] = note.Text, ["color"] = $"#{note.Color.A:X2}{note.Color.R:X2}{note.Color.G:X2}{note.Color.B:X2}",
        },
        _ => EditSessions.DescribeAnnotation(item, save),
    };

    private static Annotation Read(JsonObject o, Func<string, BitmapSource> load)
    {
        if (o["type"]?.GetValue<string>() != "note")
            return EditSessions.ReadAnnotation(o, load);
        var r = o["rect"]!.AsArray();
        var hex = o["color"]!.GetValue<string>();
        var color = (Color)ColorConverter.ConvertFromString(hex);
        return new NoteAnnotation(new Rect(r[0]!.GetValue<double>(), r[1]!.GetValue<double>(), r[2]!.GetValue<double>(), r[3]!.GetValue<double>()),
            o["text"]?.GetValue<string>() ?? "", color);
    }

    /// <summary>
    /// Os itens prontos para a gravação em segundo plano: toda imagem congelada (<see cref="Frozen"/>). Uma imagem
    /// presa à thread da janela fazia a gravação falhar ("o thread de chamada não pode acessar este objeto"), e o
    /// fechar ficava perguntando o que fazer com o quadro não gravado. Roda na thread da janela.
    /// </summary>
    public static IReadOnlyList<Annotation> ForOtherThread(IReadOnlyList<Annotation> items)
    {
        if (items.All(i => i is not ImageAnnotation image || image.Image.IsFrozen))
            return items;
        return [.. items.Select(i => i is ImageAnnotation image && !image.Image.IsFrozen ? image with { Image = Frozen(image.Image) } : i)];
    }

    /// <summary>A imagem congelada; a que não pode ser congelada vira uma cópia dos pixels.</summary>
    public static BitmapSource Frozen(BitmapSource image)
    {
        if (image.IsFrozen)
            return image;
        if (image.CanFreeze)
        {
            image.Freeze();
            return image;
        }
        var source = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        var copy = BitmapSource.Create(width, height, image.DpiX, image.DpiY, PixelFormats.Bgra32, null, pixels, width * 4);
        copy.Freeze();
        return copy;
    }

    private static byte[] Png(BitmapSource bitmap)
    {
        lock (Encoded)
        {
            if (Encoded.TryGetValue(bitmap, out var png))
                return png;
        }
        var bytes = Output.CaptureOutput.EncodePng(bitmap);
        lock (Encoded)
            Encoded.AddOrUpdate(bitmap, bytes);
        return bytes;
    }

    private static BitmapSource Decode(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        frame.Freeze();
        lock (Encoded)
            Encoded.AddOrUpdate(frame, png); // regravar o quadro não recodifica o que veio do arquivo
        return frame;
    }
}
