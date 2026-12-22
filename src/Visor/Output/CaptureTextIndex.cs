using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Infrastructure;
using Visor.Recognition;

namespace Visor.Output;

/// <summary>
/// O texto de cada captura, lido pelo OCR do Windows, para a busca das capturas recentes. Só existe com a opção ligada
/// (Configurações → "Procurar pelo texto das capturas") e fica num arquivo do próprio PC, em dados\texto-capturas.json;
/// desligar apaga o arquivo. Lê em segundo plano, uma imagem de cada vez, da mais nova para a mais velha, quando a
/// opção é ligada, quando o app abre e quando a janela das recentes abre ou muda. Vale para o arquivo como ele está: uma captura editada
/// (com uma tarja, por exemplo) é lida de novo, e até lá o texto antigo dela não aparece na busca.
/// </summary>
internal sealed class CaptureTextIndex
{
    private const int SaveEvery = 25; // capturas lidas entre uma gravação e outra
    private const int SliceHeight = 4000; // as capturas com rolagem são lidas em pedaços: inteiras, a letra encolheria

    private sealed record Entry(long Size, DateTime Modified, string Text);

    private readonly string _file;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private string _root = "";
    private bool _running;
    private bool _again;
    private volatile bool _stopped;

    public CaptureTextIndex(string file)
    {
        _file = file;
        Load();
    }

    /// <summary>O índice em uso; null com a opção desligada. O App põe.</summary>
    public static CaptureTextIndex? Current { get; private set; }

    /// <summary>Lê o texto de uma imagem; os testes trocam.</summary>
    internal static Func<string, Task<string>> Read { get; set; } = ReadImageAsync;

    /// <summary>Com que dicionário ler (das configurações, posto pelo App).</summary>
    public static OcrLanguage Language { get; set; } = OcrLanguage.Auto;

    /// <summary>Quantas faltam ler (0 = terminou). Vem de uma thread de trabalho.</summary>
    public static event Action<int>? Progress;

    /// <summary>Liga (e já começa a ler <paramref name="root"/>) ou desliga, apagando o que foi lido.</summary>
    public static void Use(bool on, string file, string root)
    {
        if (on)
        {
            Current ??= new CaptureTextIndex(file);
            Current.Update(root);
            return;
        }
        if (Current is { } index)
        {
            Current = null;
            index.Stop();
        }
        try
        {
            File.Delete(file);
        }
        catch (DirectoryNotFoundException)
        {
            // Nunca houve.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Não consegui apagar {file}", ex);
        }
    }

    /// <summary>O texto de um arquivo, se ele foi lido e não mudou desde então.</summary>
    public string? TextOf(FileInfo file)
    {
        lock (_lock)
            return Fresh(file) ? _entries[file.FullName].Text : null;
    }

    /// <summary>Lê em segundo plano as imagens novas ou mudadas e esquece as que saíram da pasta.</summary>
    public Task Update(string root)
    {
        lock (_lock)
        {
            _root = root;
            if (_running)
            {
                _again = true; // entrou captura no meio da leitura: passa de novo no fim
                return Task.CompletedTask;
            }
            _running = true;
        }
        return Task.Run(async () =>
        {
            try
            {
                bool again;
                do
                {
                    string folder;
                    lock (_lock)
                    {
                        _again = false;
                        folder = _root;
                    }
                    await RunAsync(folder);
                    lock (_lock)
                    {
                        again = _again && !_stopped;
                        _running = again;
                    }
                }
                while (again);
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao ler o texto das capturas", ex);
                lock (_lock)
                    _running = false;
            }
        });
    }

    private async Task RunAsync(string root)
    {
        var files = CaptureFolders.Files(root).Where(f => ImageFiles.IsImage(f.FullName)).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        List<FileInfo> missing;
        bool dirty;
        lock (_lock)
        {
            var there = files.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var gone = _entries.Keys.Where(k => !there.Contains(k)).ToList();
            foreach (var path in gone)
                _entries.Remove(path);
            dirty = gone.Count > 0;
            missing = [.. files.Where(f => !Fresh(f))];
        }
        int left = missing.Count, read = 0;
        foreach (var file in missing)
        {
            if (_stopped)
                return;
            string text;
            try
            {
                text = await Read(file.FullName);
            }
            catch (InvalidOperationException ex) when (!TextRecognition.IsAvailable)
            {
                Log.Error("O Windows não tem o OCR instalado: a busca pelo texto fica parada", ex);
                break;
            }
            catch (IOException ex)
            {
                // Em uso ou ainda sendo gravada: fica para a próxima vez.
                Log.Warn($"Texto da captura {file.FullName} fica para depois: {ex.Message}");
                Progress?.Invoke(--left);
                continue;
            }
            catch (Exception ex)
            {
                Log.Warn($"Não deu para ler o texto de {file.FullName}: {ex.Message}");
                text = ""; // imagem estragada: não tenta de novo até o arquivo mudar
            }
            lock (_lock)
                _entries[file.FullName] = new Entry(file.Length, file.LastWriteTimeUtc, text);
            dirty = true;
            read++;
            Progress?.Invoke(--left);
            if (left % SaveEvery == 0 && left > 0)
            {
                Save();
                dirty = false;
            }
        }
        if (dirty)
            Save();
        if (left > 0)
            Progress?.Invoke(0);
        if (read > 0)
            Log.Info($"Texto das capturas: {read} lidas");
    }

    private bool Fresh(FileInfo file)
    {
        try
        {
            return _entries.TryGetValue(file.FullName, out var entry) && entry.Size == file.Length && entry.Modified == file.LastWriteTimeUtc;
        }
        catch (IOException)
        {
            return false; // apagada agora mesmo
        }
    }

    private void Stop()
    {
        // Com a trava do Save: nenhuma gravação em andamento recria o arquivo depois de apagado.
        lock (_lock)
            _stopped = true;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_file) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllBytes(_file)) is { } saved)
            {
                foreach (var (path, entry) in saved)
                    if (entry?.Text is not null)
                        _entries[path] = entry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error($"Não consegui ler {_file}: o texto das capturas é lido de novo", ex);
        }
    }

    private void Save()
    {
        lock (_lock)
        {
            if (_stopped)
                return;
            try
            {
                SafeFile.WriteAllBytes(_file, JsonSerializer.SerializeToUtf8Bytes(_entries));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Não consegui gravar {_file}", ex);
            }
        }
    }

    /// <summary>O texto da imagem (de um GIF, o do 1º quadro), em pedaços quando ela é muito alta.</summary>
    private static async Task<string> ReadImageAsync(string path)
    {
        BitmapSource image;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            image = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        if (image.CanFreeze)
            image.Freeze();
        if (image.PixelHeight <= SliceHeight)
            return await TextRecognition.RecognizeAsync(image, language: Language);
        var text = new List<string>();
        for (var y = 0; y < image.PixelHeight; y += SliceHeight - 80) // o pedaço repete 80 px: nenhuma linha fica cortada nos dois
        {
            var part = new CroppedBitmap(image, new Int32Rect(0, y, image.PixelWidth, Math.Min(SliceHeight, image.PixelHeight - y)));
            part.Freeze();
            text.Add(await TextRecognition.RecognizeAsync(part, language: Language));
        }
        return string.Join(Environment.NewLine, text);
    }
}
