using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace Visor.Infrastructure;

/// <summary>O instalador de uma versão em Releases: de onde baixar e como conferir que chegou inteiro.</summary>
/// <param name="Sha256">Em hexadecimal, como o GitHub calculou quando o arquivo subiu.</param>
internal sealed record UpdatePackage(string Version, string Url, long Size, string Sha256);

/// <summary>
/// Baixa o instalador de uma versão nova, confere e roda em silêncio. O instalador é o mesmo que a pessoa baixaria: ele
/// pede para o Visor aberto fechar, troca os arquivos e abre o Visor de novo. Quando baixar e instalar fica no App.
/// O instalador não tem assinatura de código; o que se confere é o endereço (só Releases deste repositório, por HTTPS)
/// e o SHA-256 publicado pelo GitHub.
/// </summary>
/// <param name="folder">Onde o instalador fica até ser usado.</param>
/// <param name="open">Abre o endereço para ler; os testes trocam.</param>
internal sealed class Updater(string folder, Func<string, CancellationToken, Task<Stream>> open)
{
    private const string Partial = ".parcial";

    /// <summary>Sem um byte novo por este tempo, a conexão morreu.</summary>
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(60);

    private static readonly Lazy<HttpClient> Client = new(() =>
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // o limite é por leitura (Stalled)
        client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name);
        return client;
    });

    private Task<bool>? _download;

    public Updater(string folder)
        : this(folder, OpenAsync)
    {
    }

    /// <summary>De 0 a 100, durante o download; chega na thread de quem chamou o <see cref="DownloadAsync"/>.</summary>
    public event Action<int>? Progress;

    public string PathOf(UpdatePackage package) => Path.Combine(folder, $"{AppInfo.Name}-{package.Version}-instalador.exe");

    /// <summary>O instalador está no disco, inteiro no tamanho (o conteúdo é conferido ao rodar).</summary>
    public bool IsReady(UpdatePackage package) => new FileInfo(PathOf(package)) is { Exists: true } file && file.Length == package.Size;

    /// <summary>Baixa, se ainda não baixou; um pedido no meio de outro espera o mesmo download. False = não deu.</summary>
    public Task<bool> DownloadAsync(UpdatePackage package)
    {
        if (IsReady(package))
            return Task.FromResult(true);
        if (_download is not { IsCompleted: false })
            _download = DownloadCoreAsync(package);
        return _download;
    }

    private async Task<bool> DownloadCoreAsync(UpdatePackage package)
    {
        var partial = PathOf(package) + Partial;
        try
        {
            Directory.CreateDirectory(folder);
            Log.Info($"Baixando a versão {package.Version} ({package.Size / 1024 / 1024} MB)");
            using var stalled = new CancellationTokenSource(Stalled);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var source = await open(package.Url, stalled.Token))
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[256 * 1024];
                var shown = -1;
                while (true)
                {
                    stalled.CancelAfter(Stalled);
                    var read = await source.ReadAsync(buffer, stalled.Token);
                    if (read == 0)
                        break;
                    total += read;
                    if (total > package.Size)
                        throw new InvalidDataException("veio maior que o publicado");
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), stalled.Token);
                    var percent = (int)(total * 100 / package.Size);
                    if (percent != shown)
                        Progress?.Invoke(shown = percent);
                }
            }
            if (total != package.Size || !Matches(hash.GetHashAndReset(), package))
                throw new InvalidDataException("não confere com o publicado");
            File.Move(partial, PathOf(package), overwrite: true);
            Log.Info($"Versão {package.Version} baixada e conferida");
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn($"Não consegui baixar a versão {package.Version}: {ex.Message}");
            Delete(partial);
            return false;
        }
    }

    /// <summary>
    /// Roda o instalador em silêncio. O arquivo é conferido de novo e fica travado até o instalador abrir: entre o
    /// download e agora, alguém poderia ter trocado.
    /// </summary>
    /// <exception cref="InvalidDataException">Não é o arquivo publicado (já foi apagado).</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">O Windows ou o antivírus não deixou rodar.</exception>
    public Process Start(UpdatePackage package, string tasks)
    {
        var path = PathOf(package);
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (Matches(SHA256.HashData(file), package))
                return Process.Start(StartInfo(path, tasks)) ?? throw new InvalidOperationException("O instalador não abriu");
        }
        Delete(path);
        throw new InvalidDataException("O instalador baixado não confere com o publicado");
    }

    /// <summary>
    /// /REABRIR=1 é do instalador.iss: abre o Visor no fim, mesmo se a instalação falhar. As tarefas vão sempre: sem elas o
    /// instalador repetiria as escolhas da primeira instalação e traria de volta um atalho que a pessoa tirou depois.
    /// </summary>
    internal ProcessStartInfo StartInfo(string path, string tasks) => new(path)
    {
        UseShellExecute = false,
        WorkingDirectory = folder,
        ArgumentList =
        {
            "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/REABRIR=1",
            $"/TASKS={tasks}", $"/LOG={Path.Combine(folder, "instalador.log")}",
        },
    };

    /// <summary>As tarefas do instalador.iss que deixam os atalhos como estão agora ("menuiniciar,iniciar").</summary>
    public static string CurrentTasks(string exe)
    {
        static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        return TasksFor(exe,
            Path.Combine(Folder(Environment.SpecialFolder.Programs), $"{AppInfo.Name}.lnk"),
            Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), $"{AppInfo.Name}.lnk"),
            Path.Combine(Folder(Environment.SpecialFolder.Startup), $"{AppInfo.Name}.lnk"),
            SendTo.ShortcutPath);
    }

    internal static string TasksFor(string exe, string startMenu, string desktop, string startup, string sendTo)
    {
        (string Task, string Shortcut)[] all =
            [("menuiniciar", startMenu), ("areadetrabalho", desktop), ("iniciar", startup), ("enviarpara", sendTo)];
        return string.Join(',', all.Where(t => Opens(t.Shortcut)).Select(t => t.Task));

        bool Opens(string shortcut)
        {
            try
            {
                return string.Equals(Autostart.ShortcutTarget(shortcut), exe, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error($"Não consegui ler o atalho {shortcut}", ex);
                return false;
            }
        }
    }

    /// <summary>Apaga os instaladores que não servem mais (todos, menos o de <paramref name="pending"/>).</summary>
    public void Clean(UpdatePackage? pending)
    {
        if (!Directory.Exists(folder) || _download is { IsCompleted: false })
            return;
        var keep = pending is null ? null : PathOf(pending);
        try
        {
            foreach (var file in Directory.GetFiles(folder))
            {
                if ((file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(Partial, StringComparison.OrdinalIgnoreCase))
                    && !string.Equals(file, keep, StringComparison.OrdinalIgnoreCase))
                    Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Não consegui limpar {folder}: {ex.Message}");
        }
    }

    private static bool Matches(byte[] hash, UpdatePackage package) =>
        string.Equals(Convert.ToHexString(hash), package.Sha256, StringComparison.OrdinalIgnoreCase);

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Não consegui apagar {path}: {ex.Message}"); // o instalador ainda saindo: fica para a próxima
        }
    }

    private static async Task<Stream> OpenAsync(string url, CancellationToken stop)
    {
        var response = await Client.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        try
        {
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStreamAsync(stop);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}
