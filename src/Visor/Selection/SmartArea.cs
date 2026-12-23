using Visor.Capture;

namespace Visor.Selection;

/// <summary>
/// O que <see cref="SmartArea.Look"/> achou: as caixas, da menor para a maior; os pixels da menor que são dela mesma
/// (linha a linha; null sem caixa nenhuma); e se ela tem forma de caixa.
/// </summary>
internal sealed record AreasFound(List<PixelRect> Areas, bool[]? Inside = null, bool LooksLikeBox = false);

/// <summary>
/// Reconhecimento de áreas na seleção: em volta do mouse, as caixas que a própria tela desenha (um botão, um
/// campo, um cartão, o painel em que ele está), da menor para a maior. Cada uma é a área de uma cor que contém
/// o ponto (um preenchimento por linhas, como o Ctrl + clique do editor): a primeira parte da cor que domina em
/// volta do mouse (em cima do texto de um botão, o fundo do botão); a seguinte, da cor que domina logo por fora
/// da anterior, e assim por diante até chegar ao tamanho da janela. Foto, vídeo ou degradê não têm área de uma
/// cor: a lista sai vazia e fica o encaixe na janela. Pixels em BGRA, coordenadas da área de trabalho virtual.
/// </summary>
internal sealed class SmartArea
{
    /// <summary>Soma das diferenças de B, G e R até a qual o pixel conta como da mesma cor (a do editor e da régua).</summary>
    public const int Tolerance = 24;

    /// <summary>Quantas caixas, no máximo, antes da janela.</summary>
    public const int MaxLevels = 4;

    private const int MinWidth = 16;  // menores que isso (um ícone de 12 px, uma letra) não valem a pena
    private const int MinHeight = 12;
    private const int BoxSide = 28;   // o lado maior de uma caixa dentro de outra; o vão de um "O" de título não chega
    private const int PanelSide = 64; // daqui para cima, uma área vazada pode ser um painel; uma letra não chega
    private const int Neighborhood = 5; // raio do quadrado em volta do mouse que decide a cor de partida
    private const int Gap = 2;          // distância, por fora da caixa, onde se procura a cor da seguinte

    private readonly byte[] _bgra;
    private readonly PixelRect _bounds; // o que o buffer cobre (a tela congelada inteira)
    private int[] _stamp = [];           // marca dos pixels já vistos: o número do preenchimento (0 = nenhum)
    private int _generation;

    public SmartArea(byte[] bgra, PixelRect bounds)
    {
        _bgra = bgra;
        _bounds = bounds;
    }

    /// <summary>
    /// As caixas em volta de (x, y), dentro de <paramref name="within"/> (a janela sob o mouse, cortada ao monitor),
    /// da menor para a maior. Ficam de fora as pequenas demais, as quase do tamanho de <paramref name="within"/> (essa
    /// já é o encaixe na janela) e as que quase não crescem em relação à anterior.
    /// </summary>
    public List<PixelRect> Find(int x, int y, PixelRect within) => Look(x, y, within).Areas;

    /// <summary>As caixas de <see cref="Find"/> e o que a menor delas tem por dentro.</summary>
    public AreasFound Look(int x, int y, PixelRect within)
    {
        var found = new List<PixelRect>();
        var result = new AreasFound(found);
        within = within.Intersect(_bounds);
        if (within.IsEmpty || !within.Contains(x, y))
            return result;
        if (_stamp.Length < within.Width * within.Height)
            _stamp = new int[within.Width * within.Height];
        _generation = 0;
        Array.Clear(_stamp, 0, within.Width * within.Height);

        if (Seed(x, y, within) is not { } seed)
            return result;
        var limit = (long)within.Width * within.Height * 90 / 100;
        var current = seed;
        for (var level = 0; level < MaxLevels + 2 && found.Count < MaxLevels; level++)
        {
            var rect = Fill(current.X, current.Y, within);
            var big = (long)rect.Width * rect.Height >= limit;
            if (big)
                break;
            var grew = found.Count == 0 || rect.Width >= found[^1].Width + 8 || rect.Height >= found[^1].Height + 8;
            if (rect.Width >= MinWidth && rect.Height >= MinHeight && grew && (found.Count == 0 || Contains(rect, found[^1])))
            {
                found.Add(rect);
                if (found.Count == 1)
                    result = result with { Inside = Marked(rect, within), LooksLikeBox = LooksLikeBox(rect, within) };
            }
            if (Outside(rect, within) is not { } next)
                break;
            current = next;
        }
        return result;
    }

    /// <summary>
    /// O ponto continua na menor caixa de <paramref name="areas"/>, sem nada diferente embaixo dele? Falso em cima de
    /// outra cor (um botão dentro do cartão), que pode ser uma caixa menor. Numa foto, sem uma cor que domine, continua.
    /// Não mexe em nada do buffer: pode ser chamado durante um <see cref="Look"/> em outra thread.
    /// </summary>
    public bool StaysIn(AreasFound areas, int x, int y, PixelRect within)
    {
        if (areas.Areas.Count == 0 || areas.Inside is not { } inside || !areas.Areas[0].Contains(x, y))
            return false;
        within = within.Intersect(_bounds);
        if (!within.Contains(x, y) || Seed(x, y, within) is not var (sx, sy))
            return true;
        var box = areas.Areas[0];
        return box.Contains(sx, sy) && inside[(sy - box.Y) * box.Width + sx - box.X];
    }

    /// <summary>Os pixels da caixa que os preenchimentos feitos até aqui pegaram.</summary>
    private bool[] Marked(PixelRect rect, PixelRect within)
    {
        var inside = new bool[rect.Width * rect.Height];
        for (var y = 0; y < rect.Height; y++)
        {
            var row = (rect.Y + y - within.Y) * within.Width + rect.X - within.X;
            for (var x = 0; x < rect.Width; x++)
                inside[y * rect.Width + x] = _stamp[row + x] != 0;
        }
        return inside;
    }

    /// <summary>
    /// A área do último preenchimento é uma caixa (um botão, um campo, um painel), e não uma letra de título nem uma
    /// mancha: ou a cor cobre três quartos dela, ou, numa grande (um painel cheio de coisas), metade de cada lado.
    /// </summary>
    private bool LooksLikeBox(PixelRect rect, PixelRect within)
    {
        if (Math.Max(rect.Width, rect.Height) < BoxSide)
            return false;

        bool Filled(int x, int y) => _stamp[(y - within.Y) * within.Width + x - within.X] == _generation;

        int count = 0, top = 0, bottom = 0, left = 0, right = 0;
        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            for (var x = rect.X; x < rect.Right; x++)
            {
                if (!Filled(x, y))
                    continue;
                count++;
                if (y == rect.Y)
                    top++;
                if (y == rect.Bottom - 1)
                    bottom++;
                if (x == rect.X)
                    left++;
                if (x == rect.Right - 1)
                    right++;
            }
        }
        if (count * 4L >= (long)rect.Width * rect.Height * 3)
            return true;
        return rect.Width >= PanelSide && rect.Height >= PanelSide
            && Math.Min(top, bottom) * 2 >= rect.Width && Math.Min(left, right) * 2 >= rect.Height;
    }

    private static bool Contains(PixelRect outer, PixelRect inner) =>
        outer.X <= inner.X && outer.Y <= inner.Y && outer.Right >= inner.Right && outer.Bottom >= inner.Bottom;

    private int Index(int x, int y) => ((y - _bounds.Y) * _bounds.Width + x - _bounds.X) * 4;

    private int Key(int x, int y)
    {
        var i = Index(x, y);
        // 5 bits por canal: tons quase iguais (anti-serrilhado, compressão) contam juntos.
        return _bgra[i] >> 3 | (_bgra[i + 1] >> 3) << 5 | (_bgra[i + 2] >> 3) << 10;
    }

    private bool Same(int x, int y, int seed)
    {
        int i = Index(x, y), j = seed;
        return Math.Abs(_bgra[i] - _bgra[j]) + Math.Abs(_bgra[i + 1] - _bgra[j + 1]) + Math.Abs(_bgra[i + 2] - _bgra[j + 2]) <= Tolerance;
    }

    /// <summary>
    /// O ponto de partida: o pixel mais perto do mouse com a cor que domina em volta dele. Em cima de uma letra,
    /// é o fundo; numa foto (nenhuma cor chega a um terço do quadrado), null.
    /// </summary>
    private (int X, int Y)? Seed(int x, int y, PixelRect within)
    {
        var counts = new Dictionary<int, int>();
        int x0 = Math.Max(within.X, x - Neighborhood), x1 = Math.Min(within.Right - 1, x + Neighborhood);
        int y0 = Math.Max(within.Y, y - Neighborhood), y1 = Math.Min(within.Bottom - 1, y + Neighborhood);
        for (var py = y0; py <= y1; py++)
            for (var px = x0; px <= x1; px++)
                counts[Key(px, py)] = counts.GetValueOrDefault(Key(px, py)) + 1;
        var (key, count) = counts.MaxBy(c => c.Value);
        if (count * 3 < (x1 - x0 + 1) * (y1 - y0 + 1))
            return null;
        (int X, int Y)? best = null;
        var distance = int.MaxValue;
        for (var py = y0; py <= y1; py++)
            for (var px = x0; px <= x1; px++)
            {
                var d = (px - x) * (px - x) + (py - y) * (py - y);
                if (d < distance && Key(px, py) == key)
                    (best, distance) = ((px, py), d);
            }
        return best;
    }

    /// <summary>A cor que domina numa volta a <see cref="Gap"/> px por fora da caixa; null se não sobra volta (encostou nas bordas).</summary>
    private (int X, int Y)? Outside(PixelRect rect, PixelRect within)
    {
        int left = rect.X - Gap, top = rect.Y - Gap, right = rect.Right - 1 + Gap, bottom = rect.Bottom - 1 + Gap;
        var ring = new List<(int X, int Y)>();
        var step = Math.Max(1, (rect.Width + rect.Height) / 200); // até umas 800 amostras
        for (var x = left; x <= right; x += step)
        {
            ring.Add((x, top));
            ring.Add((x, bottom));
        }
        for (var y = top; y <= bottom; y += step)
        {
            ring.Add((left, y));
            ring.Add((right, y));
        }
        ring.RemoveAll(p => !within.Contains(p.X, p.Y));
        // Só os lados com volta: uma caixa encostada em três bordas da janela não tem por fora.
        if (ring.Count < 8)
            return null;
        var (key, _) = ring.GroupBy(p => Key(p.X, p.Y)).Select(g => (g.Key, g.Count())).MaxBy(g => g.Item2);
        return ring.First(p => Key(p.X, p.Y) == key);
    }

    /// <summary>O retângulo da área da cor de (x, y) que contém o ponto, dentro de <paramref name="within"/>.</summary>
    private PixelRect Fill(int x, int y, PixelRect within)
    {
        var mark = ++_generation;
        var w = within.Width;
        var seed = Index(x, y);
        int left = x, right = x, top = y, bottom = y;
        var pending = new Stack<(int X, int Y)>();
        pending.Push((x, y));

        bool Open(int px, int py) => _stamp[(py - within.Y) * w + px - within.X] != mark && Same(px, py, seed);

        while (pending.Count > 0)
        {
            var (px, py) = pending.Pop();
            if (!Open(px, py))
                continue;
            var x0 = px;
            while (x0 > within.X && Open(x0 - 1, py))
                x0--;
            var x1 = px;
            while (x1 < within.Right - 1 && Open(x1 + 1, py))
                x1++;
            var row = (py - within.Y) * w - within.X;
            for (var i = x0; i <= x1; i++)
                _stamp[row + i] = mark;
            left = Math.Min(left, x0);
            right = Math.Max(right, x1);
            top = Math.Min(top, py);
            bottom = Math.Max(bottom, py);
            foreach (var ny in (ReadOnlySpan<int>)[py - 1, py + 1])
            {
                if (ny < within.Y || ny >= within.Bottom)
                    continue;
                var inside = false;
                for (var i = x0; i <= x1; i++)
                {
                    var open = Open(i, ny);
                    if (open && !inside)
                        pending.Push((i, ny));
                    inside = open;
                }
            }
        }
        return PixelRect.FromEdges(left, top, right + 1, bottom + 1);
    }
}
