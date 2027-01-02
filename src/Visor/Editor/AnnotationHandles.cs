using System.Windows;
using System.Windows.Input;

namespace Visor.Editor;

/// <summary>As alças da anotação selecionada: pontas, cantos, lados, o meio da seta e o tamanho.</summary>
internal enum Handle
{
    None,
    Start,
    End,
    Bend,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,
    Scale,
}

/// <summary>
/// Onde ficam as alças de cada anotação e o que arrastar cada uma faz. Seta e linha: as pontas (e o
/// meio da seta, que entorta); retângulos e afins: cantos e lados; texto e contador: o tamanho.
/// </summary>
internal static class AnnotationHandles
{
    private const double MinimumSide = 3;

    public static IReadOnlyList<(Handle Kind, Point At)> Of(Annotation annotation) => annotation switch
    {
        ArrowAnnotation arrow => [(Handle.Start, arrow.From), (Handle.End, arrow.To), (Handle.Bend, arrow.Middle)],
        LineAnnotation line => [(Handle.Start, line.From), (Handle.End, line.To)],
        MeasureAnnotation measure => [(Handle.Start, measure.From), (Handle.End, measure.To)],
        // Imagem colada: só os cantos, que mantêm a proporção (os lados a deformariam).
        ImageAnnotation image => [.. Box(image.Rect).Where(h => IsCorner(h.Item1))],
        PointerAnnotation pointer => [.. Box(pointer.Rect).Where(h => IsCorner(h.Item1))],
        MagnifierAnnotation lens => [.. Box(lens.Rect).Where(h => IsCorner(h.Item1))], // continua redonda (Shift solta)
        BoxAnnotation box => Box(box.Rect),
        // Texto: os lados mudam a largura da caixa (as linhas quebram); os cantos mudam a letra.
        TextAnnotation text => [.. Box(text.Bounds).Where(h => h.Item1 is not (Handle.Top or Handle.Bottom))],
        CounterAnnotation counter => [(Handle.Scale, counter.Center + new Vector(counter.Radius, counter.Radius) * 0.7071)],
        _ => [],
    };

    /// <summary>A alça sob o ponto (alcance em pixels da imagem), ou None.</summary>
    public static Handle At(Annotation annotation, Point point, double reach)
    {
        var best = Handle.None;
        var distance = reach;
        foreach (var (kind, at) in Of(annotation))
        {
            var d = (point - at).Length;
            if (d <= distance)
            {
                best = kind;
                distance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// A anotação com a alça levada até <paramref name="point"/>. Shift: setas e linhas em ângulos
    /// de 45°, cantos mantendo a proporção (numa imagem colada, a proporção já é mantida e o Shift solta).
    /// </summary>
    /// <param name="snap">Perto da reta (em pixels da imagem), a seta entortada volta a ser reta.</param>
    public static Annotation Drag(Annotation original, Handle handle, Point point, bool shift, double snap) => original switch
    {
        ArrowAnnotation arrow when handle == Handle.Bend => arrow.BentThrough(point, snap),
        ArrowAnnotation arrow when handle == Handle.Start => arrow with { From = shift ? Geometry2D.SnapAngle(arrow.To, point) : point },
        ArrowAnnotation arrow when handle == Handle.End => arrow with { To = shift ? Geometry2D.SnapAngle(arrow.From, point) : point },
        LineAnnotation line when handle == Handle.Start => line with { From = shift ? Geometry2D.SnapAngle(line.To, point) : point },
        LineAnnotation line when handle == Handle.End => line with { To = shift ? Geometry2D.SnapAngle(line.From, point) : point },
        MeasureAnnotation measure when handle == Handle.Start => measure with { From = MeasureAnnotation.Snap(measure.To, point, shift) },
        MeasureAnnotation measure when handle == Handle.End => measure with { To = MeasureAnnotation.Snap(measure.From, point, shift) },
        BoxAnnotation box => box with { Rect = Resize(box.Rect, handle, point, keepRatio: box is ImageAnnotation or MagnifierAnnotation or PointerAnnotation ? !shift : shift) },
        TextAnnotation text when handle == Handle.Scale || IsCorner(handle) => ScaleText(text, handle, point),
        TextAnnotation text when handle is Handle.Left or Handle.Right => Rewrap(text, handle, point),
        CounterAnnotation counter when handle == Handle.Scale =>
            counter with { Radius = Math.Clamp((point - counter.Center).Length, 6, 240) },
        _ => original,
    };

    public static Cursor CursorFor(Handle handle) => handle switch
    {
        Handle.TopLeft or Handle.BottomRight or Handle.Scale => Cursors.SizeNWSE,
        Handle.TopRight or Handle.BottomLeft => Cursors.SizeNESW,
        Handle.Top or Handle.Bottom => Cursors.SizeNS,
        Handle.Left or Handle.Right => Cursors.SizeWE,
        _ => Cursors.Hand,
    };

    private static bool IsCorner(Handle handle) => handle is Handle.TopLeft or Handle.TopRight or Handle.BottomRight or Handle.BottomLeft;

    /// <summary>Alças redondas (pontos) ou quadradas (cantos e lados de caixas)?</summary>
    public static bool IsPoint(Handle handle) => handle is Handle.Start or Handle.End or Handle.Bend or Handle.Scale;

    private static (Handle, Point)[] Box(Rect r)
    {
        double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        return
        [
            (Handle.TopLeft, r.TopLeft), (Handle.Top, new Point(cx, r.Top)), (Handle.TopRight, r.TopRight),
            (Handle.Right, new Point(r.Right, cy)), (Handle.BottomRight, r.BottomRight), (Handle.Bottom, new Point(cx, r.Bottom)),
            (Handle.BottomLeft, r.BottomLeft), (Handle.Left, new Point(r.Left, cy)),
        ];
    }

    /// <summary>O retângulo com o canto ou lado da alça levado ao ponto; o lado oposto fica parado.</summary>
    private static Rect Resize(Rect rect, Handle handle, Point point, bool keepRatio)
    {
        double left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom;
        switch (handle)
        {
            case Handle.TopLeft: (left, top) = (point.X, point.Y); break;
            case Handle.Top: top = point.Y; break;
            case Handle.TopRight: (right, top) = (point.X, point.Y); break;
            case Handle.Right: right = point.X; break;
            case Handle.BottomRight: (right, bottom) = (point.X, point.Y); break;
            case Handle.Bottom: bottom = point.Y; break;
            case Handle.BottomLeft: (left, bottom) = (point.X, point.Y); break;
            case Handle.Left: left = point.X; break;
            default: return rect;
        }
        var corner = handle is Handle.TopLeft or Handle.TopRight or Handle.BottomRight or Handle.BottomLeft;
        if (keepRatio && corner && rect.Width > 0 && rect.Height > 0)
        {
            // O lado que mais andou manda; o outro acompanha na proporção original.
            var ratio = rect.Width / rect.Height;
            var width = Math.Abs(right - left);
            var height = Math.Abs(bottom - top);
            if (width / ratio > height)
                height = width / ratio;
            else
                width = height * ratio;
            var anchorX = handle is Handle.TopLeft or Handle.BottomLeft ? rect.Right : rect.Left;
            var anchorY = handle is Handle.TopLeft or Handle.TopRight ? rect.Bottom : rect.Top;
            var signX = point.X >= anchorX ? 1 : -1;
            var signY = point.Y >= anchorY ? 1 : -1;
            (left, right) = (anchorX, anchorX + signX * width);
            (top, bottom) = (anchorY, anchorY + signY * height);
        }
        var resized = new Rect(new Point(left, top), new Point(right, bottom));
        if (resized.Width < MinimumSide)
            resized.Width = MinimumSide;
        if (resized.Height < MinimumSide)
            resized.Height = MinimumSide;
        return resized;
    }

    /// <summary>
    /// Puxar um lado (ou um canto) do texto muda a largura da caixa, e as linhas quebram de novo entre as palavras; o
    /// tamanho da letra fica. O lado oposto fica parado; a altura acompanha o número de linhas.
    /// </summary>
    private static TextAnnotation Rewrap(TextAnnotation text, Handle handle, Point point)
    {
        var bounds = text.Bounds;
        var inner = text.TextRect();
        if (handle is Handle.Left or Handle.TopLeft or Handle.BottomLeft)
        {
            // A borda do estilo (contorno, etiqueta) fica por fora: o ponto é a borda de fora, a conta é por dentro.
            var right = inner.Right;
            var left = Math.Min(point.X + (inner.Left - bounds.Left), right - text.MinWidth);
            return text with { Position = new Point(left, text.Position.Y), Width = right - left };
        }
        var width = Math.Max(point.X - (bounds.Right - inner.Right) - inner.Left, text.MinWidth);
        return text with { Width = width };
    }

    /// <summary>
    /// Um canto do texto muda o tamanho da letra na mesma proporção, e o canto oposto fica onde estava (como
    /// redimensionar uma caixa). Conta só o quanto o ponto andou na direção da diagonal: passar para trás do canto
    /// oposto diminui, não aumenta de novo. <see cref="Handle.Scale"/> vale como o canto de baixo à direita.
    /// </summary>
    private static TextAnnotation ScaleText(TextAnnotation text, Handle handle, Point point)
    {
        var bounds = text.Bounds;
        var (corner, anchor) = Diagonal(bounds, handle);
        var diagonal = corner - anchor;
        if (diagonal.LengthSquared < 1)
            return text;
        var ratio = Vector.Multiply(point - anchor, diagonal) / diagonal.LengthSquared;
        var size = Math.Clamp(text.FontSize * ratio, 6, 400);
        // A caixa com largura cresce junto, para as linhas quebrarem nos mesmos lugares.
        var scaled = text with { FontSize = size, Width = text.Width * (size / text.FontSize) };
        return scaled with { Position = scaled.Position + (anchor - Diagonal(scaled.Bounds, handle).Anchor) };
    }

    /// <summary>O canto da alça e o oposto, que fica parado.</summary>
    internal static (Point Corner, Point Anchor) Diagonal(Rect r, Handle handle) => handle switch
    {
        Handle.TopLeft => (r.TopLeft, r.BottomRight),
        Handle.TopRight => (r.TopRight, r.BottomLeft),
        Handle.BottomLeft => (r.BottomLeft, r.TopRight),
        _ => (r.BottomRight, r.TopLeft),
    };
}
