namespace Visor.Recording;

/// <summary>
/// Junta o som do computador e o do microfone numa linha do tempo só, a da gravação (48 kHz, estéreo). Cada pedaço entra
/// na posição do instante em que tocou; onde nada tocou fica silêncio. O Windows não entrega nada enquanto nenhum
/// programa toca, então sem isso o som ficaria adiantado depois de cada silêncio.
/// </summary>
internal sealed class SoundMixer
{
    public const int Rate = 48000;
    public const int Channels = 2;

    /// <summary>Mais longe que isto da última parte tirada, o instante está errado e o pedaço é descartado.</summary>
    private const long MaxAhead = 10 * Rate;

    private float[] _mix = new float[Rate * Channels];

    /// <summary>Quantas amostras (de cada canal) já saíram por <see cref="Take"/>.</summary>
    public long Taken { get; private set; }

    public static long Frames(TimeSpan time) => time.Ticks * Rate / TimeSpan.TicksPerSecond;

    /// <summary>Soma um pedaço (canais intercalados) a partir da posição; o que cai antes do que já saiu se perde.</summary>
    public void Add(long position, ReadOnlySpan<float> samples)
    {
        if (position < Taken)
        {
            var late = Taken - position;
            if (late >= samples.Length / Channels)
                return;
            samples = samples[(int)(late * Channels)..];
            position = Taken;
        }
        if (position - Taken > MaxAhead)
            return;
        var start = (int)(position - Taken) * Channels;
        if (start + samples.Length > _mix.Length)
            Array.Resize(ref _mix, Math.Max(_mix.Length * 2, start + samples.Length));
        for (var i = 0; i < samples.Length; i++)
            _mix[start + i] += samples[i];
    }

    /// <summary>Tira tudo até a posição, em PCM de 16 bits; null se já saiu.</summary>
    public short[]? Take(long until)
    {
        if (until <= Taken)
            return null;
        var pcm = new short[(until - Taken) * Channels];
        var ready = Math.Min(pcm.Length, _mix.Length);
        for (var i = 0; i < ready; i++)
            pcm[i] = (short)MathF.Round(Math.Clamp(_mix[i], -1f, 1f) * short.MaxValue);
        _mix.AsSpan(ready).CopyTo(_mix);
        _mix.AsSpan(_mix.Length - ready).Clear();
        Taken = until;
        return pcm;
    }

    /// <summary>
    /// Uma das fontes. Os instantes que o Windows dá tremem alguns milissegundos: pôr cada pedaço exatamente no dele
    /// estalaria, então ele entra emendado no anterior, e só uma diferença de verdade (silêncio, pausa, som perdido, o
    /// relógio da placa se afastando aos poucos) acerta a posição.
    /// </summary>
    public sealed class Lane(SoundMixer mixer)
    {
        internal const int Tolerance = Rate * 30 / 1000;

        private long? _next;

        public void Add(long position, ReadOnlySpan<float> samples)
        {
            if (_next is { } next)
            {
                var gap = position - next;
                if (Math.Abs(gap) <= Tolerance)
                {
                    position = next;
                }
                else if (gap < 0)
                {
                    // Voltou no tempo: este trecho já foi preenchido.
                    if (-gap >= samples.Length / Channels)
                        return;
                    samples = samples[(int)(-gap * Channels)..];
                    position = next;
                }
            }
            mixer.Add(position, samples);
            _next = position + samples.Length / Channels;
        }
    }
}
