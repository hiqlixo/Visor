using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Visor.Recording;

/// <summary>
/// MP4 (H.264) pelo Media Foundation do Windows (o Sink Writer, de mfreadwrite.dll): o codificador é o do Windows ou o
/// da placa de vídeo, nada de ffmpeg nem DLL de fora (o Controle Inteligente de Aplicativos barra DLL nativa sem
/// assinatura). Os quadros entram em RGB32 e o Sink Writer converte para YUV; se o Windows recusar essa entrada, a
/// conversão para NV12 (BT.709) é feita aqui. Com som, uma segunda trilha em AAC (estéreo, 48 kHz, 192 kbit/s). Tem de ser criado, usado e descartado na mesma thread (MTA).
/// </summary>
internal sealed class Mp4Writer : IFrameWriter
{
    /// <summary>Lado maior e menor que o codificador H.264 do Windows aceita (nível 5.1).</summary>
    public const int MaxLong = 4096;
    public const int MaxShort = 2304;

    /// <summary>Quantos quadros podem esperar o codificador, no vídeo com som (ver <see cref="WaitForEncoder"/>).</summary>
    private const int MaxQueue = 32;

    private readonly IMFSinkWriter _writer;
    private readonly int _stream;
    private readonly bool _nv12;
    private readonly long _frameTicks;
    private readonly int _frameBytes;
    private readonly string _path;
    private readonly int _soundStream = -1;
    private int _queueLimit = 16; // quadros
    private long _soundFrames;
    private long _last = -1;
    private IMFSample? _pending; // o quadro anterior, que só é gravado quando se sabe quanto tempo ele fica
    private bool _finished;
    private bool _started;

    /// <param name="width">Par (o H.264 trabalha com blocos de 2 × 2 na cor).</param>
    /// <param name="height">Par.</param>
    /// <param name="hardware">Deixa o Windows usar o codificador da placa de vídeo, quando houver.</param>
    /// <param name="sound">Com a trilha de som; aí <see cref="AddSound"/> tem de cobrir o vídeo inteiro (silêncio também).</param>
    public Mp4Writer(string path, int width, int height, int fps, bool hardware = true, bool sound = false)
    {
        if (width < 16 || height < 16 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException($"Vídeo de {width} × {height}: precisa de lados pares e de pelo menos 16 px");
        _path = path;
        Width = width;
        Height = height;
        _frameTicks = TimeSpan.TicksPerSecond / fps;
        Check(MFStartup(MfVersion, 0));
        _started = true;
        try
        {
            Check(MFCreateAttributes(out var attributes, 3));
            attributes.SetUINT32(MfReadwriteEnableHardwareTransforms, hardware ? 1u : 0u);
            // O contêiner pelo atributo, e não pela extensão: o arquivo é gravado como "….mp4.parcial" e renomeado no fim.
            attributes.SetGUID(MfTranscodeContainerType, MfTranscodeContainerTypeMpeg4);
            // Com duas trilhas, o freio do Sink Writer pode parar esta thread à espera da outra trilha, que é ela mesma que
            // escreve. O freio com som é o WaitForEncoder, que tem limite.
            if (sound)
                attributes.SetUINT32(MfSinkWriterDisableThrottling, 1);
            Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out _writer));
            Release(attributes);

            // A saída: H.264, com taxa de bits pelo tamanho (~0,1 bit por pixel por quadro, de 1 a 50 Mbit/s).
            Check(MFCreateMediaType(out var output));
            output.SetGUID(MfMtMajorType, MfMediaTypeVideo);
            output.SetGUID(MfMtSubtype, MfVideoFormatH264);
            output.SetUINT32(MfMtAvgBitrate, (uint)Math.Clamp((long)width * height * fps / 10, 1_000_000, 50_000_000));
            output.SetUINT32(MfMtInterlaceMode, 2); // progressivo
            output.SetUINT64(MfMtFrameSize, Pack(width, height));
            output.SetUINT64(MfMtFrameRate, Pack(fps, 1));
            output.SetUINT64(MfMtPixelAspectRatio, Pack(1, 1));
            _writer.AddStream(output, out _stream);
            Release(output);

            try
            {
                SetInput(MfVideoFormatRgb32, width * 4, fps);
                _frameBytes = width * height * 4;
            }
            catch (COMException ex)
            {
                Infrastructure.Log.Warn($"O Media Foundation não aceitou RGB32 ({ex.Message}); convertendo para NV12 aqui");
                SetInput(MfVideoFormatNv12, width, fps);
                _nv12 = true;
                _frameBytes = width * height * 3 / 2;
            }
            if (sound)
                _soundStream = AddSoundStream();
            _writer.BeginWriting();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int Width { get; }

    public int Height { get; }

    public bool HasSound => _soundStream >= 0;

    public long Bytes
    {
        get
        {
            try
            {
                return new FileInfo(_path).Length;
            }
            catch (IOException)
            {
                return 0;
            }
        }
    }

    public void Add(ReadOnlySpan<byte> bgra, TimeSpan time)
    {
        if (_finished)
            throw new InvalidOperationException("O vídeo já foi concluído");
        // O tempo de cada quadro tem de crescer; dois no mesmo instante (relógio parado) ganham 1 ms de diferença.
        var ticks = Math.Max(time.Ticks, _last + TimeSpan.TicksPerMillisecond);
        _last = ticks;
        Check(MFCreateMemoryBuffer(_frameBytes, out var buffer));
        IMFSample? sample = null;
        try
        {
            buffer.Lock(out var data, out _, out _);
            try
            {
                unsafe
                {
                    var target = new Span<byte>((void*)data, _frameBytes);
                    if (_nv12)
                        ToNv12(bgra, target, Width, Height);
                    else
                        bgra[.._frameBytes].CopyTo(target);
                }
            }
            finally
            {
                buffer.Unlock();
            }
            buffer.SetCurrentLength(_frameBytes);
            Check(MFCreateSample(out sample));
            sample.AddBuffer(buffer);
            sample.SetSampleTime(ticks);
            // O MP4 guarda a duração de cada quadro, e não o instante: com a duração fixa, um quadro pulado (PC ocupado,
            // relógio do Windows a 15,6 ms) deixava o vídeo mais curto e acelerado. Cada quadro fica até o próximo.
            WritePending(ticks);
            _pending = sample;
            _pendingTime = ticks;
            sample = null;
        }
        finally
        {
            // Cada buffer tem o tamanho de um quadro: sem soltar já, a memória nativa só voltaria com o coletor.
            Release(sample);
            Release(buffer);
        }
    }

    /// <summary>O pedaço seguinte do som: PCM de 16 bits, estéreo, 48 kHz, emendado no anterior.</summary>
    public void AddSound(ReadOnlySpan<short> pcm)
    {
        if (_finished)
            throw new InvalidOperationException("O vídeo já foi concluído");
        if (!HasSound || pcm.IsEmpty)
            return;
        var bytes = MemoryMarshal.AsBytes(pcm);
        Check(MFCreateMemoryBuffer(bytes.Length, out var buffer));
        IMFSample? sample = null;
        try
        {
            buffer.Lock(out var data, out _, out _);
            try
            {
                unsafe
                {
                    bytes.CopyTo(new Span<byte>((void*)data, bytes.Length));
                }
            }
            finally
            {
                buffer.Unlock();
            }
            buffer.SetCurrentLength(bytes.Length);
            Check(MFCreateSample(out sample));
            sample.AddBuffer(buffer);
            var start = SoundTicks(_soundFrames);
            _soundFrames += pcm.Length / SoundMixer.Channels;
            sample.SetSampleTime(start);
            sample.SetSampleDuration(SoundTicks(_soundFrames) - start);
            _writer.WriteSample(_soundStream, sample);
        }
        finally
        {
            Release(sample);
            Release(buffer);
        }
    }

    private static long SoundTicks(long frames) => frames * TimeSpan.TicksPerSecond / SoundMixer.Rate;

    private int AddSoundStream()
    {
        const int bytesPerFrame = SoundMixer.Channels * sizeof(short);
        IMFMediaType Type(Guid subtype, int bytesPerSecond)
        {
            Check(MFCreateMediaType(out var type));
            type.SetGUID(MfMtMajorType, MfMediaTypeAudio);
            type.SetGUID(MfMtSubtype, subtype);
            type.SetUINT32(MfMtAudioSamplesPerSecond, SoundMixer.Rate);
            type.SetUINT32(MfMtAudioNumChannels, SoundMixer.Channels);
            type.SetUINT32(MfMtAudioBitsPerSample, 16);
            type.SetUINT32(MfMtAudioAvgBytesPerSecond, (uint)bytesPerSecond);
            return type;
        }
        var output = Type(MfAudioFormatAac, 24000); // 192 kbit/s, o máximo do codificador do Windows em estéreo
        var input = Type(MfAudioFormatPcm, SoundMixer.Rate * bytesPerFrame);
        try
        {
            input.SetUINT32(MfMtAudioBlockAlignment, bytesPerFrame);
            _writer.AddStream(output, out var stream);
            _writer.SetInputMediaType(stream, input, null);
            return stream;
        }
        finally
        {
            Release(input);
            Release(output);
        }
    }

    /// <summary>
    /// Espera o codificador vencer os quadros que já tem, para a memória não crescer; enquanto isso, a captura pula
    /// quadros. Quantos ele segura antes de soltar o primeiro varia (o da placa, 2 ou 3; o do Windows, uns 15 num
    /// processador de muitos núcleos), e esperar por esses seria à toa: se a fila não anda, o limite sobe um quadro.
    /// </summary>
    private void WaitForEncoder()
    {
        var queued = QueuedVideoBytes();
        var still = Stopwatch.StartNew(); // há quanto tempo a fila não anda (o Sleep(1) pode levar 15 ms)
        while (queued > (long)_queueLimit * _frameBytes)
        {
            if (still.ElapsedMilliseconds >= (_queueLimit < MaxQueue ? 30 : 200))
            {
                _queueLimit = Math.Min(MaxQueue, _queueLimit + 1);
                return;
            }
            Thread.Sleep(1);
            var now = QueuedVideoBytes();
            if (now < queued)
                still.Restart();
            queued = now;
        }
    }

    /// <summary>Bytes de vídeo que o Sink Writer recebeu e ainda não passou adiante.</summary>
    internal long QueuedVideoBytes()
    {
        var statistics = new SinkWriterStatistics { Size = Marshal.SizeOf<SinkWriterStatistics>() };
        _writer.GetStatistics(_stream, ref statistics);
        return statistics.ByteCountQueued;
    }

    private long _pendingTime;

    private void WritePending(long until)
    {
        if (_pending is null)
            return;
        try
        {
            _pending.SetSampleDuration(Math.Max(TimeSpan.TicksPerMillisecond, until - _pendingTime));
            _writer.WriteSample(_stream, _pending);
        }
        finally
        {
            Release(_pending);
            _pending = null;
        }
        if (HasSound)
            WaitForEncoder();
    }

    public void Finish(TimeSpan end)
    {
        if (_finished)
            return;
        _finished = true;
        WritePending(Math.Max(end.Ticks, _pendingTime + _frameTicks / 2));
        _writer.DoFinalize();
    }

    public void Dispose()
    {
        Release(_pending);
        _pending = null;
        Release(_writer);
        if (_started)
        {
            _started = false;
            MFShutdown();
        }
    }

    private void SetInput(Guid subtype, int stride, int fps)
    {
        Check(MFCreateMediaType(out var input));
        try
        {
            input.SetGUID(MfMtMajorType, MfMediaTypeVideo);
            input.SetGUID(MfMtSubtype, subtype);
            input.SetUINT32(MfMtInterlaceMode, 2);
            input.SetUINT64(MfMtFrameSize, Pack(Width, Height));
            input.SetUINT64(MfMtFrameRate, Pack(fps, 1));
            input.SetUINT64(MfMtPixelAspectRatio, Pack(1, 1));
            // Positivo = linhas de cima para baixo. Sem isso, RGB no Media Foundation é de baixo para cima e o vídeo sai de ponta-cabeça.
            input.SetUINT32(MfMtDefaultStride, (uint)stride);
            if (subtype == MfVideoFormatNv12)
            {
                input.SetUINT32(MfMtYuvMatrix, 1); // BT.709
                input.SetUINT32(MfMtVideoNominalRange, 2); // 16–235
            }
            _writer.SetInputMediaType(_stream, input, null);
        }
        finally
        {
            Release(input);
        }
    }

    /// <summary>BGRA → NV12 (Y inteiro, depois U e V intercalados a meia resolução), BT.709 com a faixa 16–235.</summary>
    internal static void ToNv12(ReadOnlySpan<byte> bgra, Span<byte> nv12, int width, int height)
    {
        var chroma = width * height;
        for (var y = 0; y < height; y += 2)
        {
            for (var x = 0; x < width; x += 2)
            {
                int r = 0, g = 0, b = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var i = ((y + dy) * width + x + dx) * 4;
                        int pb = bgra[i], pg = bgra[i + 1], pr = bgra[i + 2];
                        nv12[(y + dy) * width + x + dx] = (byte)((47 * pr + 157 * pg + 16 * pb + 128 >> 8) + 16);
                        r += pr;
                        g += pg;
                        b += pb;
                    }
                }
                var c = chroma + y / 2 * width + x;
                nv12[c] = (byte)Math.Clamp(((-26 * r - 86 * g + 112 * b) / 4 + 128 >> 8) + 128, 16, 240);
                nv12[c + 1] = (byte)Math.Clamp(((112 * r - 102 * g - 10 * b) / 4 + 128 >> 8) + 128, 16, 240);
            }
        }
    }

    private static ulong Pack(int high, int low) => (ulong)(uint)high << 32 | (uint)low;

    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
            Marshal.ReleaseComObject(com);
    }

    // Media Foundation. GUIDs e a ordem dos métodos conferidos no Windows.Win32.winmd (win32metadata 71.0.45).

    private const uint MfVersion = 0x00020070; // MF_SDK_VERSION << 16 | MF_API_VERSION

    private static readonly Guid MfMtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MfMtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MfMtAvgBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MfMtInterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MfMtFrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MfMtFrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MfMtPixelAspectRatio = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MfMtDefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MfMtYuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    private static readonly Guid MfMtVideoNominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    private static readonly Guid MfMediaTypeVideo = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatH264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatRgb32 = new("00000016-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfVideoFormatNv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfTranscodeContainerType = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    private static readonly Guid MfTranscodeContainerTypeMpeg4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    private static readonly Guid MfReadwriteEnableHardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");

    private static readonly Guid MfSinkWriterDisableThrottling = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
    private static readonly Guid MfMediaTypeAudio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfAudioFormatPcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfAudioFormatAac = new("00001610-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfMtAudioSamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MfMtAudioNumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MfMtAudioBitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MfMtAudioAvgBytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid MfMtAudioBlockAlignment = new("322de230-9eeb-43bd-ab7a-ff412251541d");

    /// <summary>MF_SINK_WRITER_STATISTICS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SinkWriterStatistics
    {
        public int Size;
        public long LastTimestampReceived;
        public long LastTimestampEncoded;
        public long LastTimestampProcessed;
        public long LastStreamTickReceived;
        public long LastSinkSampleRequest;
        public ulong SamplesReceived;
        public ulong SamplesEncoded;
        public ulong SamplesProcessed;
        public ulong StreamTicksReceived;
        public uint ByteCountQueued;
        public ulong ByteCountProcessed;
        public uint OutstandingSinkSampleRequests;
        public uint AverageSampleRateReceived;
        public uint AverageSampleRateEncoded;
        public uint AverageSampleRateProcessed;
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IMFAttributes attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType type);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateSample(out IMFSample sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMemoryBuffer(int maxLength, out IMFMediaBuffer buffer);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IMFAttributes? attributes, out IMFSinkWriter writer);

    // As interfaces só declaram até o último método usado; os anteriores estão aí para manter a posição na tabela.

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
        void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
        void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32(in Guid key, uint value);
        void SetUINT64(in Guid key, ulong value);
        void SetDouble();
        void SetGUID(in Guid key, in Guid value);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
        void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
        void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        void SetUINT32(in Guid key, uint value);
        void SetUINT64(in Guid key, ulong value);
        void SetDouble();
        void SetGUID(in Guid key, in Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
        void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
        void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32();
        void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown(); void LockStore();
        void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime();
        void SetSampleTime(long time);
        void GetSampleDuration();
        void SetSampleDuration(long duration);
        void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer();
        void AddBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        void Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        void Unlock();
        void GetCurrentLength();
        void SetCurrentLength(int length);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSinkWriter
    {
        void AddStream(IMFMediaType targetType, out int streamIndex);
        void SetInputMediaType(int streamIndex, IMFMediaType inputType, IMFAttributes? encodingParameters);
        void BeginWriting();
        void WriteSample(int streamIndex, IMFSample sample);
        void SendStreamTick(); void PlaceMarker(); void NotifyEndOfSegment(); void Flush();
        void DoFinalize(); // IMFSinkWriter::Finalize
        void GetServiceForStream();
        void GetStatistics(int streamIndex, ref SinkWriterStatistics statistics);
    }
}
