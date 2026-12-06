using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Visor.Recording;

/// <summary>
/// GIF animado escrito à mão, quadro a quadro, direto no arquivo (o codificador do WIC ignora o tempo e o laço, e
/// a paleta dele é fixa). Cada quadro só leva o retângulo que mudou desde o anterior, e dentro dele os pixels
/// iguais ao anterior ficam transparentes (descarte "deixar como está"): numa gravação de tela, quase tudo fica
/// parado, e o arquivo fica pequeno. Quadros iguais ao anterior só aumentam o tempo dele. Paleta por quadro: as
/// cores exatas quando são até 255 (a maioria das telas de programa), senão um corte pela mediana num histograma
/// de 15 bits, sem pontilhado (o pontilhado faz o texto tremer de um quadro para o outro).
/// <para>
/// Com <c>transparency</c> (um GIF transparente salvo pelo editor), os pixels com alfa abaixo de 128 ficam
/// transparentes: cada quadro vai inteiro e apaga o anterior (descarte 2), porque o "deixar como está" não tem como
/// voltar um pixel a ser transparente.
/// </para>
/// </summary>
internal sealed class GifWriter : IFrameWriter
{
    private const int MinDelay = 2; // centésimos; abaixo disso os navegadores trocam por 10

    private readonly Stream _output;
    private readonly int _width;
    private readonly int _height;
    private readonly uint[] _previous;
    private readonly MemoryStream _pending = new(); // o quadro que espera o tempo dele (só se sabe quando vem o próximo)
    private readonly LzwEncoder _lzw = new();
    private readonly bool _transparency;
    private bool _hasPending;
    private bool _pendingTransparent;
    private byte _pendingTransparentIndex;
    private long _pendingStart; // em centésimos, desde o primeiro quadro
    private long _origin = -1;  // o tempo do primeiro quadro, em centésimos
    private long _written;
    private bool _finished;

    public GifWriter(Stream output, int width, int height, bool transparency = false)
    {
        if (width < 1 || height < 1 || width > ushort.MaxValue || height > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(width), $"GIF de {width} × {height} não existe");
        _output = output;
        _width = width;
        _height = height;
        _previous = new uint[width * height];
        _transparency = transparency;
        WriteHeader();
    }

    public int Width => _width;

    public int Height => _height;

    /// <summary>Bytes já gravados (o quadro que espera o tempo dele ainda não conta).</summary>
    public long Bytes => Interlocked.Read(ref _written);

    /// <summary>Quadros diferentes gravados até agora (os iguais ao anterior não contam).</summary>
    public int Frames { get; private set; }

    /// <summary>Um quadro BGRA de cima para baixo (largura × 4 bytes por linha), no tempo dele desde o começo.</summary>
    public void Add(ReadOnlySpan<byte> bgra, TimeSpan time)
    {
        if (_finished)
            throw new InvalidOperationException("O GIF já foi concluído");
        if (bgra.Length < _width * _height * 4)
            throw new ArgumentException("Quadro menor que o GIF", nameof(bgra));
        var pixels = MemoryMarshal.Cast<byte, uint>(bgra)[..(_width * _height)];
        var cs = (long)Math.Round(time.TotalMilliseconds / 10);
        if (_origin < 0)
        {
            _origin = cs;
            pixels.CopyTo(_previous);
            Encode(pixels, new Region(0, 0, _width, _height), first: true);
            _pendingStart = 0;
            return;
        }
        if (Changed(pixels) is not { } changed)
            return; // igual ao anterior: o anterior só fica mais tempo na tela
        var region = _transparency ? new Region(0, 0, _width, _height) : changed;
        var start = Math.Max(cs - _origin, _pendingStart + MinDelay);
        FlushPending(start - _pendingStart);
        Encode(pixels, region, first: false);
        _pendingStart = start;
        for (var y = region.Y; y < region.Y + region.Height; y++)
            pixels.Slice(y * _width + region.X, region.Width).CopyTo(_previous.AsSpan(y * _width + region.X, region.Width));
    }

    /// <summary>Grava o último quadro (com o tempo até <paramref name="end"/>) e o fim do arquivo.</summary>
    public void Finish(TimeSpan end)
    {
        if (_finished)
            return;
        _finished = true;
        if (_hasPending)
        {
            var cs = (long)Math.Round(end.TotalMilliseconds / 10) - _origin;
            FlushPending(Math.Max(MinDelay, cs - _pendingStart));
        }
        Write([0x3B]);
        _output.Flush();
    }

    public void Dispose() => _output.Dispose();

    private void WriteHeader()
    {
        Span<byte> header = stackalloc byte[13 + 19];
        "GIF89a"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header[6..], (ushort)_width);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], (ushort)_height);
        header[10] = 0x70; // sem paleta global (cada quadro tem a sua), 8 bits por cor
        header[11] = 0;
        header[12] = 0;
        // NETSCAPE2.0: repete para sempre.
        var loop = header[13..];
        loop[0] = 0x21;
        loop[1] = 0xFF;
        loop[2] = 11;
        "NETSCAPE2.0"u8.CopyTo(loop[3..]);
        loop[14] = 3;
        loop[15] = 1;
        loop[16] = 0;
        loop[17] = 0;
        loop[18] = 0;
        Write(header);
    }

    /// <summary>O retângulo dos pixels diferentes do quadro anterior; null se nada mudou.</summary>
    private Region? Changed(ReadOnlySpan<uint> pixels)
    {
        int top = -1, bottom = -1, left = _width, right = -1;
        for (var y = 0; y < _height; y++)
        {
            var row = pixels.Slice(y * _width, _width);
            var before = _previous.AsSpan(y * _width, _width);
            var same = row.CommonPrefixLength(before);
            if (same == _width)
                continue;
            if (top < 0)
                top = y;
            bottom = y;
            left = Math.Min(left, same);
            var last = _width - 1;
            while (last > right && row[last] == before[last])
                last--;
            right = Math.Max(right, last);
        }
        return top < 0 ? null : new Region(left, top, right - left + 1, bottom - top + 1);
    }

    private void Encode(ReadOnlySpan<uint> pixels, Region region, bool first)
    {
        var count = region.Width * region.Height;
        var indices = new byte[count];
        var palette = Palette.Build(pixels, _previous, _width, region, first, _transparency, out var transparent);
        var i = 0;
        for (var y = region.Y; y < region.Y + region.Height; y++)
        {
            var row = pixels.Slice(y * _width + region.X, region.Width);
            var before = _previous.AsSpan(y * _width + region.X, region.Width);
            for (var x = 0; x < row.Length; x++, i++)
                indices[i] = Palette.IsHole(row[x], before[x], first, _transparency) ? transparent : palette.IndexOf(row[x]);
        }

        // Tamanho da tabela de cores: a potência de 2 que cabe, de 2 a 256.
        var colors = palette.Count + (palette.UsesTransparency ? 1 : 0);
        var bits = 1;
        while (1 << bits < colors)
            bits++;
        _pending.SetLength(0);
        Span<byte> descriptor = stackalloc byte[10];
        descriptor[0] = 0x2C;
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor[1..], (ushort)region.X);
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor[3..], (ushort)region.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor[5..], (ushort)region.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(descriptor[7..], (ushort)region.Height);
        descriptor[9] = (byte)(0x80 | (bits - 1)); // paleta própria
        _pending.Write(descriptor);
        var table = new byte[3 << bits];
        for (var c = 0; c < palette.Count; c++)
        {
            var color = palette.Colors[c];
            table[c * 3] = (byte)(color >> 16);
            table[c * 3 + 1] = (byte)(color >> 8);
            table[c * 3 + 2] = (byte)color;
        }
        _pending.Write(table);
        _lzw.Encode(_pending, indices, Math.Max(2, bits));
        _hasPending = true;
        _pendingTransparent = palette.UsesTransparency;
        _pendingTransparentIndex = transparent;
        Frames++;
    }

    /// <summary>Grava o quadro que esperava, agora que se sabe quanto tempo ele fica (em centésimos).</summary>
    private void FlushPending(long delay)
    {
        if (!_hasPending)
            return;
        // O campo tem 16 bits: um quadro parado mais de 10 min vira dois.
        while (delay > ushort.MaxValue)
        {
            WriteControl(ushort.MaxValue);
            Write(_pending.GetBuffer().AsSpan(0, (int)_pending.Length));
            delay -= ushort.MaxValue; // o mesmo quadro de novo por cima: na tela, nada muda
        }
        WriteControl((ushort)Math.Max(MinDelay, delay));
        Write(_pending.GetBuffer().AsSpan(0, (int)_pending.Length));
        _hasPending = false;
    }

    private void WriteControl(ushort delay)
    {
        Span<byte> control = [0x21, 0xF9, 4, 0, 0, 0, 0, 0];
        // Descarte 1: o quadro fica na tela. Com transparência, 2: o próximo começa do vazio.
        control[3] = (byte)((_transparency ? 2 : 1) << 2 | (_pendingTransparent ? 1 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(control[4..], delay);
        control[6] = _pendingTransparentIndex;
        Write(control);
    }

    private void Write(ReadOnlySpan<byte> data)
    {
        _output.Write(data);
        Interlocked.Add(ref _written, data.Length);
    }

    private readonly record struct Region(int X, int Y, int Width, int Height);

    /// <summary>A paleta de um quadro: as cores exatas, se cabem, ou o corte pela mediana.</summary>
    private sealed class Palette
    {
        private readonly Dictionary<uint, byte>? _exact;
        private readonly byte[]? _cells; // célula de 15 bits → índice

        private Palette(uint[] colors, int count, Dictionary<uint, byte>? exact, byte[]? cells, bool transparency)
        {
            Colors = colors;
            Count = count;
            _exact = exact;
            _cells = cells;
            UsesTransparency = transparency;
        }

        public uint[] Colors { get; }

        public int Count { get; }

        public bool UsesTransparency { get; }

        public byte IndexOf(uint pixel) => _exact is not null ? _exact[pixel & 0xFFFFFF] : _cells![Cell(pixel)];

        /// <summary>O pixel vai transparente: igual ao do quadro anterior ou, com transparência, com alfa abaixo de 128.</summary>
        public static bool IsHole(uint pixel, uint before, bool first, bool transparency) =>
            transparency ? pixel >> 24 < 128 : !first && pixel == before;

        /// <param name="transparent">O índice dos pixels iguais ao quadro anterior (logo depois das cores).</param>
        public static Palette Build(ReadOnlySpan<uint> pixels, uint[] previous, int width, Region region, bool first, bool transparency, out byte transparent)
        {
            // 1ª passada: as cores exatas, enquanto couberem; e se algum pixel ficou igual ao anterior.
            var exact = new Dictionary<uint, byte>();
            var overflow = false;
            var unchanged = false;
            var histogram = new int[32768];
            for (var y = region.Y; y < region.Y + region.Height; y++)
            {
                var row = pixels.Slice(y * width + region.X, region.Width);
                var before = previous.AsSpan(y * width + region.X, region.Width);
                for (var x = 0; x < row.Length; x++)
                {
                    if (IsHole(row[x], before[x], first, transparency))
                    {
                        unchanged = true;
                        continue;
                    }
                    var color = row[x] & 0xFFFFFF;
                    histogram[Cell(color)]++;
                    if (!overflow && !exact.ContainsKey(color))
                    {
                        if (exact.Count == 256)
                            overflow = true;
                        else
                            exact[color] = (byte)exact.Count;
                    }
                }
            }
            var limit = unchanged ? 255 : 256;
            if (!overflow && exact.Count <= limit)
            {
                var colors = new uint[Math.Max(1, exact.Count)];
                foreach (var (color, index) in exact)
                    colors[index] = color;
                transparent = (byte)Math.Min(255, exact.Count);
                return new Palette(colors, exact.Count, exact, null, unchanged);
            }

            // 2ª passada (muitas cores, como numa foto ou num vídeo): as somas de cada célula, para a cor média.
            var sums = new long[32768 * 3];
            for (var y = region.Y; y < region.Y + region.Height; y++)
            {
                var row = pixels.Slice(y * width + region.X, region.Width);
                var before = previous.AsSpan(y * width + region.X, region.Width);
                for (var x = 0; x < row.Length; x++)
                {
                    if (IsHole(row[x], before[x], first, transparency))
                        continue;
                    var c = Cell(row[x]) * 3;
                    sums[c] += row[x] >> 16 & 0xFF;
                    sums[c + 1] += row[x] >> 8 & 0xFF;
                    sums[c + 2] += row[x] & 0xFF;
                }
            }
            var (palette, cells) = MedianCut(histogram, sums, limit);
            transparent = (byte)Math.Min(255, palette.Length);
            return new Palette(palette, palette.Length, null, cells, unchanged);
        }

        private static int Cell(uint color) => (int)((color >> 9 & 0x7C00) | (color >> 6 & 0x3E0) | (color >> 3 & 0x1F));

        /// <summary>
        /// Divide as células ocupadas em caixas, sempre a de maior (população × lado mais comprido), pela mediana do
        /// lado mais comprido, até ter <paramref name="limit"/> caixas. A cor de cada caixa é a média dos pixels dela.
        /// </summary>
        private static (uint[] Palette, byte[] Cells) MedianCut(int[] histogram, long[] sums, int limit)
        {
            var occupied = new List<int>();
            for (var c = 0; c < histogram.Length; c++)
            {
                if (histogram[c] > 0)
                    occupied.Add(c);
            }
            var cells = occupied.ToArray();
            var boxes = new List<Box> { Measure(cells, histogram, 0, cells.Length) };
            while (boxes.Count < limit)
            {
                var best = -1;
                long bestScore = 0;
                for (var b = 0; b < boxes.Count; b++)
                {
                    var box = boxes[b];
                    if (box.End - box.Start < 2)
                        continue;
                    var score = box.Population * (long)box.Range;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = b;
                    }
                }
                if (best < 0)
                    break;
                var split = boxes[best];
                var shift = split.Channel * 5;
                cells.AsSpan(split.Start, split.End - split.Start).Sort((a, b) => (a >> shift & 31).CompareTo(b >> shift & 31));
                long half = split.Population / 2, running = 0;
                var middle = split.Start;
                while (middle < split.End - 1 && running + histogram[cells[middle]] <= half)
                    running += histogram[cells[middle++]];
                if (middle == split.Start)
                    middle++;
                boxes[best] = Measure(cells, histogram, split.Start, middle);
                boxes.Add(Measure(cells, histogram, middle, split.End));
            }

            var palette = new uint[boxes.Count];
            var lookup = new byte[32768];
            for (var b = 0; b < boxes.Count; b++)
            {
                long r = 0, g = 0, bl = 0, n = 0;
                var top = cells[boxes[b].Start];
                for (var i = boxes[b].Start; i < boxes[b].End; i++)
                {
                    var c = cells[i];
                    r += sums[c * 3];
                    g += sums[c * 3 + 1];
                    bl += sums[c * 3 + 2];
                    n += histogram[c];
                    lookup[c] = (byte)b;
                    if (histogram[c] > histogram[top])
                        top = c;
                }
                // Uma célula com metade dos pixels da caixa (o branco do fundo, o preto do texto) dá a cor dela, sem
                // misturar com as vizinhas: o fundo branco continua 255, e não 250.
                if (histogram[top] * 2L >= n)
                    (r, g, bl, n) = (sums[top * 3], sums[top * 3 + 1], sums[top * 3 + 2], histogram[top]);
                palette[b] = (uint)((r / n) << 16 | (g / n) << 8 | bl / n);
            }
            return (palette, lookup);
        }

        private static Box Measure(int[] cells, int[] histogram, int start, int end)
        {
            Span<int> min = [31, 31, 31];
            Span<int> max = [0, 0, 0];
            long population = 0;
            for (var i = start; i < end; i++)
            {
                var c = cells[i];
                population += histogram[c];
                for (var ch = 0; ch < 3; ch++)
                {
                    var v = c >> (ch * 5) & 31;
                    min[ch] = Math.Min(min[ch], v);
                    max[ch] = Math.Max(max[ch], v);
                }
            }
            var channel = 0;
            for (var ch = 1; ch < 3; ch++)
            {
                if (max[ch] - min[ch] > max[channel] - min[channel])
                    channel = ch;
            }
            return new Box(start, end, population, channel, max[channel] - min[channel] + 1);
        }

        /// <summary>Células cells[Start..End); Channel 0 = azul, 1 = verde, 2 = vermelho (os 5 bits de cada um).</summary>
        private readonly record struct Box(int Start, int End, long Population, int Channel, int Range);
    }
}

/// <summary>
/// O LZW do GIF (códigos de tamanho variável até 12 bits, limpa a tabela quando enche), em blocos de até 255 bytes.
/// Mesma ordem de crescer o código do codificador de Kevin Weiner (o que o gif.js e quase todo mundo usa).
/// </summary>
internal sealed class LzwEncoder
{
    private const int MaxCode = 4096;
    private const int HashSize = 8192; // potência de 2 maior que 4096 entradas
    private readonly int[] _keys = new int[HashSize];
    private readonly short[] _codes = new short[HashSize];
    private readonly byte[] _block = new byte[256];
    private Stream _output = Stream.Null;
    private int _blockLength;
    private int _accumulator;
    private int _bitCount;
    private int _codeSize;

    public void Encode(Stream output, ReadOnlySpan<byte> indices, int minCodeSize)
    {
        _output = output;
        _blockLength = 0;
        _accumulator = 0;
        _bitCount = 0;
        output.WriteByte((byte)minCodeSize);

        var clear = 1 << minCodeSize;
        var end = clear + 1;
        var initialSize = minCodeSize + 1;
        _codeSize = initialSize;
        var next = clear + 2;
        Array.Clear(_keys);
        Emit(clear);

        if (indices.Length > 0)
        {
            int prefix = indices[0];
            for (var i = 1; i < indices.Length; i++)
            {
                var symbol = indices[i];
                var key = (prefix << 8 | symbol) + 1; // 0 = vazio
                var slot = (int)((uint)key * 0x9E3779B1u >> 19) & (HashSize - 1);
                var found = -1;
                while (_keys[slot] != 0)
                {
                    if (_keys[slot] == key)
                    {
                        found = _codes[slot];
                        break;
                    }
                    slot = (slot + 1) & (HashSize - 1);
                }
                if (found >= 0)
                {
                    prefix = found;
                    continue;
                }
                Emit(prefix);
                // Cresce o código quando o próximo a criar já não cabe no tamanho atual.
                if (next > (1 << _codeSize) - 1 && _codeSize < 12)
                    _codeSize++;
                if (next < MaxCode)
                {
                    _keys[slot] = key;
                    _codes[slot] = (short)next++;
                }
                else
                {
                    Emit(clear);
                    Array.Clear(_keys);
                    next = clear + 2;
                    _codeSize = initialSize;
                }
                prefix = symbol;
            }
            Emit(prefix);
            if (next > (1 << _codeSize) - 1 && _codeSize < 12)
                _codeSize++;
        }
        Emit(end);
        if (_bitCount > 0)
            AddByte((byte)_accumulator);
        FlushBlock();
        output.WriteByte(0);
    }

    private void Emit(int code)
    {
        _accumulator |= code << _bitCount;
        _bitCount += _codeSize;
        while (_bitCount >= 8)
        {
            AddByte((byte)_accumulator);
            _accumulator >>= 8;
            _bitCount -= 8;
        }
    }

    private void AddByte(byte value)
    {
        _block[++_blockLength] = value;
        if (_blockLength == 255)
            FlushBlock();
    }

    private void FlushBlock()
    {
        if (_blockLength == 0)
            return;
        _block[0] = (byte)_blockLength;
        _output.Write(_block, 0, _blockLength + 1);
        _blockLength = 0;
    }
}
