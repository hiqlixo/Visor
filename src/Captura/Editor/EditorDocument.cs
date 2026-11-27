using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Annotating;
using Captura.Capture;

namespace Captura.Editor;

/// <summary>
/// A imagem em edição: os pixels da base (a captura ou o arquivo aberto, trocados só ao girar,
/// espelhar, redimensionar ou ajustar), a lista de anotações, o recorte e a moldura. Cada mudança
/// guarda o estado anterior para o desfazer. Uma anotação desenhada para fora da imagem aumenta a tela
/// (<see cref="Extent"/>), como no Shottr 1.10; o que sobra em volta da imagem ganha a cor da borda dela.
/// </summary>
internal sealed class EditorDocument
{
    /// <summary>Quanto a tela pode crescer para cada lado, em pixels.</summary>
    public const int MaxGrowth = 6000;

    /// <summary>
    /// Quanto uma anotação precisa passar da borda para a tela crescer daquele lado: menos que isso (o traço de um
    /// retângulo em volta de algo encostado na borda) continua cortado, como antes.
    /// </summary>
    public const int MinOverflow = 12;

    /// <summary>A folga entre a anotação e a nova borda da tela.</summary>
    public const int GrowthPadding = 16;

    private readonly Stack<State> _undo = new();
    private readonly Stack<State> _redo = new();
    private State _state;
    private State? _extentOf;   // o estado para o qual _extent foi calculado
    private PixelRect _extent;
    private (ImagePixels Pixels, PixelRect Crop)? _colorOf;
    private Color _canvasColor;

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

    /// <summary>
    /// A tela, em pixels da imagem: o recorte, aumentado para os lados em que alguma anotação passou da borda
    /// (as <see cref="Annotation.GrowsCanvas"/> que não são <see cref="Annotation.Clipped"/>). Diminui sozinha
    /// quando a anotação volta para dentro ou é apagada.
    /// </summary>
    public PixelRect Extent
    {
        get
        {
            if (!ReferenceEquals(_extentOf, _state))
            {
                _extent = ExtentOf(_state.Crop, _state.Annotations);
                _extentOf = _state;
            }
            return _extent;
        }
    }

    /// <summary>A tela com <paramref name="annotations"/> (as da tela durante um arrasto, com a prévia): nunca menor que <see cref="Extent"/>.</summary>
    public PixelRect ExtentWith(IEnumerable<Annotation> annotations)
    {
        var extent = Extent;
        var shown = ExtentOf(Crop, annotations);
        return PixelRect.FromEdges(Math.Min(extent.X, shown.X), Math.Min(extent.Y, shown.Y), Math.Max(extent.Right, shown.Right), Math.Max(extent.Bottom, shown.Bottom));
    }

    /// <summary>O recorte aumentado pelas anotações que passam da borda (ver <see cref="Extent"/>).</summary>
    public static PixelRect ExtentOf(PixelRect crop, IEnumerable<Annotation> annotations)
    {
        int left = crop.X, top = crop.Y, right = crop.Right, bottom = crop.Bottom;
        foreach (var annotation in annotations)
        {
            if (annotation.Clipped || !annotation.GrowsCanvas)
                continue;
            var b = annotation.Bounds;
            if (b.IsEmpty || double.IsNaN(b.X) || double.IsInfinity(b.Width) || double.IsInfinity(b.Height))
                continue;
            if (crop.X - b.Left >= MinOverflow)
                left = Math.Min(left, (int)Math.Floor(b.Left) - GrowthPadding);
            if (crop.Y - b.Top >= MinOverflow)
                top = Math.Min(top, (int)Math.Floor(b.Top) - GrowthPadding);
            if (b.Right - crop.Right >= MinOverflow)
                right = Math.Max(right, (int)Math.Ceiling(b.Right) + GrowthPadding);
            if (b.Bottom - crop.Bottom >= MinOverflow)
                bottom = Math.Max(bottom, (int)Math.Ceiling(b.Bottom) + GrowthPadding);
        }
        return PixelRect.FromEdges(Math.Max(left, crop.X - MaxGrowth), Math.Max(top, crop.Y - MaxGrowth),
            Math.Min(right, crop.Right + MaxGrowth), Math.Min(bottom, crop.Bottom + MaxGrowth));
    }

    /// <summary>
    /// A cor da tela em volta da imagem quando ela cresce: a da borda do recorte, se ao menos 60% dela for de uma
    /// cor (o fundo de um print), ou branco. Imagem transparente continua transparente.
    /// </summary>
    public Color CanvasColor
    {
        get
        {
            if (_colorOf is not { } of || !ReferenceEquals(of.Pixels, Pixels) || of.Crop != Crop)
            {
                _canvasColor = BorderColor(Pixels, Crop);
                _colorOf = (Pixels, Crop);
            }
            return _canvasColor;
        }
    }

    internal static Color BorderColor(ImagePixels pixels, PixelRect crop)
    {
        if (pixels.HasAlpha)
            return Colors.Transparent;
        var bgra = pixels.Bgra;
        var ring = new List<uint>(2 * (crop.Width + crop.Height));
        void Add(int x, int y)
        {
            var i = (y * pixels.Width + x) * 4;
            ring.Add((uint)(bgra[i] | bgra[i + 1] << 8 | bgra[i + 2] << 16));
        }
        for (var x = crop.X; x < crop.Right; x++)
        {
            Add(x, crop.Y);
            if (crop.Height > 1)
                Add(x, crop.Bottom - 1);
        }
        for (var y = crop.Y + 1; y < crop.Bottom - 1; y++)
        {
            Add(crop.X, y);
            if (crop.Width > 1)
                Add(crop.Right - 1, y);
        }
        if (ring.Count == 0)
            return Colors.White;
        var colors = ring.ToArray();
        var median = Eraser.Median(colors);
        return colors.Count(c => Eraser.Close(c, median)) >= colors.Length * Eraser.SolidShare
            ? Color.FromRgb((byte)(median >> 16), (byte)(median >> 8), (byte)median)
            : Colors.White;
    }

    /// <summary>Do canto da moldura até a tela, em pixels (0 sem moldura); com proporção fixa, X e Y diferem.</summary>
    public (int X, int Y) FrameInset => Frame is { } frame ? Framing.Inset(frame, Extent) : (0, 0);

    /// <summary>Tamanho da imagem final: a tela (o recorte, aumentado pelas anotações de fora) mais a margem da moldura.</summary>
    public (int Width, int Height) OutputSize
    {
        get
        {
            var (x, y) = FrameInset;
            var extent = Extent;
            return (extent.Width + 2 * x, extent.Height + 2 * y);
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

    /// <summary>Uma anotação nova (desenhada, colada ou duplicada): passando da borda, aumenta a tela, mesmo que a original estivesse cortada.</summary>
    public void Add(Annotation annotation) =>
        Commit(_state with { Annotations = [.. _state.Annotations, annotation.Clipped ? annotation with { Clipped = false } : annotation] });

    /// <summary>Troca a anotação (movida, editada, convertida); uma que o recorte cortava continua cortada.</summary>
    public void Replace(int index, Annotation annotation)
    {
        var list = _state.Annotations.ToArray();
        list[index] = KeepClipped(list[index], annotation);
        Commit(_state with { Annotations = list });
    }

    private static Annotation KeepClipped(Annotation before, Annotation after) =>
        before.Clipped && !after.Clipped ? after with { Clipped = true } : after;

    public void Remove(int index) =>
        Commit(_state with { Annotations = [.. _state.Annotations.Where((_, i) => i != index)] });

    /// <summary>Várias anotações novas num passo só do desfazer (coladas, duplicadas ou levadas com Alt + arrasto).</summary>
    public void AddMany(IEnumerable<Annotation> annotations)
    {
        Annotation[] added = [.. annotations.Select(a => a.Clipped ? a with { Clipped = false } : a)];
        if (added.Length > 0)
            Commit(_state with { Annotations = [.. _state.Annotations, .. added] });
    }

    /// <summary>Troca as anotações das posições escolhidas (movidas, recoloridas) num passo só; as cortadas continuam cortadas.</summary>
    public void ReplaceMany(IReadOnlyCollection<int> indices, Func<Annotation, Annotation> change)
    {
        var before = _state.Annotations;
        Annotation[] list = [.. AnnotationList.Replace(before, indices, a => KeepClipped(a, change(a)))];
        if (!list.SequenceEqual(before))
            Commit(_state with { Annotations = list });
    }

    /// <summary>Tira as anotações das posições escolhidas, num passo só.</summary>
    public void RemoveMany(IReadOnlyCollection<int> indices)
    {
        if (indices.Count > 0)
            Commit(_state with { Annotations = [.. AnnotationList.Remove(_state.Annotations, indices)] });
    }

    /// <summary>Leva as escolhidas para cima de tudo (<paramref name="front"/>) ou para baixo; devolve as posições novas delas.</summary>
    public int[] Reorder(IReadOnlyCollection<int> indices, bool front)
    {
        var (items, moved) = AnnotationList.Reorder(_state.Annotations, indices, front);
        if (!items.SequenceEqual(_state.Annotations))
            Commit(_state with { Annotations = [.. items] });
        return moved;
    }

    /// <summary>Muda várias anotações de uma vez (um passo só no desfazer); se nenhuma mudou, nada acontece.</summary>
    public void Update(Func<Annotation, Annotation> change)
    {
        Annotation[] list = [.. _state.Annotations.Select(a => KeepClipped(a, change(a)))];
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

    /// <summary>
    /// Recorta (dentro da imagem). As anotações que já existem ficam cortadas pelo recorte (<see cref="Annotation.Clipped"/>):
    /// a tela volta ao tamanho dele; as desenhadas depois para fora aumentam de novo.
    /// </summary>
    public void SetCrop(PixelRect crop)
    {
        var clamped = crop.Intersect(Pixels.Full);
        if (!clamped.IsEmpty && (clamped != _state.Crop || Extent != _state.Crop))
            Commit(_state with { Crop = clamped, Annotations = [.. _state.Annotations.Select(a => a.Clipped ? a : a with { Clipped = true })] });
    }

    /// <summary>Tem anotações para achatar.</summary>
    public bool CanFlatten => _state.Annotations.Length > 0;

    /// <summary>
    /// Achata as anotações na imagem (como o "Flatten" do Shottr 1.10): a tela inteira, com o recorte e o que cresceu
    /// em volta, vira a nova imagem base, sem anotações. A moldura fica. Desfazer volta a ter as anotações.
    /// </summary>
    public bool Flatten()
    {
        if (!CanFlatten)
            return false;
        var extent = Extent;
        var bitmap = EditorRenderer.RenderContent(this, Annotations, extent);
        var bgra = new byte[extent.Width * extent.Height * 4];
        bitmap.CopyPixels(bgra, extent.Width * 4, 0);
        var pixels = ImagePixels.FromBgra(bgra, extent.Width, extent.Height, Pixels.HasAlpha);
        Commit(new State(pixels, [], pixels.Full, Frame, null));
        return true;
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

/// <summary>Gera a imagem final (moldura + tela + anotações) em pixels exatos da captura.</summary>
internal static class EditorRenderer
{
    public static BitmapSource Render(EditorDocument document)
    {
        var (width, height) = document.OutputSize;
        // Sem canal alfa quando a imagem é opaca (capturas, ou com moldura): o PNG fica menor e
        // é aceito em qualquer lugar. PNGs transparentes continuam transparentes.
        return ToBitmap(width, height, document.Pixels.HasAlpha && document.Frame is null, dc => Draw(dc, document, document.Annotations));
    }

    /// <summary>Só a tela <paramref name="extent"/> (pixels da imagem), sem moldura: o que <see cref="EditorDocument.Flatten"/> põe na base.</summary>
    public static BitmapSource RenderContent(EditorDocument document, IReadOnlyCollection<Annotation> annotations, PixelRect extent) =>
        ToBitmap(extent.Width, extent.Height, document.Pixels.HasAlpha, dc =>
        {
            dc.PushTransform(new TranslateTransform(-extent.X, -extent.Y));
            DrawContent(dc, document, annotations, extent, null);
            dc.Pop();
        });

    private static BitmapSource ToBitmap(int width, int height, bool alpha, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var format = alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32;
        var converted = new FormatConvertedBitmap(target, format, null, 0);
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);
        var result = BitmapSource.Create(width, height, 96, 96, format, null, pixels, width * 4);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// Desenha a imagem final em pixels de saída (0, 0 = canto da moldura, ou da tela sem
    /// ela). O editor usa o mesmo desenho, com as anotações que estão na tela; durante um arrasto para fora
    /// da imagem, a tela mostrada passa da de agora (para a esquerda e para cima, em coordenadas negativas).
    /// </summary>
    /// <param name="overlay">Desenhado por cima, em coordenadas da imagem (prévia do recorte, seleção), sem corte.</param>
    /// <param name="image">No lugar da imagem base (o quadro atual de um GIF animado).</param>
    public static void Draw(DrawingContext dc, EditorDocument document, IEnumerable<Annotation> annotations, Action<DrawingContext>? overlay = null, BitmapSource? image = null)
    {
        var list = annotations as IReadOnlyCollection<Annotation> ?? annotations.ToList();
        var extent = document.Extent;
        var shown = ReferenceEquals(list, document.Annotations) ? extent : document.ExtentWith(list);
        var (padX, padY) = document.FrameInset;
        var (width, height) = document.OutputSize;
        if (document.Frame is { } frame)
            Framing.DrawBackdrop(dc, frame, new Rect(0, 0, width, height), new Rect(padX, padY, extent.Width, extent.Height), document.Pixels, document.Crop, extent);
        dc.PushTransform(new TranslateTransform(padX - extent.X, padY - extent.Y));
        DrawContent(dc, document, list, shown, image);
        overlay?.Invoke(dc);
        dc.Pop();
    }

    /// <summary>A tela em coordenadas da imagem: fundo, a imagem no recorte e as anotações, cortados à tela (com os cantos da moldura).</summary>
    private static void DrawContent(DrawingContext dc, EditorDocument document, IReadOnlyCollection<Annotation> list, PixelRect canvas, BitmapSource? image)
    {
        var crop = document.Crop;
        var area = new Rect(canvas.X, canvas.Y, canvas.Width, canvas.Height);
        var cropArea = new RectangleGeometry(new Rect(crop.X, crop.Y, crop.Width, crop.Height));
        cropArea.Freeze();
        dc.PushClip(document.Frame is { } frame ? Framing.ImageClip(frame, area, canvas) : new RectangleGeometry(area));
        if (canvas != crop)
            dc.DrawRectangle(Fill(document.CanvasColor), null, area);
        dc.PushClip(cropArea);
        dc.DrawImage(image ?? document.Image, new Rect(0, 0, document.Pixels.Width, document.Pixels.Height));
        dc.Pop();
        // As que mexem nos pixels, o marca-texto e as que já estavam num recorte ficam dentro do recorte;
        // as outras podem ir até a borda da tela.
        var inCrop = false;
        foreach (var annotation in list)
        {
            var clip = annotation.Clipped || !annotation.GrowsCanvas;
            if (clip != inCrop)
            {
                if (inCrop)
                    dc.Pop();
                else
                    dc.PushClip(cropArea);
                inCrop = clip;
            }
            annotation.Render(dc, document.Pixels);
        }
        if (inCrop)
            dc.Pop();
        Spotlights.Render(dc, list, area);
        dc.Pop();
    }

    private static SolidColorBrush Fill(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
