using System.Runtime.InteropServices;

namespace Captura.Scrolling;

internal enum StitchOutcome
{
    /// <summary>A região rolou para baixo e as linhas novas entraram na imagem.</summary>
    Added,

    /// <summary>Nada rolou (parado, ou só algo mexendo no lugar, como um vídeo ou um cursor piscando).</summary>
    NoChange,

    /// <summary>Rolou para cima: o quadro é ignorado até voltar a descer.</summary>
    ScrolledBack,

    /// <summary>Não deu para achar o encaixe (rolou rápido demais ou o conteúdo mudou).</summary>
    Lost,

    /// <summary>A imagem chegou à altura máxima.</summary>
    Full,
}

/// <summary>
/// Junta quadros sucessivos de uma região que rola para baixo numa imagem só.
///
/// Cada quadro vira uma grade de "células": um hash por linha em cada faixa de ~32 colunas. O
/// deslocamento sai de uma votação entre as células que mudaram desde o último quadro aceito e que
/// aparecem uma vez só na faixa delas; depois é conferido em blocos de 32 linhas, e basta a maioria
/// dos blocos concordar. Assim um vídeo tocando, um anúncio animado ou uma barra lateral parada não
/// impedem a costura (com linhas inteiras, como antes, a barra de abas do Chrome e um vídeo no meio
/// da página faziam todo quadro falhar).
///
/// No primeiro movimento ficam definidos o cabeçalho e o rodapé fixos (linhas que não mudaram) e as
/// colunas paradas nas laterais (barra de abas, menu lateral, barra de rolagem), que saem da imagem
/// final. Pixels em BGRA, de cima para baixo; o 4º byte é ignorado.
/// </summary>
internal sealed class ScrollStitcher
{
    public const int DefaultMaxHeight = 30000;
    private const int StripWidth = 32;
    private const int TileRows = 32;
    private const double MaxFixedShare = 0.4;     // cabeçalho e rodapé, cada um, até 40% da altura
    private const int MinBand = 8;                 // abaixo disso, a faixa que rola é pequena demais
    private const int MinVotes = 4;
    private const int EdgeNoise = 40;              // colunas instáveis tão perto da borda são barra de rolagem
    private const int MaxNeutralGap = 16;          // um trecho liso mais largo que isto separa a lateral do conteúdo

    private readonly int _width;
    private readonly int _height;
    private readonly int _stride;
    private readonly int _maxHeight;
    private readonly byte[] _first;
    private readonly List<byte[]> _body = [];     // linhas da faixa que rola, já costuradas (largura inteira)
    private readonly bool[] _everMoved;            // por coluna, em algum passo: acompanhou a rolagem,
    private readonly bool[] _everStill;            // ficou parada,
    private readonly bool[] _everNoisy;            // ou mudou sem seguir nada (barra de rolagem, vídeo)
    private byte[] _last;
    private Cells _lastCells;
    private Dictionary<ulong, int>? _index;        // células únicas do último quadro aceito → linha
    private int _header = -1;                      // definidos no primeiro movimento
    private int _footer;
    private int _scanLeft;                         // colunas usadas para achar o deslocamento
    private int _scanRight;

    public ScrollStitcher(int width, int height, byte[] firstFrame, int maxHeight = DefaultMaxHeight)
    {
        _width = width;
        _height = height;
        _stride = width * 4;
        _maxHeight = maxHeight;
        _first = firstFrame;
        _last = firstFrame;
        _scanRight = width;
        _everMoved = new bool[width];
        _everStill = new bool[width];
        _everNoisy = new bool[width];
        _lastCells = Analyze(firstFrame);
    }

    /// <summary>Altura da imagem costurada até agora.</summary>
    public int Height => _header < 0 ? _height : _header + _body.Count + _footer;

    /// <summary>Altura da faixa que rola (a região inteira antes do primeiro movimento).</summary>
    public int BandHeight => _header < 0 ? _height : _height - _header - _footer;

    /// <summary>Largura da imagem final (sem as colunas paradas das laterais).</summary>
    public int Width
    {
        get
        {
            var (left, right) = Columns;
            return right - left;
        }
    }

    /// <summary>
    /// Colunas da região que entram na imagem final. Decididas com o que se viu na captura toda:
    /// sai das laterais só o que nunca acompanhou a rolagem (barra de abas, barra de rolagem). Uma
    /// coluna parada no começo, mas por onde passou conteúdo depois, fica.
    /// </summary>
    public (int Left, int Right) Columns =>
        _header < 0 ? (0, _width) : EdgeTrim(x => _everMoved[x], (x, nearEdge) => _everStill[x] || (_everNoisy[x] && nearEdge)) ?? (0, _width);

    /// <summary>Linhas fixas em cima e embaixo (-1 antes do primeiro movimento).</summary>
    public (int Header, int Footer) Fixed => (_header, _header < 0 ? -1 : _footer);

    /// <summary>Quantas linhas o último quadro aceito rolou.</summary>
    public int LastShift { get; private set; }

    public StitchOutcome Add(byte[] frame)
    {
        var cells = Analyze(frame);
        var (outcome, shift) = Compare(cells);
        if (outcome != StitchOutcome.Added)
            return outcome;

        if (_header < 0)
        {
            if (shift > _maxHeight - _height)
                return StitchOutcome.Full;
            Calibrate(frame, shift);
            cells = Analyze(frame); // as faixas mudam com as colunas usadas na comparação
        }
        else if (Height + shift > _maxHeight)
        {
            return StitchOutcome.Full;
        }

        Remember(ClassifyColumns(_last, frame, _header, _height - _footer, shift, rowStep: 2));
        // As linhas novas são as últimas "shift" da faixa que rola.
        var bandEnd = _height - _footer;
        for (var y = bandEnd - shift; y < bandEnd; y++)
            _body.Add(Row(frame, y));
        _last = frame;
        _lastCells = cells;
        _index = null;
        LastShift = shift;
        return StitchOutcome.Added;
    }

    /// <summary>A imagem completa: cabeçalho do 1º quadro, corpo costurado e rodapé do último, sem as laterais paradas.</summary>
    public byte[] Compose(out int width, out int height)
    {
        if (_header < 0)
        {
            width = _width;
            height = _height;
            return (byte[])_first.Clone();
        }
        var (left, right) = Columns;
        width = right - left;
        height = Height;
        var stride = width * 4;
        var output = new byte[height * stride];
        var offset = 0;
        for (var y = 0; y < _header; y++, offset += stride)
            Buffer.BlockCopy(_first, y * _stride + left * 4, output, offset, stride);
        foreach (var row in _body)
        {
            Buffer.BlockCopy(row, left * 4, output, offset, stride);
            offset += stride;
        }
        for (var y = _height - _footer; y < _height; y++, offset += stride)
            Buffer.BlockCopy(_last, y * _stride + left * 4, output, offset, stride);
        return output;
    }

    /// <summary>
    /// Quanto o conteúdo subiu entre o último quadro aceito e este. Só as células que mudaram votam;
    /// sem um deslocamento que explique a maior parte das mudanças, ou o conteúdo só mexeu no lugar
    /// (parado) ou mudou quase tudo (perdeu o encaixe).
    /// </summary>
    private (StitchOutcome Outcome, int Shift) Compare(Cells b)
    {
        var a = _lastCells;
        var n = a.Strips;
        int top = Math.Max(0, _header), bottom = _height - (_header < 0 ? 0 : _footer);
        if (bottom - top < MinBand)
            return (StitchOutcome.NoChange, 0);

        var changed = new List<int>();
        int nonPlain = 0, changedNonPlain = 0;
        for (var i = top * n; i < bottom * n; i++)
        {
            if (!b.Plain[i])
                nonPlain++;
            if (b.Hash[i] == a.Hash[i])
                continue;
            changed.Add(i);
            if (!b.Plain[i])
                changedNonPlain++;
        }
        if (changed.Count == 0)
            return (StitchOutcome.NoChange, 0);

        var index = _index ??= BuildIndex(a, top, bottom);
        var votes = new Dictionary<int, int>();
        foreach (var i in changed)
        {
            if (b.Plain[i] || !index.TryGetValue(Key(b.Hash[i], i % n), out var row) || row < 0)
                continue;
            var shift = row - i / n; // a célula que estava em "row" agora está nesta linha
            votes[shift] = votes.GetValueOrDefault(shift) + 1;
        }
        foreach (var (shift, count) in votes.OrderByDescending(v => v.Value).Take(3))
        {
            if (count < MinVotes)
                break;
            // Pelo menos ¼ da faixa precisa se sobrepor: com saltos maiores sobra pouco para conferir.
            if (bottom - top - Math.Abs(shift) < Math.Max(MinBand, (bottom - top) / 4))
                continue;
            if (Agrees(a, b, changed, shift, top, bottom))
                return (shift > 0 ? StitchOutcome.Added : StitchOutcome.ScrolledBack, shift);
        }
        // Nenhum deslocamento explica as mudanças: se elas são poucas, é algo mexendo no lugar.
        return changedNonPlain >= Math.Max(1, nonPlain) * 0.5 ? (StitchOutcome.Lost, 0) : (StitchOutcome.NoChange, 0);
    }

    /// <summary>
    /// Confere um deslocamento por blocos (32 linhas de uma faixa): cada bloco com mudanças concorda
    /// se o deslocamento explica 70% delas. Basta metade dos blocos concordar (o resto pode ser um
    /// vídeo ou uma animação), mas a concordância precisa estar espalhada: pelo menos dois blocos
    /// em faixas diferentes, quando a região tem mais de uma, para um pedaço de vídeo que mexe na
    /// vertical não passar por rolagem.
    /// </summary>
    private static bool Agrees(Cells a, Cells b, List<int> changed, int shift, int top, int bottom)
    {
        var n = a.Strips;
        var tiles = new Dictionary<int, (int Changed, int Matched)>();
        foreach (var i in changed)
        {
            var y = i / n;
            var source = y + shift;
            if (source < top || source >= bottom)
                continue; // linha nova (ou que saiu), sem par para conferir
            var k = i % n;
            var tile = y / TileRows * n + k;
            var (count, matched) = tiles.GetValueOrDefault(tile);
            tiles[tile] = (count + 1, matched + (b.Hash[i] == a.Hash[source * n + k] ? 1 : 0));
        }
        int active = 0, agree = 0;
        var strips = new HashSet<int>();
        foreach (var (tile, (count, matched)) in tiles)
        {
            if (count < 3)
                continue;
            active++;
            if (matched < count * 0.7)
                continue;
            agree++;
            strips.Add(tile % n);
        }
        var spread = n == 1 || strips.Count >= 2;
        return active > 0 && agree >= Math.Max(Math.Min(2, active), (active + 1) / 2) && spread;
    }

    /// <summary>
    /// Primeiro movimento: decide as colunas usadas na comparação (sem as laterais paradas e a barra
    /// de rolagem, medidas com a região inteira, porque o polegar da barra mexe até nas linhas do
    /// cabeçalho, e de novo só na faixa que rola) e o cabeçalho e o rodapé fixos: as linhas de cima
    /// e de baixo que não mudaram nas faixas que rolaram. Linhas inteiramente lisas (espaço em branco
    /// que por acaso ficou igual) não esticam o cabeçalho nem o rodapé: só a última linha com
    /// conteúdo parado conta. Senão a faixa útil encolhe e os saltos seguintes passam dela.
    /// </summary>
    private void Calibrate(byte[] frame, int shift)
    {
        (_scanLeft, _scanRight) = EdgeTrim(ClassifyColumns(_last, frame, 0, _height, shift)) ?? (0, _width);
        var a = Analyze(_last);
        var b = Analyze(frame);
        var n = a.Strips;
        var changedIn = new int[n];
        var matchedIn = new int[n];
        for (var i = 0; i < _height * n; i++)
        {
            if (b.Hash[i] == a.Hash[i])
                continue;
            var k = i % n;
            changedIn[k]++;
            var source = i / n + shift;
            if (source >= 0 && source < _height && b.Hash[i] == a.Hash[source * n + k])
                matchedIn[k]++;
        }
        var moving = Enumerable.Range(0, n).Where(k => matchedIn[k] >= 2 && matchedIn[k] >= changedIn[k] * 0.5).ToArray();
        if (moving.Length == 0)
            moving = [.. Enumerable.Range(0, n)];

        bool Still(int y) => moving.All(k => b.Hash[y * n + k] == a.Hash[y * n + k]);
        bool HasContent(int y) => moving.Any(k => !a.Plain[y * n + k]);
        var maxFixed = (int)(_height * MaxFixedShare);
        var header = 0;
        for (var y = 0; y < maxFixed && Still(y); y++)
        {
            if (HasContent(y))
                header = y + 1;
        }
        var footer = 0;
        for (var y = 0; y < maxFixed && Still(_height - 1 - y); y++)
        {
            if (HasContent(_height - 1 - y))
                footer = y + 1;
        }
        if (_height - header - footer < shift + MinBand)
            (header, footer) = (0, 0); // não sobra faixa: melhor sem cabeçalho e rodapé

        if (EdgeTrim(ClassifyColumns(_last, frame, header, _height - footer, shift)) is { } sides)
            (_scanLeft, _scanRight) = sides;
        _header = header;
        _footer = footer;
        for (var y = _header; y < _height - _footer; y++)
            _body.Add(Row(_first, y));
        _lastCells = Analyze(_last);
        _index = null;
    }

    private enum ColumnKind
    {
        Moving,
        Still,
        Noisy,
        Neutral, // igual parado e rolado (coluna lisa): não diz nada
    }

    /// <summary>
    /// Classifica cada coluna comparando dois quadros entre <paramref name="top"/> e
    /// <paramref name="bottom"/>: acompanha o deslocamento (conteúdo), fica parada (barra lateral),
    /// ou muda sem seguir nenhum dos dois (barra de rolagem, vídeo). Null se a faixa é pequena demais.
    /// </summary>
    /// <param name="rowStep">Olhar uma linha a cada tantas (a cada passo aceito, para gastar menos).</param>
    private ColumnKind[]? ClassifyColumns(byte[] previousFrame, byte[] frame, int top, int bottom, int shift, int rowStep = 1)
    {
        var last = bottom - shift;
        if (last - top < MinBand)
            return null;
        var previous = MemoryMarshal.Cast<byte, uint>(previousFrame.AsSpan());
        var current = MemoryMarshal.Cast<byte, uint>(frame.AsSpan());
        var kinds = new ColumnKind[_width];
        for (var x = 0; x < _width; x++)
        {
            int still = 0, moved = 0, rows = 0;
            for (var y = top; y < last; y += rowStep)
            {
                var pixel = current[y * _width + x] & 0xFFFFFF;
                if (pixel == (previous[y * _width + x] & 0xFFFFFF))
                    still++;
                if (pixel == (previous[(y + shift) * _width + x] & 0xFFFFFF))
                    moved++;
                rows++;
            }
            kinds[x] = still == rows && moved == rows ? ColumnKind.Neutral
                : moved >= rows * 0.75 && moved > still ? ColumnKind.Moving
                : still >= rows * 0.9 ? ColumnKind.Still
                : ColumnKind.Noisy;
        }
        return kinds;
    }

    /// <summary>Guarda o que cada coluna fez neste passo, para decidir o corte das laterais no fim.</summary>
    private void Remember(ColumnKind[]? kinds)
    {
        if (kinds is null)
            return;
        for (var x = 0; x < kinds.Length; x++)
        {
            switch (kinds[x])
            {
                case ColumnKind.Moving:
                    _everMoved[x] = true;
                    break;
                case ColumnKind.Still:
                    _everStill[x] = true;
                    break;
                case ColumnKind.Noisy:
                    _everNoisy[x] = true;
                    break;
            }
        }
    }

    private (int Left, int Right)? EdgeTrim(ColumnKind[]? kinds) =>
        kinds is null || Array.IndexOf(kinds, ColumnKind.Moving) < 0
            ? null
            : EdgeTrim(x => kinds[x] == ColumnKind.Moving, (x, nearEdge) => kinds[x] == ColumnKind.Still || (kinds[x] == ColumnKind.Noisy && nearEdge));

    /// <summary>
    /// Corta das laterais, a partir de cada borda, as colunas paradas (barra de abas, menu lateral)
    /// e, perto da borda, as instáveis (barra de rolagem). Para no conteúdo e também num trecho liso
    /// largo: um botão fixo separado da borda por espaço em branco não leva junto a área em volta,
    /// por onde ainda pode passar conteúdo. Null se sobraria pouco (menos de 30% da largura).
    /// </summary>
    private (int Left, int Right)? EdgeTrim(Func<int, bool> moving, Func<int, bool, bool> fixedColumn)
    {
        int left = 0, gap = 0;
        for (var x = 0; x < _width && !moving(x); x++)
        {
            if (fixedColumn(x, x < EdgeNoise))
                (left, gap) = (x + 1, 0);
            else if (++gap > MaxNeutralGap)
                break;
        }
        int right = _width;
        gap = 0;
        for (var x = _width - 1; x >= left && !moving(x); x--)
        {
            if (fixedColumn(x, x >= _width - EdgeNoise))
                (right, gap) = (x, 0);
            else if (++gap > MaxNeutralGap)
                break;
        }
        return right - left >= _width * 0.3 ? (left, right) : null;
    }

    private readonly record struct Cells(ulong[] Hash, bool[] Plain, int Strips);

    /// <summary>Hash e "lisa ou não" de cada célula (linha × faixa) dentro das colunas usadas na comparação.</summary>
    private Cells Analyze(byte[] frame)
    {
        var width = _scanRight - _scanLeft;
        var n = Math.Max(1, width / StripWidth);
        var hashes = new ulong[_height * n];
        var plain = new bool[_height * n];
        Parallel.For(0, _height, y =>
        {
            var row = MemoryMarshal.Cast<byte, uint>(frame.AsSpan(y * _stride + _scanLeft * 4, width * 4));
            for (var k = 0; k < n; k++)
            {
                var from = k * width / n;
                var cell = row[from..((k + 1) * width / n)];
                hashes[y * n + k] = Hash(cell);
                plain[y * n + k] = IsPlain(cell);
            }
        });
        return new Cells(hashes, plain, n);
    }

    /// <summary>Células do quadro que aparecem uma vez só na faixa delas (as repetidas ficam com -1).</summary>
    private static Dictionary<ulong, int> BuildIndex(Cells a, int top, int bottom)
    {
        var n = a.Strips;
        var index = new Dictionary<ulong, int>((bottom - top) * n);
        for (var i = top * n; i < bottom * n; i++)
        {
            if (a.Plain[i])
                continue;
            var key = Key(a.Hash[i], i % n);
            if (!index.TryAdd(key, i / n))
                index[key] = -1;
        }
        return index;
    }

    private static ulong Key(ulong hash, int strip) => hash ^ ((ulong)(strip + 1) * 0x9E3779B97F4A7C15UL);

    private static ulong Hash(ReadOnlySpan<uint> pixels)
    {
        var hash = 14695981039346656037UL;
        foreach (var pixel in pixels)
            hash = (hash ^ (pixel & 0xFFFFFF)) * 1099511628211UL;
        return hash;
    }

    private static bool IsPlain(ReadOnlySpan<uint> pixels)
    {
        var first = pixels[0] & 0xFFFFFF;
        foreach (var pixel in pixels)
        {
            if ((pixel & 0xFFFFFF) != first)
                return false;
        }
        return true;
    }

    /// <summary>Uma linha inteira do quadro (o corte das laterais só é decidido no fim).</summary>
    private byte[] Row(byte[] frame, int y)
    {
        var row = new byte[_stride];
        Buffer.BlockCopy(frame, y * _stride, row, 0, _stride);
        return row;
    }
}
