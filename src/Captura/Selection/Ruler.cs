using Captura.Capture;

namespace Captura.Selection;

/// <summary>A régua da seleção: mede, a partir do cursor, até onde a cor continua igual.</summary>
internal static class Ruler
{
    /// <summary>Soma das diferenças de R, G e B até a qual duas cores contam como iguais (absorve o antisserrilhado leve).</summary>
    public const int Tolerance = 24;

    /// <summary>
    /// Anda nas quatro direções a partir de (x, y) enquanto a cor for parecida com a dele. Na
    /// horizontal, a medida vai de X a Right (exclusivo) na linha y; na vertical, de Y a Bottom
    /// na coluna x. Não passa de <paramref name="limits"/> (o monitor).
    /// </summary>
    public static PixelRect Measure(ScreenSnapshot snapshot, int x, int y, PixelRect limits)
    {
        limits = limits.Intersect(snapshot.Bounds);
        if (!limits.Contains(x, y))
            return new PixelRect(x, y, 0, 0);
        var origin = snapshot.ColorAt(x, y);
        int left = x, right = x + 1, top = y, bottom = y + 1;
        while (left > limits.X && Similar(snapshot.ColorAt(left - 1, y), origin))
            left--;
        while (right < limits.Right && Similar(snapshot.ColorAt(right, y), origin))
            right++;
        while (top > limits.Y && Similar(snapshot.ColorAt(x, top - 1), origin))
            top--;
        while (bottom < limits.Bottom && Similar(snapshot.ColorAt(x, bottom), origin))
            bottom++;
        return PixelRect.FromEdges(left, top, right, bottom);
    }

    private static bool Similar(uint a, uint b) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) +
        Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) +
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= Tolerance;
}
