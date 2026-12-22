using System.Buffers.Binary;
using System.Diagnostics;
using Visor.Capture;
using Visor.Recording;
using Visor.Settings;
using Xunit.Abstractions;

namespace Visor.Tests;

/// <summary>O som da gravação em vídeo (seção 39 do CLAUDE.md).</summary>
[Collection(WindowTests.Name)]
public class SoundTests(ITestOutputHelper output)
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "som");

    [Fact]
    public void SilenceFillsWhatNobodyPlayed()
    {
        var mixer = new SoundMixer();
        mixer.Add(4, Constant(2, 0.5f));
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0, 16384, 16384, 16384, 16384, 0, 0, 0, 0], mixer.Take(8)!);
        Assert.Null(mixer.Take(8));
        Assert.Null(mixer.Take(3));
        // Mais do que cabe no buffer (a thread do som ficou parada): sai tudo, em silêncio.
        Assert.Equal(200_000 * 2, mixer.Take(200_008)!.Length);
        Assert.Equal(200_008, mixer.Taken);
    }

    [Fact]
    public void TheTwoSourcesAreAddedAndNeverWrapAround()
    {
        var mixer = new SoundMixer();
        mixer.Add(0, Constant(3, 0.25f));
        mixer.Add(1, Constant(1, 0.25f));
        mixer.Add(2, Constant(1, 0.9f)); // passa do máximo: fica no máximo, sem virar negativo
        var pcm = mixer.Take(3)!;
        Assert.Equal([8192, 16384, 32767], new[] { pcm[0], pcm[2], pcm[4] });
    }

    [Fact]
    public void WhatArrivesTooLateIsCut()
    {
        var mixer = new SoundMixer();
        mixer.Take(10);
        mixer.Add(0, Constant(10, 1));
        mixer.Add(8, Constant(4, 1)); // só as duas últimas ainda cabem
        Assert.Equal([32767, 32767, 32767, 32767, 0, 0], mixer.Take(13)!);
        mixer.Add(long.MaxValue / 4, Constant(4, 1)); // instante absurdo de um driver
        Assert.Equal(0, mixer.Take(14)![0]);
    }

    [Fact]
    public void PiecesAreJoinedUnlessTheGapIsReal()
    {
        var mixer = new SoundMixer();
        var lane = new SoundMixer.Lane(mixer);
        lane.Add(0, Constant(480, 0.5f));
        lane.Add(480 + 90, Constant(480, 0.5f)); // o instante tremeu 2 ms: emendado
        lane.Add(960 - 90, Constant(480, 0.5f));
        lane.Add(9600, Constant(480, 0.5f)); // silêncio de verdade
        lane.Add(9600 - 4800, Constant(480, 0.5f)); // de novo o que já passou: fora
        var pcm = mixer.Take(12000)!;
        Assert.All(pcm[..(1440 * 2)], s => Assert.Equal(16384, s));
        Assert.All(pcm[(1440 * 2)..(9600 * 2)], s => Assert.Equal(0, s));
        Assert.All(pcm[(9600 * 2)..(10080 * 2)], s => Assert.Equal(16384, s));
        Assert.All(pcm[(10080 * 2)..], s => Assert.Equal(0, s));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheVideoHasTheSoundAtTheRightTime(bool hardware) => Sta.Run(() =>
    {
        // Um apito de 440 Hz de 1,0 a 1,5 s, em pedaços de 20 ms misturados com os quadros, 300 ms atrás deles como na gravação.
        const int w = 320, h = 240, fps = 30;
        var path = Fresh(hardware ? "apito-placa.mp4" : "apito-windows.mp4");
        var tone = new short[SoundMixer.Rate * 2 * 2];
        for (var i = SoundMixer.Rate; i < SoundMixer.Rate * 3 / 2; i++)
            tone[i * 2] = tone[i * 2 + 1] = (short)(12000 * Math.Sin(2 * Math.PI * 440 * i / SoundMixer.Rate));
        using (var video = new Mp4Writer(path, w, h, fps, hardware, sound: true))
        {
            Assert.True(video.HasSound);
            var frame = new byte[w * h * 4];
            var sent = 0;
            for (var i = 0; i < 2 * fps; i++)
            {
                video.Add(frame, TimeSpan.FromSeconds(i / (double)fps));
                var until = Math.Max(0, (i * SoundMixer.Rate / fps - SoundMixer.Rate * 3 / 10) * 2);
                if (until > sent)
                    video.AddSound(tone.AsSpan(sent..until));
                sent = Math.Max(sent, until);
            }
            video.AddSound(tone.AsSpan(sent..));
            video.Finish(TimeSpan.FromSeconds(2));
        }

        var (rate, left) = ReadSound(path);
        var start = Array.FindIndex(left, s => Math.Abs((int)s) > 3000) / (double)rate;
        var end = Array.FindLastIndex(left, s => Math.Abs((int)s) > 3000) / (double)rate;
        output.WriteLine($"apito de {start:0.000} a {end:0.000} s; trilha de {left.Length / (double)rate:0.000} s");
        Assert.InRange(start, 0.95, 1.06);
        Assert.InRange(end, 1.45, 1.56);
        var middle = left[(int)((start + 0.1) * rate)..(int)((start + 0.4) * rate)];
        var crossings = middle.Zip(middle.Skip(1)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(crossings / 0.3, 430, 450);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneTrackFarAheadOfTheOtherDoesNotStopTheRecording(bool hardware) => Sta.Run(() =>
    {
        // A tela de bloqueio segura os quadros por minutos e o som continua; ou o contrário. Tudo na mesma thread: se o
        // Sink Writer parasse à espera da outra trilha, a gravação travaria para sempre.
        const int w = 1920, h = 1080;
        var path = Fresh(hardware ? "longe-placa.mp4" : "longe-windows.mp4");
        long most = 0;
        var clock = Stopwatch.StartNew();
        var writing = Task.Run(() =>
        {
            using var video = new Mp4Writer(path, w, h, 30, hardware, sound: true);
            var frame = new byte[w * h * 4];
            var second = new short[SoundMixer.Rate * 2];
            video.Add(frame, TimeSpan.Zero);
            for (var i = 0; i < 60; i++)
                video.AddSound(second); // o som 60 s na frente
            for (var i = 0; i < 90; i++)
            {
                new Random(i).NextBytes(frame.AsSpan(0, w * 4 * 200));
                video.Add(frame, TimeSpan.FromSeconds(60 + i / 30.0)); // e agora 3 s de vídeo sem som
                most = Math.Max(most, video.QueuedVideoBytes());
            }
            output.WriteLine($"quadros escritos em {clock.ElapsedMilliseconds} ms");
            for (var i = 0; i < 3; i++)
                video.AddSound(second);
            video.Finish(TimeSpan.FromSeconds(63));
        });
        Assert.True(writing.Wait(TimeSpan.FromSeconds(60)), "o codificador travou");
        output.WriteLine($"terminou em {clock.ElapsedMilliseconds} ms; fila de até {most / 1024 / 1024} MB");
        var (rate, left) = ReadSound(path);
        Assert.InRange(left.Length / (double)rate, 62.8, 63.2);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSoundDoesNotSlowTheVideoDown(bool hardware) => Sta.Run(() =>
    {
        // O freio com som é nosso (WaitForEncoder): se ele esperasse à toa por um codificador que segura vários quadros, o
        // vídeo perderia quadros. Na velocidade máxima, com e sem som têm de levar quase o mesmo tempo.
        const int w = 1920, h = 1080, count = 60;
        var frames = Enumerable.Range(0, 4).Select(i =>
        {
            var frame = new byte[w * h * 4];
            new Random(i).NextBytes(frame.AsSpan(0, w * 4 * 200));
            return frame;
        }).ToArray();
        long most = 0;
        long Write(bool sound)
        {
            using var video = new Mp4Writer(Fresh($"velocidade-{hardware}-{sound}.mp4"), w, h, 60, hardware, sound: sound);
            var piece = new short[SoundMixer.Rate / 60 * 2];
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                video.Add(frames[i % 4], TimeSpan.FromSeconds(i / 60.0));
                if (sound && i >= 18)
                    video.AddSound(piece); // 300 ms atrás, como na gravação
                most = Math.Max(most, video.QueuedVideoBytes());
            }
            for (var i = 0; sound && i < 18; i++)
                video.AddSound(piece);
            video.Finish(TimeSpan.FromSeconds(1));
            return clock.ElapsedMilliseconds;
        }
        var silent = Write(sound: false);
        output.WriteLine($"sem som: {silent} ms, fila de até {most / 1024 / 1024} MB");
        most = 0;
        var loud = Write(sound: true);
        output.WriteLine($"com som: {loud} ms, fila de até {most / 1024 / 1024} MB");
        Assert.True(loud < silent * 1.5 + 1000, $"com som {loud} ms, sem som {silent} ms");
    });

    [Fact]
    public void ARecordingWithSoundHasTheTrackOrSaysWhyNot() => Sta.Run(() =>
    {
        // O PC tem saída de som; a máquina do GitHub não. Nos dois casos o vídeo tem de sair.
        var (result, sound) = Record(() =>
        {
            Thread.Sleep(600);
            ScreenRecording.Current!.TogglePause();
            Thread.Sleep(500); // fica de fora do som também
            ScreenRecording.Current!.TogglePause();
            ScreenRecording.Current!.ToggleSound();
            Thread.Sleep(600);
        });
        output.WriteLine($"som: {result.HasSound}; {result.SoundProblem}");
        Assert.Equal(result.HasSound, result.SoundProblem is null);
        if (sound is not var (rate, left))
            return;
        Assert.InRange(left.Length / (double)rate - result.Duration.TotalSeconds, -0.1, 0.1);
    });

    /// <summary>
    /// Toca um apito baixinho na saída de som e confere que ele saiu no vídeo, na hora certa. Faz barulho, então só roda
    /// com VISOR_TEST_SOUND=1, e com o PC em silêncio: música ou voz por perto de 1000 Hz muda a duração medida.
    /// </summary>
    [Fact]
    public void RecordsWhatTheComputerPlays() => Sta.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("VISOR_TEST_SOUND") != "1")
            return;
        using var player = new System.Media.SoundPlayer(new MemoryStream(Beep(0.4, 1000, 1000)));
        player.Load();
        var asked = TimeSpan.Zero;
        var (result, sound) = Record(() =>
        {
            var clock = Stopwatch.StartNew();
            Thread.Sleep(1000);
            asked = clock.Elapsed;
            player.PlaySync();
            Thread.Sleep(600);
        });
        Assert.True(result.HasSound, result.SoundProblem);
        var (rate, left) = sound!.Value;
        // Só a frequência do apito, em janelas de 10 ms: o PC pode estar tocando outra coisa ao mesmo tempo.
        var window = rate / 100;
        var strength = Enumerable.Range(0, left.Length / window).Select(i => ToneStrength(left.AsSpan(i * window, window), 1000, rate)).ToArray();
        var peak = strength.Max();
        output.WriteLine($"apito com amplitude de até {peak:0}");
        Assert.True(peak > 50, $"não gravou o apito (amplitude {peak:0})");
        var start = Array.FindIndex(strength, s => s > peak / 2) / 100.0;
        var end = (Array.FindLastIndex(strength, s => s > peak / 2) + 1) / 100.0;
        output.WriteLine($"pedido em {asked.TotalSeconds:0.000} s, gravado de {start:0.000} a {end:0.000} s");
        Assert.InRange(start - asked.TotalSeconds, -0.05, 0.5); // o Windows leva um pouco para começar a tocar
        Assert.InRange(end - start, 0.35, 0.45);
    });

    [Fact]
    public void TheSoundButtonOnlyAppearsWithSound() => Sta.Run(() =>
    {
        var panel = new RecordingPanel("MP4", sound: true);
        Assert.True(panel.ShowsSound);
        Print(panel, "painel-com-som.png");
        panel.SetMuted(true);
        Print(panel, "painel-mudo.png");
        Assert.False(new RecordingPanel("GIF").ShowsSound);
        var settings = new AppSettings();
        Assert.Equal((true, false), (settings.RecordSound, settings.RecordMicrophone));
    });

    private static (RecordingResult Result, (int Rate, short[] Left)? Sound) Record(Action during)
    {
        if (Directory.Exists(Folder + "-sessao"))
            Directory.Delete(Folder + "-sessao", recursive: true);
        ScreenRecording.Headless = true;
        try
        {
            var options = new RecordingOptions(RecordingFormat.Mp4, 30, Cursor: true, Folder + "-sessao", "Com som", ComputerSound: true);
            var running = Task.Run(() => ScreenRecording.RunAsync(new PixelRect(0, 0, 200, 120), options));
            var limit = DateTime.UtcNow.AddSeconds(15);
            while (ScreenRecording.Current is null && !running.IsCompleted && DateTime.UtcNow < limit)
                Thread.Sleep(5);
            Assert.True(ScreenRecording.Current!.Started.Wait(TimeSpan.FromSeconds(15)), "a gravação não começou");
            during();
            ScreenRecording.Current!.Stop();
            var result = running.GetAwaiter().GetResult()!;
            return (result, result.HasSound ? ReadSound(result.Path) : null);
        }
        finally
        {
            ScreenRecording.Headless = false;
        }
    }

    /// <summary>O canal esquerdo da trilha de som, decodificado pelo próprio Windows (MediaTranscoder para WAV).</summary>
    private static (int Rate, short[] Left) ReadSound(string path)
    {
        async Task<string> Convert()
        {
            var source = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
            var target = await folder.CreateFileAsync(Path.GetFileNameWithoutExtension(path) + ".wav", Windows.Storage.CreationCollisionOption.ReplaceExisting);
            var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateWav(Windows.Media.MediaProperties.AudioEncodingQuality.High);
            var ready = await new Windows.Media.Transcoding.MediaTranscoder().PrepareFileTranscodeAsync(source, target, profile);
            Assert.True(ready.CanTranscode, $"sem trilha de som legível: {ready.FailureReason}");
            await ready.TranscodeAsync();
            return target.Path;
        }
        var wav = File.ReadAllBytes(Task.Run(Convert).GetAwaiter().GetResult());
        int rate = 0, channels = 0;
        for (var at = 12; at + 8 <= wav.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at + 4));
            var body = at + 8;
            var id = System.Text.Encoding.ASCII.GetString(wav, at, 4);
            if (id == "fmt ")
            {
                channels = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(body + 4));
                Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(body + 14)));
            }
            else if (id == "data")
            {
                var left = new short[Math.Min(size, wav.Length - body) / 2 / channels];
                for (var i = 0; i < left.Length; i++)
                    left[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(body + i * 2 * channels));
                return (rate, left);
            }
            at = body + size + size % 2;
        }
        throw new InvalidDataException("WAV sem os blocos fmt e data");
    }

    /// <summary>A amplitude de uma frequência no trecho (uma linha da transformada de Fourier).</summary>
    private static double ToneStrength(ReadOnlySpan<short> samples, double frequency, int rate)
    {
        double re = 0, im = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var angle = 2 * Math.PI * frequency * i / rate;
            re += samples[i] * Math.Cos(angle);
            im += samples[i] * Math.Sin(angle);
        }
        return 2 * Math.Sqrt(re * re + im * im) / samples.Length;
    }

    private static byte[] Beep(double seconds, int frequency, int amplitude)
    {
        var frames = (int)(seconds * SoundMixer.Rate);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SoundMixer.Rate);
        writer.Write(SoundMixer.Rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 2);
        for (var i = 0; i < frames; i++)
            writer.Write((short)(amplitude * Math.Sin(2 * Math.PI * frequency * i / SoundMixer.Rate)));
        return stream.ToArray();
    }

    /// <summary>O conteúdo do painel num PNG, para revisão visual (a janela não aparece).</summary>
    private static void Print(RecordingPanel panel, string name)
    {
        var content = (System.Windows.FrameworkElement)panel.Content;
        content.Measure(new System.Windows.Size(600, 200));
        content.Arrange(new System.Windows.Rect(content.DesiredSize));
        content.UpdateLayout();
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)content.DesiredSize.Width * 2, (int)content.DesiredSize.Height * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(content);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = File.Create(Fresh(name));
        encoder.Save(stream);
    }

    private static float[] Constant(int frames, float value)
    {
        var samples = new float[frames * SoundMixer.Channels];
        Array.Fill(samples, value);
        return samples;
    }

    private static string Fresh(string name)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name);
        File.Delete(path);
        return path;
    }
}
