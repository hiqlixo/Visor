using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Board;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// As anotações copiadas com Ctrl+C no editor ou no quadro, para o Ctrl+V de qualquer um dos dois (1.9.0). Os outros
/// programas recebem a imagem; aqui fica a cópia das anotações, que vale enquanto a área de transferência não mudar
/// (<c>GetClipboardSequenceNumber</c>: quem copiou passa o número de depois da cópia, quem cola passa o de agora).
/// <para>
/// Guarda duas listas: a do editor e a do quadro. O que só faz sentido em cima de uma imagem (esconder, borracha, lupa)
/// vai para o quadro como imagem do resultado, e o holofote fica de fora; a nota do quadro vai para o editor como
/// imagem, porque o edicao.json não tem nota.
/// </para>
/// </summary>
internal static class AnnotationClipboard
{
    private static Held? _held;

    private sealed record Held(IReadOnlyList<Annotation> ForEditor, IReadOnlyList<Annotation> ForBoard, uint Version)
    {
        public int Pastes { get; set; }
    }

    /// <summary>Guarda o que foi copiado no editor (<paramref name="image"/> é a base, para as que leem os pixels dela).</summary>
    public static void HoldFromEditor(IReadOnlyList<Annotation> items, ImagePixels image, uint version) =>
        // Cópias, não as próprias: a pixelização e o desfoque usam a instância como chave de um cache que segura a
        // imagem inteira, e ela ficaria na memória depois de fechar o editor.
        _held = new Held([.. items.Select(a => a with { Clipped = false })], ForBoard(items, image), version);

    /// <summary>Guarda o que foi copiado no quadro.</summary>
    public static void HoldFromBoard(IReadOnlyList<Annotation> items, uint version) =>
        _held = new Held(ForEditor(items), [.. items], version);

    public static void Forget() => _held = null;

    /// <summary>O que colar no editor, e quantas vezes já foi colado (contando esta), ou null se a área de transferência mudou.</summary>
    public static (IReadOnlyList<Annotation> Items, int Pastes)? TakeForEditor(uint version) => Take(version, h => h.ForEditor);

    /// <summary>O que colar no quadro, e quantas vezes já foi colado (contando esta), ou null se a área de transferência mudou.</summary>
    public static (IReadOnlyList<Annotation> Items, int Pastes)? TakeForBoard(uint version) => Take(version, h => h.ForBoard);

    private static (IReadOnlyList<Annotation>, int)? Take(uint version, Func<Held, IReadOnlyList<Annotation>> pick)
    {
        if (_held is not { } held || held.Version != version || pick(held).Count == 0)
            return null;
        held.Pastes++;
        return (pick(held), held.Pastes);
    }

    /// <summary>As do editor como ficam no quadro: as que leem a imagem viram a imagem do que mostram; o holofote sai.</summary>
    internal static IReadOnlyList<Annotation> ForBoard(IEnumerable<Annotation> items, ImagePixels image) =>
    [
        .. items.Where(a => a is not SpotlightAnnotation).Select(a => ReadsImage(a)
            ? (Annotation?)AsImage(a, image)
            // O quadro não tem o esconder: a tarja vira um retângulo cheio.
            : a is RedactAnnotation bar ? new RectangleAnnotation(bar.Covered, bar.Color, 1, ShapeFill.Solid)
            : a with { Clipped = false }).OfType<Annotation>(),
    ];

    /// <summary>
    /// "Abrir no quadro" (1.9.3): a imagem do editor (só a parte recortada) como um item, e as anotações soltas por
    /// cima, no mesmo lugar dela, para continuar editando no quadro. O que esconde (tarja, pixelização, desfoque,
    /// borracha) vai gravado nos pixels da imagem, junto do que estava embaixo dele (2.9.0): solto por cima, quem
    /// recebesse o .quadro só precisava arrastar o remendo para ver o original.
    /// </summary>
    internal static IReadOnlyList<Annotation> ForBoardWithImage(ImagePixels image, Capture.PixelRect crop, IEnumerable<Annotation> items)
    {
        var all = items.ToList();
        var burnt = Burnt(all);
        var area = new Rect(crop.X, crop.Y, crop.Width, crop.Height);
        BitmapSource picture;
        if (burnt.Count == 0)
        {
            picture = Board.BoardFile.Frozen(new CroppedBitmap(image.Bitmap, new Int32Rect(crop.X, crop.Y, crop.Width, crop.Height)));
            return [new ImageAnnotation(area, picture), .. ForBoard(all, image)];
        }
        var inCrop = area;
        foreach (var item in burnt)
        {
            // Uma captura colada na beirada passa da imagem, e a tarja em cima dela também.
            if (!item.Clipped && item.GrowsCanvas && !item.Bounds.IsEmpty)
                area.Union(item.Bounds);
        }
        area = new Rect(new Point(Math.Floor(area.Left), Math.Floor(area.Top)), new Point(Math.Ceiling(area.Right), Math.Ceiling(area.Bottom)));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-area.X, -area.Y));
            var clip = new RectangleGeometry(inCrop);
            dc.PushClip(clip);
            dc.DrawImage(image.Bitmap, new Rect(0, 0, image.Width, image.Height));
            dc.Pop();
            foreach (var item in burnt)
            {
                var clipped = item.Clipped || item.StaysInCrop;
                if (clipped)
                    dc.PushClip(clip);
                item.Render(dc, image);
                if (clipped)
                    dc.Pop();
            }
            dc.Pop();
        }
        var target = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        // Opaca como a captura (o PNG dentro do .quadro fica menor); com transparência ou sobras em volta, com alfa.
        picture = Board.BoardFile.Frozen(image.HasAlpha || area != inCrop ? target : new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0));
        return [new ImageAnnotation(area, picture), .. ForBoard(all.Except(burnt, ReferenceEqualityComparer.Instance).Cast<Annotation>(), image)];
    }

    /// <summary>As que escondem e as que estão embaixo delas, na ordem: soltas no quadro, as de baixo apareceriam de novo.</summary>
    private static List<Annotation> Burnt(List<Annotation> items)
    {
        var burnt = new List<Annotation>();
        var covers = new List<Rect>();
        for (var i = items.Count - 1; i >= 0; i--)
        {
            var item = items[i];
            if (item is RedactAnnotation or PixelateAnnotation or BlurAnnotation or EraseAnnotation)
                covers.Add(item.Bounds);
            else if (item is SpotlightAnnotation || !covers.Any(c => c.IntersectsWith(item.Bounds)))
                continue;
            burnt.Insert(0, item);
        }
        return burnt;
    }

    /// <summary>As do quadro como ficam no editor: a nota vira imagem.</summary>
    internal static IReadOnlyList<Annotation> ForEditor(IEnumerable<Annotation> items) =>
        [.. items.Select(a => a is NoteAnnotation ? (Annotation?)AsImage(a, null) : a).OfType<Annotation>()];

    /// <summary>As que desenham a partir dos pixels da imagem de baixo (fora do editor não teriam o que mostrar).</summary>
    internal static bool ReadsImage(Annotation item) => item is PixelateAnnotation or BlurAnnotation or EraseAnnotation or MagnifierAnnotation;

    /// <summary>A anotação desenhada numa imagem do tamanho dela (fundo transparente), no mesmo lugar; null se não tem área.</summary>
    internal static ImageAnnotation? AsImage(Annotation item, ImagePixels? image)
    {
        var bounds = item.Bounds;
        if (image is not null && ReadsImage(item))
            bounds.Intersect(new Rect(0, 0, image.Width, image.Height)); // fora da imagem, elas não desenham nada
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
            return null;
        var left = Math.Floor(bounds.X);
        var top = Math.Floor(bounds.Y);
        var width = (int)Math.Ceiling(bounds.Right - left);
        var height = (int)Math.Ceiling(bounds.Bottom - top);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-left, -top));
            item.Render(dc, image ?? Blank);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return new ImageAnnotation(new Rect(left, top, width, height), bitmap);
    }

    private static readonly ImagePixels Blank = ImagePixels.FromBgra(new byte[4], 1, 1, hasAlpha: true);

    /// <summary>
    /// As anotações coladas deslocadas <paramref name="offset"/>; se assim ficam fora de <paramref name="visible"/>,
    /// o grupo vai para o meio dele (vieram da outra tela, de outro lugar).
    /// </summary>
    public static IReadOnlyList<Annotation> Place(IReadOnlyList<Annotation> items, Vector offset, Rect visible)
    {
        var moved = items.Select(a => a.Offset(offset)).ToList();
        var bounds = Rect.Empty;
        foreach (var item in moved)
            bounds.Union(item.Bounds);
        if (bounds.IsEmpty || visible.IsEmpty || bounds.IntersectsWith(visible))
            return moved;
        var shift = new Point(visible.X + visible.Width / 2, visible.Y + visible.Height / 2) - new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return [.. moved.Select(a => a.Offset(shift))];
    }
}
