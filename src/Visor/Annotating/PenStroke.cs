using System.Windows;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// O traço da caneta enquanto é desenhado: o mesmo no editor, no quadro (caneta e marca-texto) e no desenho na tela.
/// <para>
/// À mão livre, o estabilizador (<see cref="EditorCanvas.PenSmoothing"/>) tira o tremido. Com Shift, o traço vira uma
/// reta do ponto em que o Shift foi apertado até o mouse (desde o começo, se já estava apertado), em qualquer direção
/// e encaixando em 0°, 45° e 90° quando passa perto (<see cref="Straight"/>). Soltar o Shift no meio segue à mão a
/// partir do fim da reta; apertar de novo começa outra.
/// </para>
/// <para>
/// Nas emendas o ponto fica repetido: o desenho passa curvas pelos pontos médios (<see cref="FreehandAnnotation"/>), e
/// sem a repetição a curva da emenda entortaria a reta até a metade dela.
/// </para>
/// </summary>
internal sealed class PenStroke
{
    /// <summary>A reta encaixa em 0°, 45° e 90° até este desvio, em graus.</summary>
    internal const double SnapDegrees = 5;

    /// <summary>
    /// Quantos passos mínimos o mouse anda depois de soltar o Shift até o traço voltar a ser à mão: quem solta o Shift um
    /// instante antes do botão não fica com um rabinho no fim da reta.
    /// </summary>
    private const double ResumeSteps = 10;

    private readonly List<Point> _points;
    private Point _pen, _raw;   // o ponto suavizado do traço e o último do mouse
    private int _anchor = -1;   // com Shift: a posição do ponto em que a reta começa
    private Point? _released;   // Shift solto: onde o mouse estava, até ele se afastar

    public PenStroke(Point start)
    {
        _points = [start];
        _pen = _raw = start;
    }

    /// <summary>Os pontos até agora (para desenhar o traço em andamento).</summary>
    public IReadOnlyList<Point> Points => _points;

    /// <summary>
    /// O mouse andou. True se o traço mudou.
    /// </summary>
    /// <param name="straight">Shift apertado.</param>
    /// <param name="step">A menor distância entre dois pontos do traço.</param>
    public bool Move(Point mouse, bool straight, double step)
    {
        _raw = mouse;
        if (straight)
        {
            _released = null;
            if (_anchor < 0)
            {
                if (_points.Count > 1)
                    _points.Add(_points[^1]); // a emenda com o que veio antes
                _anchor = _points.Count - 1;
            }
            _points.RemoveRange(_anchor + 1, _points.Count - _anchor - 1);
            var end = Straight(_points[_anchor], mouse);
            if ((end - _points[_anchor]).Length >= step)
                _points.Add(end);
            return true;
        }
        if (_anchor >= 0)
        {
            _anchor = -1;
            _released = mouse;
        }
        if (_released is { } from)
        {
            if ((mouse - from).Length < step * ResumeSteps)
                return false;
            _released = null;
            _pen = _points[^1];
            if (_points.Count > 1)
                _points.Add(_pen); // a emenda com o que vem depois
        }
        // Estabilizador: o traço anda só uma fração do caminho até o mouse a cada movimento (média exponencial),
        // e o tremido da mão some; ao soltar, ele vai até onde o mouse parou.
        _pen += (mouse - _pen) * EditorCanvas.Follow(EditorCanvas.PenSmoothing);
        if ((_pen - _points[^1]).Length < step)
            return false;
        _points.Add(_pen);
        return true;
    }

    /// <summary>
    /// O traço pronto: à mão, vai até onde o mouse foi solto e fica com menos pontos (some o que está a menos de
    /// <paramref name="tolerance"/>); as retas e as emendas ficam como estão.
    /// </summary>
    public Point[] Finish(double step, double tolerance)
    {
        if (_anchor < 0 && _released is null && (_raw - _points[^1]).Length >= step)
            _points.Add(_raw);
        var result = new List<Point>();
        var first = 0;
        for (var i = 1; i <= _points.Count; i++)
        {
            if (i < _points.Count && _points[i] != _points[i - 1])
                continue;
            result.AddRange(Geometry2D.Simplify(_points.GetRange(first, i - first), tolerance));
            first = i;
        }
        // Uma emenda sem nada depois dela (Shift apertado e solto no lugar) não precisa ficar.
        if (result.Count > 1 && result[^1] == result[^2])
            result.RemoveAt(result.Count - 1);
        return [.. result];
    }

    /// <summary>O fim da reta: onde o mouse está, ou na horizontal, na vertical ou na diagonal se passa perto dela.</summary>
    internal static Point Straight(Point from, Point to)
    {
        var snapped = Geometry2D.SnapAngle(from, to);
        var vector = to - from;
        if (vector.Length == 0 || Math.Abs(Vector.AngleBetween(vector, snapped - from)) > SnapDegrees)
            return to;
        // A projeção na direção encaixada: o fim fica ao lado do mouse, e na horizontal o Y é exatamente o do começo.
        var direction = snapped - from;
        direction.Normalize();
        if (Math.Abs(direction.X) < 1e-9)
            return new Point(from.X, to.Y);
        if (Math.Abs(direction.Y) < 1e-9)
            return new Point(to.X, from.Y);
        return from + direction * Vector.Multiply(vector, direction);
    }
}
