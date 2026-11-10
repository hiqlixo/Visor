using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Capture;

namespace Captura.Editor;

/// <summary>
/// A imagem em edição: os pixels da base (a captura ou o arquivo aberto, trocados só ao girar,
/// espelhar, redimensionar ou ajustar), a lista de anotações, o recorte e a moldura. Cada mudança
/// guarda o estado anterior para o desfazer.
/// </summary>
internal sealed class EditorDocument
{
    private readonly Stack<State> _undo = new();
    private readonly Stack<State> _redo = new();
    private State _state;

    public EditorDocument(BitmapSource image, string? path)
        : this(ImagePixels.From(image), path, null)
    {
    }

    public EditorDocument(ImagePixels pixels, string? path, BitmapMetadata? metadata)
    {
        Path = path;
        Metadata = metadata;
        _state = new State(pixels, [], pixels.Full, null, Matrix.Identity);
    }

    public event Action? Changed;

    public ImagePixels Pixels => _state.Pixels;

    public BitmapSource Image => Pixels.Bitmap;

    /// <summary>Arquivo de onde a captura veio (ou onde foi salva por último); null se ainda não existe.</summary>
    public string? Path { get; set; }

    /// <summary>Metadados do arquivo aberto (data da foto, câmera), regravados ao salvar em JPEG.</summary>
    public BitmapMetadata? Metadata { get; set; }

    public IReadOnlyList<Annotation> Annotations => _state.Annotations;

    public PixelRect Crop => _state.Crop;

    /// <summary>Moldura em volta da imagem, ou null.</summary>
    public FrameStyle? Frame => _state.Frame;

    /// <summary>Do canto da moldura até a imagem, em pixels (0 sem moldura); com proporção fixa, X e Y diferem.</summary>
    public (int X, int Y) FrameInset => Frame is { } frame ? Framing.Inset(frame, Crop) : (0, 0);

    /// <summary>Tamanho da imagem final: o recorte mais a margem da moldura.</summary>
    public (int Width, int Height) OutputSize
    {
        get
        {
            var (x, y) = FrameInset;
            return (Crop.Width + 2 * x, Crop.Height + 2 * y);
        }
    }

    /// <summary>
    /// Giros e espelhos desde que a imagem foi aberta, quando foram as únicas mudanças (sem
    /// anotação, recorte, moldura nem redimensionar); null se houve outra. Uma foto JPEG só girada
    /// é salva sem recodificar.
    /// </summary>
    public Matrix? Turn =>
        _state.Turn is { } turn && _state.Annotations.Length == 0 && _state.Crop == _state.Pixels.Full && _state.Frame is null ? turn : null;

    /// <summary>Muda a cada edição, desfazer ou refazer; serve para saber se há alterações não salvas.</summary>
    public int Version { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public void Add(Annotation annotation) => Commit(_state with { Annotations = [.. _state.Annotations, annotation] });

    public void Replace(int index, Annotation annotation)
    {
        var list = _state.Annotations.ToArray();
        list[index] = annotation;
        Commit(_state with { Annotations = list });
    }

    public void Remove(int index) =>
        Commit(_state with { Annotations = [.. _state.Annotations.Where((_, i) => i != index)] });

    /// <summary>Muda várias anotações de uma vez (um passo só no desfazer); se nenhuma mudou, nada acontece.</summary>
    public void Update(Func<Annotation, Annotation> change)
    {
        Annotation[] list = [.. _state.Annotations.Select(change)];
        if (!list.SequenceEqual(_state.Annotations))
            Commit(_state with { Annotations = list });
    }

    /// <summary>Troca a imagem inteira (outro arquivo da pasta); o desfazer começa do zero.</summary>
    public void Load(ImagePixels pixels, string? path, BitmapMetadata? metadata)
    {
        _undo.Clear();
        _redo.Clear();
        Path = path;
        Metadata = metadata;
        _state = new State(pixels, [], pixels.Full, null, Matrix.Identity);
        Version++;
        Changed?.Invoke();
    }

    /// <summary>O estado de agora (imutável), para guardar a edição ao fechar (<see cref="EditSessions"/>).</summary>
    public EditSnapshot Snapshot() => new(_state.Pixels, _state.Annotations, _state.Crop, _state.Frame);

    /// <summary>
    /// Volta a uma edição guardada desta imagem (a captura reaberta). É um passo do desfazer: Ctrl+Z mostra o
    /// arquivo como ele é, sem as anotações.
    /// </summary>
    public void Restore(EditSnapshot snapshot)
    {
        var crop = snapshot.Crop.Intersect(snapshot.Pixels.Full);
        Commit(new State(snapshot.Pixels, [.. snapshot.Annotations], crop.IsEmpty ? snapshot.Pixels.Full : crop, snapshot.Frame, null));
    }

    /// <summary>Gira 90°; anotações e recorte acompanham.</summary>
    public void Rotate(bool clockwise)
    {
        double width = Pixels.Width, height = Pixels.Height;
        Transform(Pixels.Rotate(clockwise), clockwise ? new Matrix(0, 1, -1, 0, height, 0) : new Matrix(0, -1, 1, 0, 0, width));
    }

    public void Flip(bool horizontal) =>
        Transform(Pixels.Flip(horizontal), horizontal ? new Matrix(-1, 0, 0, 1, Pixels.Width, 0) : new Matrix(1, 0, 0, -1, 0, Pixels.Height));

    /// <summary>
    /// Redimensiona para que o recorte atual fique com <paramref name="width"/>×<paramref name="height"/>
    /// (sem recorte, é a imagem inteira). Com recorte, só a parte recortada vira a nova imagem: antes a
    /// imagem inteira crescia junto, e ampliar um recorte de 100 px de uma foto de 12 MP para 1000 px
    /// gerava uma base de 40.000 × 30.000. Anotações e espessuras acompanham a escala; desfazer volta tudo.
    /// </summary>
    public void Resize(int width, int height)
    {
        var crop = Crop;
        if (width < 1 || height < 1 || (width == crop.Width && height == crop.Height))
            return;
        double sx = (double)width / crop.Width, sy = (double)height / crop.Height;
        var source = crop == Pixels.Full ? Pixels : Pixels.Crop(crop);
        var pixels = source.Resize(width, height);
        var m = new Matrix(sx, 0, 0, sy, -crop.X * sx, -crop.Y * sy);
        Commit(new State(pixels, [.. Annotations.Select(a => a.Map(m))], pixels.Full, Frame, null));
    }

    /// <summary>Troca os pixels da base por uma versão do mesmo tamanho (ajustes de cor); anotações e recorte ficam.</summary>
    public void ReplacePixels(ImagePixels pixels)
    {
        if (pixels.Width != Pixels.Width || pixels.Height != Pixels.Height)
            throw new ArgumentException("A imagem ajustada precisa ter o mesmo tamanho", nameof(pixels));
        Commit(_state with { Pixels = pixels, Turn = null });
    }

    private void Transform(ImagePixels pixels, Matrix m)
    {
        var crop = new Rect(Crop.X, Crop.Y, Crop.Width, Crop.Height);
        crop.Transform(m);
        var mapped = PixelRect.FromEdges((int)Math.Round(crop.Left), (int)Math.Round(crop.Top), (int)Math.Round(crop.Right), (int)Math.Round(crop.Bottom));
        var turn = _state.Turn * new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0);
        Commit(new State(pixels, [.. Annotations.Select(a => a.Map(m))], mapped.Intersect(pixels.Full), Frame, turn));
    }

    public void SetCrop(PixelRect crop)
    {
        var clamped = crop.Intersect(Pixels.Full);
        if (!clamped.IsEmpty && clamped != _state.Crop)
            Commit(_state with { Crop = clamped });
    }

    public void SetFrame(FrameStyle? frame)
    {
        if (frame != _state.Frame)
            Commit(_state with { Frame = frame });
    }

    public void Undo() => Swap(_undo, _redo);

    public void Redo() => Swap(_redo, _undo);

    private void Swap(Stack<State> from, Stack<State> to)
    {
        if (from.Count == 0)
            return;
        to.Push(_state);
        _state = from.Pop();
        Version++;
        Changed?.Invoke();
    }

    private void Commit(State next)
    {
        _undo.Push(_state);
        _redo.Clear();
        _state = next;
        Version++;
        Changed?.Invoke();
    }

    /// <param name="Turn">Giros e espelhos desde a abertura; null depois de redimensionar.</param>
    private sealed record State(ImagePixels Pixels, Annotation[] Annotations, PixelRect Crop, FrameStyle? Frame, Matrix? Turn);
}

/// <summary>Gera a imagem final (moldura + recorte + anotações) em pixels exatos da captura.</summary>
internal static class EditorRenderer
{
    public static BitmapSource Render(EditorDocument document)
    {
        var (width, height) = document.OutputSize;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            Draw(dc, document, document.Annotations);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);

        // Sem canal alfa quando a imagem é opaca (capturas, ou com moldura): o PNG fica menor e
        // é aceito em qualquer lugar. PNGs transparentes continuam transparentes.
        var format = document.Pixels.HasAlpha && document.Frame is null ? PixelFormats.Bgra32 : PixelFormats.Bgr32;
        var converted = new FormatConvertedBitmap(target, format, null, 0);
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);
        var result = BitmapSource.Create(width, height, 96, 96, format, null, pixels, width * 4);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// Desenha a imagem final em pixels de saída (0, 0 = canto da moldura, ou do recorte sem
    /// ela). O editor usa o mesmo desenho, com as anotações que estão na tela.
    /// </summary>
    /// <param name="overlay">Desenhado por cima, em coordenadas da imagem (prévia do recorte, seleção).</param>
    /// <param name="image">No lugar da imagem base (o quadro atual de um GIF animado).</param>
    public static void Draw(DrawingContext dc, EditorDocument document, IEnumerable<Annotation> annotations, Action<DrawingContext>? overlay = null, BitmapSource? image = null)
    {
        var crop = document.Crop;
        var (padX, padY) = document.FrameInset;
        var (width, height) = document.OutputSize;
        if (document.Frame is { } frame)
        {
            var area = new Rect(padX, padY, crop.Width, crop.Height);
            Framing.DrawBackdrop(dc, frame, new Rect(0, 0, width, height), area, document.Pixels, crop);
            dc.PushClip(Framing.ImageClip(frame, area, crop));
        }
        dc.PushTransform(new TranslateTransform(padX - crop.X, padY - crop.Y));
        dc.PushClip(new RectangleGeometry(new Rect(crop.X, crop.Y, crop.Width, crop.Height)));
        var full = new Rect(0, 0, document.Pixels.Width, document.Pixels.Height);
        dc.DrawImage(image ?? document.Image, full);
        var list = annotations as IReadOnlyCollection<Annotation> ?? annotations.ToList();
        foreach (var annotation in list)
            annotation.Render(dc, document.Pixels);
        Spotlights.Render(dc, list, full);
        overlay?.Invoke(dc);
        dc.Pop();
        dc.Pop();
        if (document.Frame is not null)
            dc.Pop();
    }
}
