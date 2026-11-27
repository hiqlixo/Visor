using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Captura.Board;
using Captura.Editor;

namespace Captura.Annotating;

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
            : a with { Clipped = false }).OfType<Annotation>(),
    ];

    /// <summary>
    /// "Abrir no quadro" (1.9.3): a imagem do editor (só a parte recortada, sem as anotações) como um item, e as
    /// anotações soltas por cima, no mesmo lugar dela, para continuar editando no quadro.
    /// </summary>
    internal static IReadOnlyList<Annotation> ForBoardWithImage(ImagePixels image, Capture.PixelRect crop, IEnumerable<Annotation> items)
    {
        var picture = Board.BoardFile.Frozen(new CroppedBitmap(image.Bitmap, new Int32Rect(crop.X, crop.Y, crop.Width, crop.Height)));
        return [new ImageAnnotation(new Rect(crop.X, crop.Y, crop.Width, crop.Height), picture), .. ForBoard(items, image)];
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
