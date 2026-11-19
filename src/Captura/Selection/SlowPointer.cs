using Captura.Capture;

namespace Captura.Selection;

/// <summary>
/// Ponteiro lento da seleção (Ctrl segurado, como o Cmd do Shottr 1.10): cada movimento do mouse anda só
/// <see cref="Factor"/> do que andaria. O Windows não tem um jeito de diminuir a velocidade só numa janela,
/// então o cursor volta para a posição calculada a cada movimento (SetCursorPos). A posição é guardada com
/// fração, senão os movimentos de 1 a 3 px, divididos por 4, nunca saíam do lugar. Sem a interface, para os testes.
/// </summary>
internal sealed class SlowPointer
{
    /// <summary>Quanto do movimento vale: um quarto.</summary>
    public const double Factor = 0.25;

    private (double X, double Y)? _virtual; // onde o cursor estaria, com fração (null: não está devagar)
    private (int X, int Y) _placed;         // onde ele foi posto da última vez

    public bool Active => _virtual is not null;

    /// <summary>
    /// O mouse está em <paramref name="actual"/>. Devagar, devolve para onde o cursor deve ir (null se fica onde
    /// está); fora disso, só esquece o estado. Fica dentro de <paramref name="bounds"/> (a tela virtual).
    /// </summary>
    public (int X, int Y)? Move((int X, int Y) actual, bool slow, PixelRect bounds)
    {
        if (!slow)
        {
            _virtual = null;
            return null;
        }
        if (_virtual is not { } v)
        {
            // Começa onde o mouse está: o primeiro movimento com o Ctrl já apertado é a referência.
            _virtual = actual;
            _placed = actual;
            return null;
        }
        int dx = actual.X - _placed.X, dy = actual.Y - _placed.Y;
        if (dx == 0 && dy == 0)
            return null; // o movimento que o próprio SetCursorPos gera
        var x = Math.Clamp(v.X + dx * Factor, bounds.X, bounds.Right - 1);
        var y = Math.Clamp(v.Y + dy * Factor, bounds.Y, bounds.Bottom - 1);
        _virtual = (x, y);
        _placed = ((int)Math.Round(x), (int)Math.Round(y));
        return _placed == actual ? null : _placed;
    }

    /// <summary>O cursor foi posto em outro lugar (setas, fim do zoom): continua devagar a partir de lá.</summary>
    public void Reset((int X, int Y) position)
    {
        if (_virtual is null)
            return;
        _virtual = position;
        _placed = position;
    }
}
