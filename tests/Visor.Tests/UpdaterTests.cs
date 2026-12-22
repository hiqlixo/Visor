using System.Security.Cryptography;
using Visor.Infrastructure;

namespace Visor.Tests;

/// <summary>
/// Baixar e conferir o instalador da versão nova, sem internet e sem instalar nada. A atualização de verdade, com dois
/// instaladores, é o .github/workflows/atualizacao.yml.
/// </summary>
public class UpdaterTests
{
    private const string Url = "https://github.com/hiqlixo/visor/releases/download/v2.9.0/Visor-2.9.0-instalador.exe";
    private static readonly byte[] Content = [.. Enumerable.Range(0, 700_000).Select(i => (byte)(i * 7))];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();
    private static readonly UpdatePackage Package = new("2.9.0", Url, Content.Length, Hash);

    private static string Folder(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", $"atualizacao-{name}");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        return folder;
    }

    private static Updater Create(string folder, byte[] content) => new(folder, (_, _) => Task.FromResult<Stream>(new MemoryStream(content)));

    private static string Release(string url, string digest, string size = "700000") =>
        $$"""
        { "tag_name": "v2.9.0", "assets": [ { "name": "Visor-2.9.0-instalador.exe", "state": "uploaded",
          "size": {{size}}, "digest": {{digest}}, "browser_download_url": "{{url}}" } ] }
        """;

    [Fact]
    public void OnlyAnInstallerThatCanBeCheckedIsInstalledByItself()
    {
        Assert.Equal(Package, UpdateCheck.ReadRelease(Release(Url, $"\"sha256:{Hash}\""))!.Value.Package);
        foreach (var release in new[]
        {
            Release(Url, "null"),
            Release(Url, "\"sha256:abc\""),
            Release(Url, $"\"md5:{Hash}\""),
            Release(Url, $"\"sha256:{Hash}\"", size: "0"),
            Release(Url, $"\"sha256:{Hash}\"", size: "9000000000"),
            Release("https://github.com/outro/visor/releases/download/v2.9.0/Visor-2.9.0-instalador.exe", $"\"sha256:{Hash}\""),
            Release("http://github.com/hiqlixo/visor/releases/download/v2.9.0/Visor-2.9.0-instalador.exe", $"\"sha256:{Hash}\""),
        })
        {
            var read = UpdateCheck.ReadRelease(release)!.Value;
            Assert.Equal(new Version(2, 9, 0), read.Version); // avisa do mesmo jeito
            Assert.Null(read.Package);
        }
    }

    [Fact]
    public async Task ThePackageIsKeptUntilTheVersionIsInstalled()
    {
        var state = new AppState();
        UpdateCheck Create(string current) =>
            new(state, () => { }, new Version(current), () => Task.FromResult(Release(Url, $"\"sha256:{Hash}\"")));
        var updates = Create("2.8.0.0");
        await updates.CheckAsync();
        Assert.Equal(Package, updates.Package);
        Assert.Null(Create("2.9.0.0").Package);
        state.UpdateLatest = "3.0.0"; // o que se sabe do instalador é de outra versão
        Assert.Null(updates.Package);
    }

    [Fact]
    public async Task TheInstallerIsDownloadedOnceAndChecked()
    {
        var folder = Folder("baixa");
        var opened = 0;
        var gate = new TaskCompletionSource();
        var updater = new Updater(folder, async (url, _) =>
        {
            Assert.Equal(Url, url);
            opened++;
            await gate.Task;
            return new MemoryStream(Content);
        });
        var shown = new List<int>();
        updater.Progress += shown.Add;
        Assert.False(updater.IsReady(Package));

        // O automático e o clique da pessoa ao mesmo tempo: um download só.
        var both = new[] { updater.DownloadAsync(Package), updater.DownloadAsync(Package) };
        gate.SetResult();
        Assert.All(await Task.WhenAll(both), Assert.True);
        Assert.True(await updater.DownloadAsync(Package));
        Assert.Equal(1, opened);
        Assert.True(updater.IsReady(Package));
        Assert.Equal(Content, File.ReadAllBytes(updater.PathOf(Package)));
        Assert.Equal(100, shown[^1]);
        Assert.Equal(shown.Distinct().Order(), shown);
    }

    [Fact]
    public async Task WhatDoesNotMatchIsThrownAway()
    {
        var changed = (byte[])Content.Clone();
        changed[^1]++;
        foreach (var content in new[] { changed, Content[..^10], [.. Content, 1], [] })
        {
            var folder = Folder("errado");
            var updater = Create(folder, content);
            Assert.False(await updater.DownloadAsync(Package));
            Assert.False(updater.IsReady(Package));
            Assert.Empty(Directory.GetFiles(folder));
        }
        var offline = new Updater(Folder("sem-internet"), (_, _) => throw new System.Net.Http.HttpRequestException("sem internet"));
        Assert.False(await offline.DownloadAsync(Package));
    }

    [Fact]
    public async Task AnInstallerChangedAfterTheDownloadDoesNotRun()
    {
        var updater = Create(Folder("trocado"), Content);
        await updater.DownloadAsync(Package);
        var changed = (byte[])Content.Clone();
        changed[0]++;
        File.WriteAllBytes(updater.PathOf(Package), changed);
        Assert.True(updater.IsReady(Package)); // o tamanho é o mesmo: só o conteúdo denuncia
        Assert.Throws<InvalidDataException>(() => updater.Start(Package, ""));
        Assert.False(File.Exists(updater.PathOf(Package)));
    }

    [Fact]
    public async Task OnlyThePendingInstallerStaysOnDisk()
    {
        var folder = Folder("limpeza");
        var updater = Create(folder, Content);
        updater.Clean(null); // a pasta ainda não existe
        await updater.DownloadAsync(Package);
        File.WriteAllText(Path.Combine(folder, "Visor-2.8.0-instalador.exe"), "");
        File.WriteAllText(Path.Combine(folder, "Visor-2.9.1-instalador.exe.parcial"), "");
        File.WriteAllText(Path.Combine(folder, "instalador.log"), "");
        updater.Clean(Package);
        Assert.Equal(["Visor-2.9.0-instalador.exe", "instalador.log"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        updater.Clean(null);
        Assert.Equal(["instalador.log"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void TheInstallerRunsSilentlyAndAlwaysGetsTheTasks()
    {
        var updater = Create(Folder("argumentos"), Content);
        string[] Arguments(string tasks) => [.. updater.StartInfo("Visor.exe", tasks).ArgumentList];
        Assert.Contains("/VERYSILENT", Arguments(""));
        Assert.Contains("/REABRIR=1", Arguments(""));
        Assert.Contains("/TASKS=", Arguments("")); // vazio desmarca todas; sem o argumento, voltariam as da primeira vez
        Assert.Contains("/TASKS=menuiniciar,iniciar", Arguments("menuiniciar,iniciar"));
    }
}
