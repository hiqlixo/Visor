using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Visor.Capture;
using Visor.Infrastructure;
using Visor.Native;
using Visor.Output;

namespace Visor.Recording;

internal enum RecordingFormat
{
    Gif,
    Mp4,
}

/// <param name="Folder">Onde o arquivo fica (a pasta das capturas, ou a temporária se salvar está desligado).</param>
/// <param name="Name">O nome sem extensão (o modelo das configurações).</param>
internal sealed record RecordingOptions(RecordingFormat Format, int Fps, bool Cursor, string Folder, string Name)
{
    public string Extension => Format == RecordingFormat.Gif ? ".gif" : ".mp4";
}

/// <param name="Poster">O primeiro quadro (para a miniatura).</param>
internal sealed record RecordingResult(string Path, BitmapSource Poster, TimeSpan Duration, long Bytes, int Frames);

/// <summary>
/// Grava uma região da tela em GIF ou MP4. Duas threads: a de captura copia a região no ritmo pedido (relógio do
/// Windows a 1 ms enquanto dura) e a de gravação codifica. Entre elas, poucos quadros reaproveitados: se a gravação
/// atrasar (GIF grande, vídeo que muda inteiro), a captura pula o quadro, e o tempo dos seguintes continua certo
/// (cada quadro leva o instante em que foi copiado). Moldura vermelha por fora da região e painel com o tempo,
/// Pausar, Parar e Cancelar; os dois ficam fora da gravação. O atalho de novo também para.
/// </summary>
internal sealed class ScreenRecording
{
    private const int PoolSize = 4;

    private static readonly Color Recording = Color.FromRgb(0xEF, 0x44, 0x44);
    private static readonly Color Paused = Color.FromRgb(0xF5, 0x9E, 0x0B);

    private readonly PixelRect _region;
    private readonly RecordingOptions _options;
    private readonly string _partial;
    private readonly Stopwatch _clock = new();
    private readonly BlockingCollection<(byte[] Pixels, TimeSpan Time)> _frames = [];
    private readonly ConcurrentBag<byte[]> _free = [];
    private readonly TaskCompletionSource<bool> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously); // true = parar e salvar; false = cancelar
    private readonly TaskCompletionSource<(int Width, int Height)> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IFrameWriter? _writer;
    private Window? _frame;
    private RecordingPanel? _panel;
    private DispatcherTimer? _ticker;
    private byte[]? _poster;
    private int _width;
    private int _height;
    private int _created;
    private int _dropped;
    private int _failedGrabs;
    private volatile bool _stopping;
    private volatile bool _paused;
    private long _pausedTicks;      // tempo parado somado (fica fora do vídeo)
    private TimeSpan _pausedAt;
    private TimeSpan _end;
    private Exception? _error;

    private ScreenRecording(PixelRect region, RecordingOptions options)
    {
        _region = region;
        _options = options;
        // Sem a extensão de imagem no fim: as capturas recentes e o Explorer não tentam abrir o arquivo pela metade.
        _partial = Path.Combine(options.Folder, $"~{options.Name}{options.Extension}.parcial");
    }

    /// <summary>Sem a moldura nem o painel (os testes gravam um pedaço da tela sem pôr janelas na frente de quem usa o PC).</summary>
    internal static bool Headless { get; set; }

    /// <summary>A gravação em andamento, se houver (o atalho de novo para).</summary>
    public static ScreenRecording? Current { get; private set; }

    public RecordingFormat Format => _options.Format;

    /// <summary>
    /// Termina quando o relógio da gravação começa: depois de o codificador abrir, o que no MP4 com a placa de vídeo
    /// leva de 0,2 a 0,8 s. Antes disso nada é gravado, e pausar não faz nada.
    /// </summary>
    internal Task Started => _started.Task;

    /// <summary>
    /// Grava a região até Parar (devolve o arquivo) ou Cancelar (null). Falha ao começar (o Windows sem o codificador,
    /// pasta sem permissão) ou no meio vira exceção, e o arquivo pela metade é apagado.
    /// </summary>
    public static async Task<RecordingResult?> RunAsync(PixelRect region, RecordingOptions options)
    {
        var session = new ScreenRecording(region, options);
        Current = session;
        try
        {
            return await session.RunAsync();
        }
        finally
        {
            Current = null;
        }
    }

    public void Stop() => _ended.TrySetResult(true);

    public void Cancel() => _ended.TrySetResult(false);

    public void TogglePause()
    {
        if (_stopping || !_started.Task.IsCompleted)
            return;
        if (_paused)
        {
            Interlocked.Add(ref _pausedTicks, (_clock.Elapsed - _pausedAt).Ticks);
            _paused = false;
        }
        else
        {
            _pausedAt = _clock.Elapsed;
            _paused = true;
        }
        if (_frame is not null)
            RegionFrame.SetColor(_frame, _paused ? Paused : Recording);
        _panel?.SetPaused(_paused);
        Log.Info(_paused ? "Gravação pausada" : "Gravação continuada");
    }

    /// <summary>O tempo do vídeo agora (sem as pausas).</summary>
    private TimeSpan Elapsed => (_paused ? _pausedAt : _clock.Elapsed) - TimeSpan.FromTicks(Interlocked.Read(ref _pausedTicks));

    private async Task<RecordingResult?> RunAsync()
    {
        Directory.CreateDirectory(_options.Folder);
        var writing = new Thread(WriteLoop) { IsBackground = true, Name = "Visor gravação" };
        writing.SetApartmentState(ApartmentState.MTA); // o Media Foundation
        writing.Start();
        try
        {
            (_width, _height) = await _ready.Task;
        }
        catch
        {
            writing.Join();
            DeletePartial();
            throw;
        }

        if (!Headless)
            ShowWindows();

        NativeMethods.timeBeginPeriod(1);
        bool save;
        try
        {
            // O desenho na tela sai da captura e entra pelo FrameGrabber (nunca dobrado nem faltando).
            Ink.ScreenInk.Current?.BeginCapture();
            _clock.Start();
            _started.TrySetResult();
            var capturing = new Thread(CaptureLoop) { IsBackground = true, Name = "Visor captura", Priority = ThreadPriority.AboveNormal };
            capturing.Start();
            Log.Info($"Gravação {_options.Format} iniciada em {_region} ({_width}x{_height}, {_options.Fps} quadros/s)");

            save = await _ended.Task;
            _end = Elapsed;
            _stopping = true;
            _ticker?.Stop();
            _panel?.ShowSaving(save);
            await Task.Run(() =>
            {
                capturing.Join();
                writing.Join();
            });
        }
        finally
        {
            NativeMethods.timeEndPeriod(1);
            Ink.ScreenInk.Current?.EndCapture();
            _frame?.Close();
            _panel?.Close();
        }

        if (_error is not null || !save)
        {
            DeletePartial();
            if (_error is not null)
                throw new InvalidOperationException($"A gravação falhou: {_error.Message}", _error);
            Log.Info("Gravação cancelada");
            return null;
        }
        var path = UniquePath();
        File.Move(_partial, path);
        var bytes = new FileInfo(path).Length;
        var poster = BitmapSource.Create(_width, _height, 96, 96, PixelFormats.Bgr32, null, _poster!, _width * 4);
        poster.Freeze();
        var frames = (_writer as GifWriter)?.Frames ?? 0;
        Log.Info($"Gravação concluída: {path}, {_end.TotalSeconds:0.0} s, {bytes / 1024} KB, {_dropped} quadros pulados");
        return new RecordingResult(path, poster, _end, bytes, frames);
    }

    private void ShowWindows()
    {
        var monitor = Displays.At(Displays.GetAll(), _region.X + _region.Width / 2, _region.Y + _region.Height / 2);
        var panel = new RecordingPanel(_options.Format == RecordingFormat.Gif ? "GIF" : "MP4");
        panel.StopRequested += Stop;
        panel.CancelRequested += Cancel;
        panel.PauseRequested += TogglePause;
        panel.Loaded += (_, _) => RegionFrame.PlaceNear(panel, _region, monitor);
        _frame = RegionFrame.Create(_region, monitor, Recording);
        _panel = panel;
        _frame.Show();
        panel.Show();
        _ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _ticker.Tick += (_, _) => panel.Update(Elapsed, _writer?.Bytes ?? 0);
        _ticker.Start();
    }

    /// <summary>A thread de gravação: cria o arquivo (avisa o tamanho por <see cref="_ready"/>) e codifica os quadros.</summary>
    private void WriteLoop()
    {
        try
        {
            _writer = CreateWriter(out var width, out var height);
        }
        catch (Exception ex)
        {
            Log.Error($"Não deu para começar a gravação {_options.Format}", ex);
            _ready.TrySetException(ex);
            return;
        }
        _ready.TrySetResult((_writer.Width, _writer.Height));
        try
        {
            foreach (var (pixels, time) in _frames.GetConsumingEnumerable())
            {
                if (_error is null)
                {
                    try
                    {
                        _poster ??= (byte[])pixels.Clone();
                        _writer.Add(pixels, time);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Falha ao gravar um quadro", ex);
                        _error = ex;
                        Stop();
                    }
                }
                _free.Add(pixels);
            }
            if (_error is null && _poster is not null)
                _writer.Finish(_end);
            else if (_error is null)
                _error = new InvalidOperationException("Nenhum quadro foi copiado da tela");
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao concluir a gravação", ex);
            _error ??= ex;
        }
        finally
        {
            try
            {
                _writer.Dispose();
            }
            catch (Exception ex)
            {
                Log.Warn($"Falha ao fechar o arquivo da gravação: {ex.Message}");
            }
        }
    }

    private IFrameWriter CreateWriter(out int width, out int height)
    {
        if (_options.Format == RecordingFormat.Gif)
        {
            (width, height) = (_region.Width, _region.Height);
            return new GifWriter(new FileStream(_partial, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16), width, height);
        }
        // O H.264 do Windows tem limite de tamanho; a região maior (vários monitores) é reduzida. Se o codificador recusar
        // um tamanho, tenta o seguinte, menor.
        Exception? last = null;
        foreach (var (w, h) in VideoSizes(_region.Width, _region.Height))
        {
            try
            {
                (width, height) = (w, h);
                return new Mp4Writer(_partial, w, h, _options.Fps);
            }
            catch (Exception ex)
            {
                Log.Warn($"O codificador de vídeo recusou {w}x{h}: {ex.Message}");
                last = ex;
                DeletePartial();
            }
        }
        throw new InvalidOperationException("O Windows não conseguiu abrir o codificador de vídeo (H.264). As edições N do Windows precisam do Media Feature Pack.", last);
    }

    /// <summary>
    /// Os tamanhos a tentar para o MP4, do maior para o menor: a região (lados pares) se couber no limite do H.264, depois
    /// reduzida para caber em 3840 × 2160 e em 1920 × 1080 (deitado ou em pé, como a região).
    /// </summary>
    internal static List<(int Width, int Height)> VideoSizes(int width, int height)
    {
        var sizes = new List<(int, int)>();
        void Fit(int longSide, int shortSide)
        {
            var (maxW, maxH) = width >= height ? (longSide, shortSide) : (shortSide, longSide);
            var scale = Math.Min(1, Math.Min((double)maxW / width, (double)maxH / height));
            var w = Math.Max(16, (int)(width * scale) & ~1);
            var h = Math.Max(16, (int)(height * scale) & ~1);
            if (!sizes.Contains((w, h)))
                sizes.Add((w, h));
        }
        Fit(Mp4Writer.MaxLong, Mp4Writer.MaxShort);
        Fit(3840, 2160);
        Fit(1920, 1080);
        return sizes;
    }

    /// <summary>A thread de captura: copia a região a cada 1/fps s, até parar.</summary>
    private void CaptureLoop()
    {
        try
        {
            using var grabber = new FrameGrabber(_region, _width, _height, _options.Cursor);
            var interval = TimeSpan.FromSeconds(1.0 / _options.Fps);
            var next = TimeSpan.Zero;
            while (!_stopping)
            {
                var wait = next - _clock.Elapsed;
                if (wait > TimeSpan.Zero)
                {
                    Thread.Sleep(wait);
                    continue;
                }
                // Atrasou mais de um quadro (o PC ocupado): segue do agora, sem copiar vários de uma vez.
                next = next + interval < _clock.Elapsed ? _clock.Elapsed : next + interval;
                if (_paused)
                    continue;
                if (!_free.TryTake(out var buffer))
                {
                    if (Interlocked.Increment(ref _created) > PoolSize)
                    {
                        Interlocked.Decrement(ref _created);
                        _dropped++; // a gravação ainda não devolveu nenhum: pula este quadro
                        continue;
                    }
                    buffer = new byte[grabber.FrameBytes];
                }
                var time = Elapsed;
                try
                {
                    grabber.Grab(buffer);
                }
                catch (Exception ex)
                {
                    // A tela do UAC e a de bloqueio não deixam copiar; a gravação continua quando a tela volta.
                    if (_failedGrabs++ == 0)
                        Log.Warn($"Não deu para copiar a tela durante a gravação: {ex.Message}");
                    _free.Add(buffer);
                    continue;
                }
                _frames.Add((buffer, time));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha na captura da gravação", ex);
            _error ??= ex;
            Stop();
        }
        finally
        {
            _frames.CompleteAdding();
        }
    }

    private string UniquePath()
    {
        var path = Path.Combine(_options.Folder, _options.Name + _options.Extension);
        for (var i = 2; File.Exists(path); i++)
            path = Path.Combine(_options.Folder, $"{_options.Name} ({i}){_options.Extension}");
        return path;
    }

    private void DeletePartial()
    {
        try
        {
            File.Delete(_partial);
        }
        catch (Exception ex)
        {
            Log.Warn($"Não deu para apagar {_partial}: {ex.Message}");
        }
    }
}
