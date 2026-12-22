using System.Diagnostics;
using System.Runtime.InteropServices;
using Visor.Infrastructure;

namespace Visor.Recording;

/// <summary>
/// O som da gravação, pelo WASAPI do Windows: o que sai na saída de som padrão (o "loopback": jogo, vídeo, chamada) e,
/// se pedido, o microfone padrão. O Windows converte os dois para 48 kHz estéreo. Trocar de aparelho no meio (ligar um
/// fone) é seguido. Só existe durante uma gravação. As chamadas podem vir de threads diferentes, todas MTA, uma por vez.
/// </summary>
internal sealed class SoundCapture : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly IMMDeviceEnumerator _devices;
    private readonly List<Input> _inputs = [];
    private readonly SoundMixer _mixer = new();
    private readonly Stopwatch _sinceCheck = new();
    private bool _started;

    private SoundCapture()
    {
        _devices = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(MmDeviceEnumerator, throwOnError: true)!)!;
    }

    /// <summary>Sem som daqui em diante (a trilha continua, em silêncio).</summary>
    public volatile bool Muted;

    /// <summary>
    /// Abre o que foi pedido. O que não abrir vai para <paramref name="problem"/> (um texto para a pessoa), e a gravação
    /// segue com o resto; null se nada abriu.
    /// </summary>
    public static SoundCapture? Open(bool computer, bool microphone, out string? problem)
    {
        problem = null;
        if (!computer && !microphone)
            return null;
        var problems = new List<string>();
        SoundCapture? sound = null;
        try
        {
            sound = new SoundCapture();
            if (computer)
                sound._inputs.Add(new Input(loopback: true, sound._mixer));
            if (microphone)
                sound._inputs.Add(new Input(loopback: false, sound._mixer));
            foreach (var input in sound._inputs)
            {
                try
                {
                    input.Source = new Source(sound._devices, input.Loopback);
                }
                catch (Exception ex)
                {
                    Log.Warn($"Não deu para abrir {input.Name}: {ex.Message}");
                    problems.Add(Explain(ex, input.Loopback));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao abrir o som da gravação", ex);
            problems.Add("O Windows não deixou gravar o som.");
        }
        if (problems.Count > 0)
            problem = string.Join(" ", problems);
        if (sound is not null && sound._inputs.Any(i => i.Source is not null))
            return sound;
        sound?.Dispose();
        return null;
    }

    public void Start()
    {
        _started = true;
        _sinceCheck.Start();
        foreach (var input in _inputs)
            Try(input, source => source.Start());
    }

    /// <summary>Lê o que chegou desde a última vez.</summary>
    /// <param name="position">
    /// A posição na gravação de um instante do relógio do Windows (QPC, em unidades de 100 ns); null se ele fica de fora (pausa).
    /// </param>
    public void Read(Func<long, long?> position)
    {
        if (_sinceCheck.Elapsed > CheckInterval)
        {
            _sinceCheck.Restart();
            foreach (var input in _inputs)
                FollowDefaultDevice(input);
        }
        foreach (var input in _inputs)
        {
            Try(input, source => source.Read((instant, samples) =>
            {
                if (!Muted && position(instant) is { } at)
                    input.Lane.Add(at, samples);
            }));
        }
    }

    /// <summary>O som pronto até a posição, em silêncio onde nada tocou.</summary>
    public short[]? Take(long until) => _mixer.Take(until);

    public void Dispose()
    {
        foreach (var input in _inputs)
        {
            input.Source?.Dispose();
            input.Source = null;
        }
        Release(_devices);
    }

    private void FollowDefaultDevice(Input input)
    {
        try
        {
            if (input.Source is { } current && current.Id == DefaultId(input.Loopback))
                return;
            input.Source?.Dispose();
            input.Source = null;
            input.Source = new Source(_devices, input.Loopback);
            if (_started)
                input.Source.Start();
            input.Lane = new SoundMixer.Lane(_mixer);
            input.Failed = false;
            Log.Info($"Gravação: {input.Name} trocou de aparelho");
        }
        catch (Exception ex)
        {
            Fail(input, ex);
        }
    }

    private string DefaultId(bool loopback)
    {
        _devices.GetDefaultAudioEndpoint(loopback ? Render : Capture, Console, out var device);
        try
        {
            device.GetId(out var id);
            return id;
        }
        finally
        {
            Release(device);
        }
    }

    /// <summary>Um aparelho que some no meio (fone desligado) não derruba a gravação: a cada segundo tenta o padrão de novo.</summary>
    private static void Try(Input input, Action<Source> action)
    {
        if (input.Source is not { } source)
            return;
        try
        {
            action(source);
        }
        catch (Exception ex)
        {
            Fail(input, ex);
        }
    }

    private static void Fail(Input input, Exception ex)
    {
        if (!input.Failed)
            Log.Warn($"Gravação sem {input.Name} por enquanto: {ex.Message}");
        input.Failed = true;
        input.Source?.Dispose();
        input.Source = null;
    }

    private static string Explain(Exception ex, bool loopback) => (loopback, ex) switch
    {
        (true, { HResult: NotFound }) => "O Windows não tem nenhuma saída de som ligada.",
        (true, _) => "O Windows não deixou gravar o som do computador.",
        (false, { HResult: NotFound }) => "O Windows não achou nenhum microfone.",
        (false, UnauthorizedAccessException) => "O microfone está bloqueado: Configurações do Windows → Privacidade e segurança → Microfone.",
        _ => "O Windows não deixou gravar o microfone.",
    };

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
            Marshal.ReleaseComObject(com);
    }

    private sealed class Input(bool loopback, SoundMixer mixer)
    {
        public bool Loopback { get; } = loopback;

        public string Name => Loopback ? "o som do computador" : "o microfone";

        public SoundMixer.Lane Lane { get; set; } = new(mixer);

        public Source? Source { get; set; }

        public bool Failed { get; set; }
    }

    private delegate void OnSamples(long instant, ReadOnlySpan<float> samples);

    /// <summary>Um aparelho aberto.</summary>
    private sealed class Source : IDisposable
    {
        private const int FrameBytes = SoundMixer.Channels * sizeof(float);

        private readonly IAudioClient _client;
        private readonly IAudioCaptureClient _capture;

        public Source(IMMDeviceEnumerator devices, bool loopback)
        {
            devices.GetDefaultAudioEndpoint(loopback ? Render : Capture, Console, out var device);
            object? client = null;
            try
            {
                device.GetId(out var id);
                Id = id;
                device.Activate(typeof(IAudioClient).GUID, ClsCtxAll, IntPtr.Zero, out client);
                _client = (IAudioClient)client;
                var format = new WaveFormat
                {
                    FormatTag = 3, // ponto flutuante
                    Channels = SoundMixer.Channels,
                    SamplesPerSec = SoundMixer.Rate,
                    AvgBytesPerSec = SoundMixer.Rate * FrameBytes,
                    BlockAlign = FrameBytes,
                    BitsPerSample = 32,
                };
                // Um segundo de folga no buffer do Windows: um jogo pesado pode atrasar a thread que lê.
                _client.Initialize(0, AutoConvertPcm | SrcDefaultQuality | (loopback ? Loopback : 0), TimeSpan.TicksPerSecond, 0, format, IntPtr.Zero);
                _client.GetService(typeof(IAudioCaptureClient).GUID, out var capture);
                _capture = (IAudioCaptureClient)capture;
            }
            catch
            {
                Release(client);
                throw;
            }
            finally
            {
                Release(device);
            }
        }

        public string Id { get; }

        public void Start() => _client.Start();

        public unsafe void Read(OnSamples onSamples)
        {
            while (true)
            {
                _capture.GetNextPacketSize(out var waiting);
                if (waiting == 0)
                    return;
                _capture.GetBuffer(out var data, out var frames, out var flags, out _, out var instant);
                try
                {
                    if (frames == 0)
                        return;
                    // Alguns drivers erram o instante; aí vale o de agora menos a duração do pedaço.
                    var now = Instant(Stopwatch.GetTimestamp());
                    if ((flags & TimestampError) != 0 || Math.Abs(now - instant) > 2 * TimeSpan.TicksPerSecond)
                        instant = now - frames * TimeSpan.TicksPerSecond / SoundMixer.Rate;
                    if ((flags & Silent) == 0)
                        onSamples(instant, new ReadOnlySpan<float>((void*)data, (int)frames * SoundMixer.Channels));
                }
                finally
                {
                    _capture.ReleaseBuffer(frames);
                }
            }
        }

        public void Dispose()
        {
            try
            {
                _client.Stop();
            }
            catch (Exception)
            {
                // O aparelho já saiu.
            }
            Release(_capture);
            Release(_client);
        }
    }

    /// <summary>Um valor do Stopwatch (o QPC) nas unidades de 100 ns em que o WASAPI dá os instantes.</summary>
    public static long Instant(long timestamp) =>
        Stopwatch.Frequency == TimeSpan.TicksPerSecond ? timestamp : (long)((decimal)timestamp * TimeSpan.TicksPerSecond / Stopwatch.Frequency);

    // WASAPI. GUIDs e a ordem dos métodos conferidos no Windows.Win32.winmd (win32metadata 71.0.14).

    private const int Render = 0;
    private const int Capture = 1;
    private const int Console = 0; // o aparelho padrão de sempre, não o de chamadas
    private const int ClsCtxAll = 23;
    private const uint Loopback = 0x00020000;
    private const uint SrcDefaultQuality = 0x08000000;
    private const uint AutoConvertPcm = 0x80000000;
    private const uint Silent = 2;
    private const uint TimestampError = 4;
    private const int NotFound = unchecked((int)0x80070490);

    private static readonly Guid MmDeviceEnumerator = new("bcde0395-e52f-467c-8e3d-c4579291692e");

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, in WaveFormat format, IntPtr session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset(); void SetEventHandle();
        void GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out long devicePosition, out long instant);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
