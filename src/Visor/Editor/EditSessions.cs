using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Infrastructure;
using Visor.Output;

namespace Visor.Editor;

/// <summary>Uma edição como o documento a guarda: a base, as anotações, o recorte e a moldura (sem o desfazer).</summary>
internal sealed record EditSnapshot(ImagePixels Pixels, IReadOnlyList<Annotation> Annotations, PixelRect Crop, FrameStyle? Frame)
{
    /// <summary>
    /// Tem algo que o arquivo da captura não guarda de jeito editável: anotações, recorte, moldura ou outra
    /// base (girada, ajustada) que não a <paramref name="original"/>, a que veio do arquivo.
    /// </summary>
    public bool HasEdits(ImagePixels? original) =>
        Annotations.Count > 0 || Crop != Pixels.Full || Frame is not null || !ReferenceEquals(Pixels, original);
}

/// <summary>
/// As edições guardadas das capturas (como no Shottr 1.10, reabrir com as anotações editáveis). Ao fechar o
/// editor, a imagem base e as anotações vão para <c>dados\edicoes\&lt;código do caminho&gt;\</c>; abrir o mesmo
/// arquivo de novo, sem que ele tenha mudado por fora, traz tudo de volta. A base vai junto porque pode ter
/// sido girada ou ajustada, e porque o "Copiar e salvar" grava as anotações por cima do arquivo. Fica só com
/// as <see cref="Keep"/> mais recentes e esquece as de arquivos que sumiram. O desfazer não é guardado.
/// A gravação roda em segundo plano, uma de cada vez; <see cref="Flush"/> espera terminar (ao sair do app).
/// </summary>
internal static class EditSessions
{
    /// <summary>Quantas edições ficam guardadas (as mais recentes).</summary>
    public const int Keep = 30;

    // 2: anotações com "clipped" (cortadas por um recorte; as outras aumentam a tela). Na 1 todas eram cortadas.
    private const int Format = 2;
    private const string IndexName = "edicao.json";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly object Gate = new();

    // Edições pedidas e ainda não gravadas: reabrir o arquivo logo depois de fechar acha a edição aqui.
    private static readonly Dictionary<string, Entry> Waiting = new(StringComparer.Ordinal);

    // De que arquivo veio (ou para qual foi) cada base: reabrir e fechar sem girar nem ajustar não regrava
    // a imagem, só o JSON (uma captura com rolagem de 30.000 px levaria segundos para codificar).
    private static readonly ConditionalWeakTable<ImagePixels, string> StoredBase = new();

    private static Task _queue = Task.CompletedTask;

    /// <summary>Pasta das edições; null desliga (nos testes, e com a opção desligada). O App põe dados\edicoes.</summary>
    public static string? Folder { get; set; }

    /// <summary>
    /// Guarda a edição de <paramref name="file"/>. <paramref name="fileMatches"/>: o arquivo já tem esta edição
    /// gravada (foi salvo depois da última mudança), então arrastar ou salvar sem mudar nada pode usar o próprio arquivo.
    /// </summary>
    public static void Remember(string file, EditSnapshot snapshot, bool fileMatches)
    {
        if (Folder is not { } folder || Stamp(file) is not { } stamp)
            return;
        var token = DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture);
        var pasted = new List<(string Name, byte[] Png)>();
        JsonObject index;
        try
        {
            // Aqui, na thread da interface: a imagem colada pode não estar congelada.
            index = Describe(file, stamp, snapshot, fileMatches, image =>
            {
                var name = $"colada-{token}-{pasted.Count + 1}.png";
                pasted.Add((name, CaptureOutput.EncodePng(image)));
                return name;
            });
        }
        catch (Exception ex)
        {
            Log.Error($"Não deu para guardar a edição de {file}", ex);
            return;
        }
        var key = Key(file);
        var entry = new Entry(snapshot, fileMatches, stamp);
        lock (Gate)
            Waiting[key] = entry;
        Enqueue(() => Write(folder, key, file, entry, index, pasted, token));
    }

    /// <summary>
    /// A edição guardada de <paramref name="file"/>, se o arquivo continua como estava quando ela foi guardada.
    /// Se a base guardada for igual a <paramref name="filePixels"/> (o arquivo como abriu), volta essa mesma
    /// instância: apagar as anotações deixa a imagem sem edição, e a edição é esquecida em vez de guardada vazia.
    /// </summary>
    public static (EditSnapshot Snapshot, bool FileMatches)? Find(string file, ImagePixels? filePixels = null)
    {
        if (Folder is not { } folder || Stamp(file) is not { } stamp)
            return null;
        var key = Key(file);
        lock (Gate)
        {
            if (Waiting.TryGetValue(key, out var waiting))
            {
                if (waiting.Stamp != stamp)
                    return null;
                var snapshot = waiting.Snapshot;
                if (Same(snapshot.Pixels, filePixels))
                    snapshot = snapshot with { Pixels = filePixels! };
                return (snapshot, waiting.FileMatches);
            }
        }
        var dir = Path.Combine(folder, key);
        var indexPath = Path.Combine(dir, IndexName);
        if (!File.Exists(indexPath))
            return null;
        try
        {
            var index = JsonNode.Parse(File.ReadAllText(indexPath))!.AsObject();
            var version = index["version"]?.GetValue<int>();
            if (version is not (1 or Format)
                || !string.Equals(index["file"]?.GetValue<string>(), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
                return null;
            if ((index["fileLength"]!.GetValue<long>(), index["fileTime"]!.GetValue<long>()) != stamp)
            {
                // O arquivo foi mudado por outro programa (ou trocado por outro com o mesmo nome): a edição não vale mais.
                Log.Info($"{file} mudou desde a edição guardada; ela foi descartada");
                Enqueue(() => DeleteDir(dir));
                return null;
            }
            var basePath = Path.Combine(dir, FileName(index["base"]));
            var pixels = ImagePixels.From(Decode(basePath));
            if (pixels.Width != index["width"]!.GetValue<int>() || pixels.Height != index["height"]!.GetValue<int>())
                return null;
            if (Same(pixels, filePixels))
                pixels = filePixels!;
            StoredBase.AddOrUpdate(pixels, basePath);
            var annotations = index["annotations"]!.AsArray()
                .Select(node => Read(node!.AsObject(), name => Decode(Path.Combine(dir, name)), clippedByDefault: version == 1))
                .ToList();
            var crop = Box(index["crop"]);
            var bounds = new PixelRect((int)Math.Round(crop.X), (int)Math.Round(crop.Y), (int)Math.Round(crop.Width), (int)Math.Round(crop.Height))
                .Intersect(pixels.Full);
            FrameStyle? frame = index["frame"] is JsonObject f
                ? new FrameStyle(Int(f["background"]), Int(f["margin"]), Int(f["corners"]), Int(f["shadow"]), Int(f["ratio"]))
                : null;
            return (new EditSnapshot(pixels, annotations, bounds.IsEmpty ? pixels.Full : bounds, frame), index["fileMatches"]?.GetValue<bool>() == true);
        }
        catch (Exception ex)
        {
            Log.Error($"Não deu para ler a edição guardada de {file}", ex);
            return null;
        }
    }

    /// <summary>Esquece a edição de <paramref name="file"/> (as anotações foram todas apagadas, ou o arquivo foi para a Lixeira).</summary>
    public static void Forget(string file)
    {
        if (Folder is not { } folder)
            return;
        var key = Key(file);
        lock (Gate)
            Waiting.Remove(key);
        var dir = Path.Combine(folder, key);
        Enqueue(() => DeleteDir(dir));
    }

    /// <summary>Apaga todas as edições guardadas em <paramref name="folder"/> (a opção foi desligada).</summary>
    public static void Clear(string folder)
    {
        lock (Gate)
            Waiting.Clear();
        if (Directory.Exists(folder))
            Enqueue(() => DeleteDir(folder));
    }

    /// <summary>Espera as gravações pedidas terminarem (até <paramref name="timeout"/>).</summary>
    public static bool Flush(TimeSpan timeout)
    {
        Task queue;
        lock (Gate)
            queue = _queue;
        try
        {
            return queue.Wait(timeout);
        }
        catch (AggregateException)
        {
            return true; // cada passo já registra o próprio erro
        }
    }

    private static void Enqueue(Action action)
    {
        lock (Gate)
        {
            _queue = _queue.ContinueWith(_ =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Log.Error("Falha nas edições guardadas", ex);
                }
            }, TaskScheduler.Default);
        }
    }

    private static void Write(string folder, string key, string file, Entry entry, JsonObject index, List<(string Name, byte[] Png)> pasted, string token)
    {
        try
        {
            var dir = Path.Combine(folder, key);
            Directory.CreateDirectory(dir);
            var pixels = entry.Snapshot.Pixels;
            string baseName;
            if (StoredBase.TryGetValue(pixels, out var stored) && File.Exists(stored)
                && string.Equals(Path.GetDirectoryName(stored), dir, StringComparison.OrdinalIgnoreCase))
            {
                baseName = Path.GetFileName(stored);
            }
            else
            {
                baseName = $"base-{token}.png";
                var basePath = Path.Combine(dir, baseName);
                File.WriteAllBytes(basePath, EncodeBase(pixels));
                StoredBase.AddOrUpdate(pixels, basePath);
            }
            foreach (var (name, png) in pasted)
                File.WriteAllBytes(Path.Combine(dir, name), png);
            index["base"] = baseName;
            // O JSON por último (e trocado de uma vez): até aqui, o que estava guardado continua inteiro.
            SafeFile.WriteAllText(Path.Combine(dir, IndexName), index.ToJsonString(Json));
            var used = new HashSet<string>([IndexName, baseName, .. pasted.Select(p => p.Name)], StringComparer.OrdinalIgnoreCase);
            foreach (var old in Directory.EnumerateFiles(dir).Where(f => !used.Contains(Path.GetFileName(f))).ToList())
                TryDelete(old);
            Log.Info($"Edição guardada: {file} ({entry.Snapshot.Annotations.Count} anotações)");
            Prune(folder, key);
        }
        finally
        {
            lock (Gate)
            {
                if (Waiting.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                    Waiting.Remove(key);
            }
        }
    }

    /// <summary>Fica com as <see cref="Keep"/> mais recentes; as de arquivos apagados (e as gravações pela metade) saem.</summary>
    private static void Prune(string folder, string current)
    {
        var alive = new List<(DirectoryInfo Dir, DateTime When)>();
        foreach (var dir in new DirectoryInfo(folder).EnumerateDirectories())
        {
            var indexPath = Path.Combine(dir.FullName, IndexName);
            if (!File.Exists(indexPath))
            {
                if (dir.Name != current)
                    DeleteDir(dir.FullName);
                continue;
            }
            string? file = null;
            try
            {
                file = JsonNode.Parse(File.ReadAllText(indexPath))?["file"]?.GetValue<string>();
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException)
            {
            }
            // Pasta das capturas fora do ar (pendrive, unidade de rede): a edição fica; o arquivo pode voltar.
            if (file is null || (Directory.Exists(Path.GetDirectoryName(file)) && !File.Exists(file)))
            {
                DeleteDir(dir.FullName);
                continue;
            }
            alive.Add((dir, File.GetLastWriteTimeUtc(indexPath)));
        }
        foreach (var (dir, _) in alive.OrderByDescending(a => a.When).Skip(Keep))
            DeleteDir(dir.FullName);
    }

    private static JsonObject Describe(string file, (long Length, long Time) stamp, EditSnapshot snapshot, bool fileMatches, Func<BitmapSource, string> savePasted)
    {
        var annotations = new JsonArray();
        foreach (var annotation in snapshot.Annotations)
        {
            var described = Describe(annotation, savePasted);
            if (annotation.Clipped)
                described["clipped"] = true;
            annotations.Add(described);
        }
        var crop = snapshot.Crop;
        return new JsonObject
        {
            ["version"] = Format,
            ["file"] = Path.GetFullPath(file),
            ["fileLength"] = stamp.Length,
            ["fileTime"] = stamp.Time,
            ["fileMatches"] = fileMatches,
            ["width"] = snapshot.Pixels.Width,
            ["height"] = snapshot.Pixels.Height,
            ["crop"] = new JsonArray(crop.X, crop.Y, crop.Width, crop.Height),
            ["frame"] = snapshot.Frame is { } frame
                ? new JsonObject
                {
                    ["background"] = frame.Background,
                    ["margin"] = frame.Margin,
                    ["corners"] = frame.Corners,
                    ["shadow"] = frame.Shadow,
                    ["ratio"] = frame.Ratio,
                }
                : null,
            ["annotations"] = annotations,
        };
    }

    /// <summary>Uma anotação no formato do edicao.json (o quadro branco usa o mesmo, ver <c>Board.BoardFile</c>).</summary>
    internal static JsonObject DescribeAnnotation(Annotation annotation, Func<BitmapSource, string> savePasted) => Describe(annotation, savePasted);

    /// <summary>A anotação de um objeto do edicao.json; <paramref name="loadPasted"/> recebe o nome da imagem colada.</summary>
    internal static Annotation ReadAnnotation(JsonObject o, Func<string, BitmapSource> loadPasted) => Read(o, loadPasted);

    private static JsonObject Describe(Annotation annotation, Func<BitmapSource, string> savePasted) => annotation switch
    {
        ArrowAnnotation a => new()
        {
            ["type"] = "arrow", ["from"] = Pt(a.From), ["to"] = Pt(a.To), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness,
            ["control"] = a.Control is { } control ? Pt(control) : null, ["bothEnds"] = a.BothEnds,
        },
        LineAnnotation a => new() { ["type"] = "line", ["from"] = Pt(a.From), ["to"] = Pt(a.To), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness },
        MeasureAnnotation a => new() { ["type"] = "measure", ["from"] = Pt(a.From), ["to"] = Pt(a.To), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness },
        RectangleAnnotation a => new()
        {
            ["type"] = "rectangle", ["rect"] = Box(a.Rect), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness, ["fill"] = a.Fill.ToString(),
        },
        EllipseAnnotation a => new()
        {
            ["type"] = "ellipse", ["rect"] = Box(a.Rect), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness, ["fill"] = a.Fill.ToString(),
        },
        HighlightAnnotation a => new() { ["type"] = "highlight", ["rect"] = Box(a.Rect), ["color"] = Hex(a.Color) },
        RedactAnnotation a => new() { ["type"] = "redact", ["rect"] = Box(a.Rect), ["color"] = Hex(a.Color) },
        PixelateAnnotation a => new() { ["type"] = "pixelate", ["rect"] = Box(a.Rect), ["block"] = a.BlockSize, ["textOnly"] = a.TextOnly },
        BlurAnnotation a => new() { ["type"] = "blur", ["rect"] = Box(a.Rect), ["radius"] = a.Radius, ["textOnly"] = a.TextOnly },
        EraseAnnotation a => new() { ["type"] = "erase", ["rect"] = Box(a.Rect) },
        ImageAnnotation a => new()
        {
            ["type"] = "image", ["rect"] = Box(a.Rect), ["image"] = savePasted(a.Image),
            ["opacity"] = a.Opacity < 0.999 ? a.Opacity : null, // só translúcida: as edições de antes continuam iguais
        },
        CounterAnnotation a => new()
        {
            ["type"] = "counter", ["center"] = Pt(a.Center), ["number"] = a.Number, ["color"] = Hex(a.Color), ["radius"] = a.Radius,
        },
        SpotlightAnnotation a => new() { ["type"] = "spotlight", ["rect"] = Box(a.Rect), ["level"] = a.Level },
        MagnifierAnnotation a => new() { ["type"] = "magnifier", ["rect"] = Box(a.Rect), ["color"] = Hex(a.Color), ["level"] = a.Level },
        PointerAnnotation a => new()
        {
            ["type"] = "pointer", ["rect"] = Box(a.Rect), ["look"] = a.Look.ToString(), ["color"] = Hex(a.Color),
            ["image"] = a.Image is { } image ? savePasted(image) : null,
        },
        FreehandAnnotation a => new()
        {
            ["type"] = "pen", ["points"] = Points(a.Points), ["color"] = Hex(a.Color), ["thickness"] = a.Thickness,
        },
        TextAnnotation a => new()
        {
            ["type"] = "text", ["position"] = Pt(a.Position), ["text"] = a.Text, ["color"] = Hex(a.Color), ["fontSize"] = a.FontSize,
            ["look"] = a.Look.ToString(), ["font"] = a.Font, ["bold"] = a.Bold, ["width"] = a.Width,
        },
        _ => throw new NotSupportedException($"Anotação sem formato para guardar: {annotation.GetType().Name}"),
    };

    private static Annotation Read(JsonObject o, Func<string, BitmapSource> loadPasted, bool clippedByDefault)
    {
        var annotation = Read(o, loadPasted);
        return clippedByDefault || o["clipped"]?.GetValue<bool>() == true ? annotation with { Clipped = true } : annotation;
    }

    private static Annotation Read(JsonObject o, Func<string, BitmapSource> loadPasted) => o["type"]?.GetValue<string>() switch
    {
        "arrow" => new ArrowAnnotation(Pt(o["from"]), Pt(o["to"]), Hex(o["color"]), Num(o["thickness"]),
            o["control"] is JsonArray control ? Pt(control) : null, o["bothEnds"]?.GetValue<bool>() == true),
        "line" => new LineAnnotation(Pt(o["from"]), Pt(o["to"]), Hex(o["color"]), Num(o["thickness"])),
        "measure" => new MeasureAnnotation(Pt(o["from"]), Pt(o["to"]), Hex(o["color"]), Num(o["thickness"])),
        "rectangle" => new RectangleAnnotation(Box(o["rect"]), Hex(o["color"]), Num(o["thickness"]), Enum.Parse<ShapeFill>(o["fill"]!.GetValue<string>())),
        "ellipse" => new EllipseAnnotation(Box(o["rect"]), Hex(o["color"]), Num(o["thickness"]), Enum.Parse<ShapeFill>(o["fill"]!.GetValue<string>())),
        "highlight" => new HighlightAnnotation(Box(o["rect"]), Hex(o["color"])),
        "redact" => new RedactAnnotation(Box(o["rect"]), Hex(o["color"])),
        "pixelate" => new PixelateAnnotation(Box(o["rect"]), Int(o["block"]), o["textOnly"]?.GetValue<bool>() == true),
        "blur" => new BlurAnnotation(Box(o["rect"]), Int(o["radius"]), o["textOnly"]?.GetValue<bool>() == true),
        "erase" => new EraseAnnotation(Box(o["rect"])),
        "image" => new ImageAnnotation(Box(o["rect"]), loadPasted(FileName(o["image"])),
            o["opacity"] is { } opacity ? ImageAnnotation.ClampOpacity(Num(opacity)) : 1),
        "counter" => new CounterAnnotation(Pt(o["center"]), Int(o["number"]), Hex(o["color"]), Num(o["radius"])),
        "spotlight" => new SpotlightAnnotation(Box(o["rect"]), Int(o["level"])),
        "magnifier" => new MagnifierAnnotation(Box(o["rect"]), Hex(o["color"]), Int(o["level"])),
        "pointer" => new PointerAnnotation(Box(o["rect"]), Enum.Parse<PointerLook>(o["look"]!.GetValue<string>()), Hex(o["color"]),
            o["image"] is { } image ? loadPasted(FileName(image)) : null),
        "pen" => new FreehandAnnotation([.. o["points"]!.AsArray().Select(n => Pt(n))], Hex(o["color"]), Num(o["thickness"])),
        "text" => new TextAnnotation(Pt(o["position"]), o["text"]!.GetValue<string>(), Hex(o["color"]), Num(o["fontSize"]),
            Enum.Parse<TextLook>(o["look"]!.GetValue<string>()), o["font"]!.GetValue<string>(), o["bold"]!.GetValue<bool>(),
            o["width"] is { } width ? Num(width) : null),
        var type => throw new FormatException($"Tipo de anotação desconhecido: {type}"),
    };

    private static JsonArray Pt(Point p) => new(p.X, p.Y);

    private static JsonArray Points(Point[] points)
    {
        var array = new JsonArray();
        foreach (var point in points)
            array.Add(Pt(point));
        return array;
    }

    private static Point Pt(JsonNode? node)
    {
        var a = node!.AsArray();
        return new Point(Num(a[0]), Num(a[1]));
    }

    private static JsonArray Box(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private static Rect Box(JsonNode? node)
    {
        var a = node!.AsArray();
        return new Rect(Num(a[0]), Num(a[1]), Num(a[2]), Num(a[3]));
    }

    private static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color Hex(JsonNode? node)
    {
        var v = uint.Parse(node!.GetValue<string>().AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static double Num(JsonNode? node) => node!.GetValue<double>();

    private static int Int(JsonNode? node) => node!.GetValue<int>();

    /// <summary>Só o nome, sem pasta: o JSON aponta para arquivos da própria pasta da edição.</summary>
    private static string FileName(JsonNode? node)
    {
        var name = node!.GetValue<string>();
        return name.Length > 0 && Path.GetFileName(name) == name ? name : throw new FormatException($"Nome de arquivo inválido: {name}");
    }

    private static bool Same(ImagePixels a, ImagePixels? b) =>
        b is not null && (ReferenceEquals(a, b) || (a.Width == b.Width && a.Height == b.Height && a.Bgra.AsSpan().SequenceEqual(b.Bgra)));

    private static byte[] EncodeBase(ImagePixels pixels)
    {
        var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, pixels.HasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32,
            null, pixels.Bgra, pixels.Width * 4);
        return CaptureOutput.EncodePng(bitmap);
    }

    private static BitmapSource Decode(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        frame.Freeze();
        return frame;
    }

    /// <summary>Tamanho e data do arquivo: se mudarem, ele foi trocado por fora e a edição guardada não vale mais.</summary>
    private static (long Length, long Time)? Stamp(string file)
    {
        try
        {
            var info = new FileInfo(file);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>O nome da pasta da edição: um código do caminho completo (o caminho tem acentos, espaços e barras).</summary>
    private static string Key(string file) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant())))[..20].ToLowerInvariant();

    private static void DeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Não deu para apagar {dir}: {ex.Message}");
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record Entry(EditSnapshot Snapshot, bool FileMatches, (long Length, long Time) Stamp);
}
