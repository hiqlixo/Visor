using System.Windows.Media;
using Visor.Board;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// A cor, o tamanho (nível 0 a 2 da barra) e o preenchimento de uma anotação, para a barra do editor e a do quadro
/// mostrarem os da selecionada (1.9.0; antes só o editor fazia isso, com a conta dentro da janela).
/// </summary>
internal static class AnnotationStyle
{
    /// <summary>A cor que a barra mostra (opaca: o marca-texto do quadro é a caneta translúcida); null se não tem cor.</summary>
    public static Color? ColorOf(Annotation item)
    {
        Color? color = item switch
        {
            ArrowAnnotation a => a.Color,
            LineAnnotation l => l.Color,
            MeasureAnnotation m => m.Color,
            RectangleAnnotation r => r.Color,
            EllipseAnnotation e => e.Color,
            FreehandAnnotation f => f.Color,
            HighlightAnnotation h => h.Color,
            TextAnnotation t => t.Color,
            CounterAnnotation c => c.Color,
            MagnifierAnnotation m => m.Color,
            PointerAnnotation { Captured: false, Look: PointerLook.Colored or PointerLook.Click } p => p.Color,
            NoteAnnotation n => n.Color,
            _ => null,
        };
        return color is { } c2 ? Color.FromRgb(c2.R, c2.G, c2.B) : null;
    }

    /// <summary>O nível da barra mais perto do tamanho da anotação; null se ela não tem tamanho na barra.</summary>
    public static int? LevelOf(Annotation item) => item switch
    {
        ArrowAnnotation a => Nearest(EditorPalette.Stroke, a.Thickness),
        LineAnnotation l => Nearest(EditorPalette.Stroke, l.Thickness),
        MeasureAnnotation m => Nearest(EditorPalette.Stroke, m.Thickness),
        RectangleAnnotation r => Nearest(EditorPalette.Stroke, r.Thickness),
        EllipseAnnotation e => Nearest(EditorPalette.Stroke, e.Thickness),
        // O marca-texto do quadro (caneta translúcida) é 4× mais grosso que a caneta do mesmo nível.
        FreehandAnnotation f => Nearest(EditorPalette.Stroke, f.Color.A < 255 ? f.Thickness / 4 : f.Thickness),
        TextAnnotation t => Nearest(EditorPalette.TextSize, t.FontSize),
        CounterAnnotation c => Nearest(EditorPalette.CounterRadius, c.Radius),
        PixelateAnnotation p => Nearest([.. EditorPalette.Block.Select(b => (double)b)], p.BlockSize),
        BlurAnnotation b => Nearest([.. EditorPalette.BlurRadius.Select(r => (double)r)], b.Radius),
        SpotlightAnnotation s => Math.Clamp(s.Level, 0, 2),
        MagnifierAnnotation m => Math.Clamp(m.Level, 0, 2),
        PointerAnnotation p => p.Level,
        _ => null,
    };

    /// <summary>O preenchimento do retângulo ou da elipse; null nas outras.</summary>
    public static ShapeFill? FillOf(Annotation item) => item switch
    {
        RectangleAnnotation r => r.Fill,
        EllipseAnnotation e => e.Fill,
        _ => null,
    };

    /// <summary>As pontas que a barra mostra para uma seta ou linha (a linha é a seta sem ponta); null nas outras.</summary>
    public static ArrowEnds? EndsOf(Annotation item) => item switch
    {
        ArrowAnnotation a => a.BothEnds ? ArrowEnds.Both : ArrowEnds.One,
        LineAnnotation => ArrowEnds.Line,
        _ => null,
    };

    /// <summary>A seta ou linha com outras pontas: seta ↔ linha, uma ↔ duas pontas (a curva só existe na seta). As outras ficam.</summary>
    public static Annotation WithEnds(Annotation item, ArrowEnds ends) => (item, ends) switch
    {
        (ArrowAnnotation s, ArrowEnds.Line) => new LineAnnotation(s.From, s.To, s.Color, s.Thickness),
        (ArrowAnnotation s, _) => s with { BothEnds = ends == ArrowEnds.Both },
        (LineAnnotation l, not ArrowEnds.Line) => new ArrowAnnotation(l.From, l.To, l.Color, l.Thickness, BothEnds: ends == ArrowEnds.Both),
        _ => item,
    };

    /// <summary>O valor que todas têm igual (ignorando as que não têm), ou null se diferem ou nenhuma tem.</summary>
    public static T? Common<T>(IEnumerable<Annotation> items, Func<Annotation, T?> read) where T : struct
    {
        T? found = null;
        foreach (var item in items)
        {
            if (read(item) is not { } value)
                continue;
            if (found is { } previous && !EqualityComparer<T>.Default.Equals(previous, value))
                return null;
            found = value;
        }
        return found;
    }

    internal static int Nearest(double[] options, double value) =>
        Array.IndexOf(options, options.MinBy(o => Math.Abs(o - value)));
}
