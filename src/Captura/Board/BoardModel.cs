using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Captura.Editor;

namespace Captura.Board;

/// <summary>As ferramentas do quadro branco.</summary>
internal enum BoardTool
{
    Select,
    Hand,
    Pen,
    Highlighter,
    Eraser,
    Arrow,
    Line,
    Rectangle,
    Ellipse,
    Text,
    Note,
}

/// <summary>
/// Nota adesiva: um quadrado colorido com texto que quebra sozinho e diminui para caber (como a nota do tldraw).
/// <paramref name="Color"/> é a cor da barra; o fundo é a versão clara dela.
/// </summary>
internal sealed record NoteAnnotation(Rect Rect, string Text, Color Color) : BoxAnnotation(Rect)
{
    public const double DefaultSide = 200;
    private const double LargestFont = 24;
    private const double SmallestFont = 7;

    public override Annotation WithColor(Color color) => this with { Color = color };

    /// <summary>A folga entre a borda da nota e o texto.</summary>
    public double Padding => Math.Max(4, Math.Min(Rect.Width, Rect.Height) * 0.08);

    /// <summary>O fundo: a cor misturada com branco (o branco fica branco; o preto vira um cinza escuro).</summary>
    public Color Paper => Color.R + Color.G + Color.B < 0x60
        ? Color.FromRgb(0x42, 0x42, 0x42)
        : Color.FromRgb(Light(Color.R), Light(Color.G), Light(Color.B));

    public Color Ink => TextAnnotation.ContrastOn(Paper);

    private static byte Light(byte channel) => (byte)(channel + (255 - channel) * 0.55);

    /// <summary>O tamanho da letra que faz o texto caber na nota (começa no proporcional ao tamanho dela).</summary>
    public double FontSize => FitText().FontSize;

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var radius = Math.Min(8, Math.Min(Rect.Width, Rect.Height) / 10);
        var shadow = Rect;
        shadow.Offset(0, Math.Max(2, Rect.Height * 0.02));
        dc.DrawRoundedRectangle(Brush(Color.FromArgb(0x30, 0, 0, 0)), null, shadow, radius, radius);
        dc.DrawRoundedRectangle(Brush(Paper), null, Rect, radius, radius);
        if (Text.Length == 0)
            return;
        var text = FitText().Text;
        var origin = new Point(Rect.X + Padding, Rect.Y + Math.Max(Padding, (Rect.Height - text.Height) / 2));
        dc.PushClip(new RectangleGeometry(Rect));
        dc.DrawText(text, origin);
        dc.Pop();
    }

    private (FormattedText Text, double FontSize) FitText()
    {
        var width = Math.Max(1, Rect.Width - 2 * Padding);
        var height = Math.Max(1, Rect.Height - 2 * Padding);
        var size = Math.Max(SmallestFont, LargestFont * Math.Min(Rect.Width, Rect.Height) / DefaultSide);
        while (true)
        {
            var text = Format(width, size);
            if (size <= SmallestFont || (text.Height <= height && text.MinWidth <= width))
                return (text, size);
            size = Math.Max(SmallestFont, size * 0.9);
        }
    }

    private FormattedText Format(double width, double size)
    {
        var text = new FormattedText(Text.Length == 0 ? " " : Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            TextAnnotation.FaceOf(TextAnnotation.DefaultFont, bold: false), size, Brush(Ink), 1.0)
        {
            MaxTextWidth = width,
            TextAlignment = TextAlignment.Center,
        };
        return text;
    }
}

/// <summary>
/// Onde a vista do quadro está: o deslocamento (em pixels da tela) e o zoom. Um ponto do quadro vai para a
/// tela como <c>quadro × zoom + deslocamento</c>.
/// </summary>
internal readonly record struct BoardView(double X, double Y, double Zoom)
{
    public const double MinZoom = 0.1;
    public const double MaxZoom = 8;

    public static BoardView Default { get; } = new(0, 0, 1);

    public Matrix Matrix => new(Zoom, 0, 0, Zoom, X, Y);

    public Point ToScreen(Point world) => new(world.X * Zoom + X, world.Y * Zoom + Y);

    public Point ToWorld(Point screen) => new((screen.X - X) / Zoom, (screen.Y - Y) / Zoom);

    /// <summary>A parte do quadro que aparece numa tela de <paramref name="size"/>.</summary>
    public Rect Visible(Size size) => new(ToWorld(new Point(0, 0)), ToWorld(new Point(size.Width, size.Height)));

    public BoardView Pan(Vector screenDelta) => this with { X = X + screenDelta.X, Y = Y + screenDelta.Y };

    /// <summary>Outro zoom com o ponto da tela <paramref name="anchor"/> parado (o ponto sob o mouse continua sob ele).</summary>
    public BoardView ZoomAt(Point anchor, double zoom)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        var world = ToWorld(anchor);
        return new BoardView(anchor.X - world.X * zoom, anchor.Y - world.Y * zoom, zoom);
    }

    /// <summary>A vista que mostra <paramref name="area"/> inteira e centralizada (sem passar de 100% se <paramref name="atMost100"/>).</summary>
    public static BoardView Fit(Rect area, Size size, double margin = 48, bool atMost100 = true)
    {
        if (area.IsEmpty || size.Width <= 0 || size.Height <= 0)
            return Default;
        var zoom = Math.Min((size.Width - 2 * margin) / Math.Max(1, area.Width), (size.Height - 2 * margin) / Math.Max(1, area.Height));
        zoom = Math.Clamp(atMost100 ? Math.Min(1, zoom) : zoom, MinZoom, MaxZoom);
        var center = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        return new BoardView(size.Width / 2 - center.X * zoom, size.Height / 2 - center.Y * zoom, zoom);
    }

    /// <summary>O próximo degrau de zoom para cima ou para baixo (10%, 25%, 50%, 100%, 200%, 400%, 800%).</summary>
    public static double Step(double zoom, bool zoomIn)
    {
        double[] steps = [0.1, 0.25, 0.5, 1, 2, 4, 8];
        if (zoomIn)
            return steps.FirstOrDefault(s => s > zoom * 1.001, MaxZoom);
        return steps.LastOrDefault(s => s < zoom / 1.001, MinZoom);
    }
}

/// <summary>
/// O conteúdo do quadro: a lista das anotações (a última fica por cima) e o desfazer. Imutável como o do
/// editor: cada mudança é uma lista nova, e desfazer é voltar à anterior.
/// </summary>
internal sealed class BoardDocument
{
    private readonly Stack<IReadOnlyList<Annotation>> _undo = new();
    private readonly Stack<IReadOnlyList<Annotation>> _redo = new();

    public BoardDocument(IReadOnlyList<Annotation>? items = null) => Items = items ?? [];

    public IReadOnlyList<Annotation> Items { get; private set; }

    /// <summary>Sobe a cada mudança (inclusive desfazer): a gravação automática compara com a última gravada.</summary>
    public int Version { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public event Action? Changed;

    public void Commit(IReadOnlyList<Annotation> items)
    {
        if (ReferenceEquals(items, Items) || items.SequenceEqual(Items, ReferenceEqualityComparer.Instance))
            return;
        _undo.Push(Items);
        _redo.Clear();
        Items = items;
        Version++;
        Changed?.Invoke();
    }

    public void Add(params Annotation[] added) => Commit([.. Items, .. added]);

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        _redo.Push(Items);
        Items = _undo.Pop();
        Version++;
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        _undo.Push(Items);
        Items = _redo.Pop();
        Version++;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Troca o conteúdo todo (abrir outro quadro, quadro novo) e esquece o desfazer.</summary>
    public void Reset(IReadOnlyList<Annotation> items)
    {
        _undo.Clear();
        _redo.Clear();
        Items = items;
        Version++;
        Changed?.Invoke();
    }

    /// <summary>A lista com os itens das posições <paramref name="indices"/> trocados por <paramref name="replace"/>.</summary>
    public static IReadOnlyList<Annotation> Replace(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices, Func<Annotation, Annotation> replace)
    {
        var copy = items.ToArray();
        foreach (var i in indices)
            copy[i] = replace(copy[i]);
        return copy;
    }

    /// <summary>A lista sem as posições <paramref name="indices"/>.</summary>
    public static IReadOnlyList<Annotation> Remove(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices) =>
        [.. items.Where((_, i) => !indices.Contains(i))];

    /// <summary>
    /// Os itens escolhidos levados para cima de tudo (<paramref name="front"/>) ou para baixo de tudo, na mesma ordem
    /// entre eles; devolve também as posições novas deles.
    /// </summary>
    public static (IReadOnlyList<Annotation> Items, int[] Indices) Reorder(IReadOnlyList<Annotation> items, IReadOnlyCollection<int> indices, bool front)
    {
        var chosen = indices.Order().Select(i => items[i]).ToArray();
        var rest = items.Where((_, i) => !indices.Contains(i)).ToArray();
        Annotation[] result = front ? [.. rest, .. chosen] : [.. chosen, .. rest];
        var start = front ? rest.Length : 0;
        return (result, [.. Enumerable.Range(start, chosen.Length)]);
    }

    /// <summary>A caixa em volta de tudo (vazia num quadro vazio).</summary>
    public static Rect BoundsOf(IEnumerable<Annotation> items)
    {
        var bounds = Rect.Empty;
        foreach (var item in items)
            bounds.Union(item.Bounds);
        return bounds;
    }
}
