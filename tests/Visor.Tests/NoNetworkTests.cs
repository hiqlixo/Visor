using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Visor.Infrastructure;

namespace Visor.Tests;

/// <summary>
/// O Visor não usa a internet (pedido do Henrique, 23/12/2026). Lê o Visor.dll compilado: nenhum tipo de rede do .NET ou do
/// Windows, nenhuma DLL de rede e nenhum endereço http. Se este teste falhar, o caminho é tirar o que entrou, não mudar a lista.
/// </summary>
public class NoNetworkTests
{
    private static readonly string[] Namespaces = ["System.Net", "System.ServiceModel", "Windows.Web", "Windows.Networking", "Windows.Services", "Microsoft.Web"];

    private static readonly string[] Libraries =
        ["winhttp", "wininet", "urlmon", "ws2_32", "wsock32", "mswsock", "dnsapi", "iphlpapi", "netapi32", "httpapi", "webservices", "bits"];

    [Fact]
    public void TheAppHasNoNetworkCode()
    {
        using var file = File.OpenRead(typeof(AppInfo).Assembly.Location);
        using var image = new PEReader(file);
        var metadata = image.GetMetadataReader();

        var types = metadata.TypeReferences.Select(metadata.GetTypeReference)
            .Select(t => (Namespace: metadata.GetString(t.Namespace), Name: metadata.GetString(t.Name))).ToList();
        Assert.Contains(("System.IO", "File"), types); // está lendo mesmo o Visor.dll
        types.Remove(("System.Net", "WebUtility")); // só escapa o texto das tabelas copiadas em HTML
        Assert.DoesNotContain(types, t => Namespaces.Any(n => t.Namespace == n || t.Namespace.StartsWith(n + ".", StringComparison.Ordinal)));

        var libraries = Enumerable.Range(1, metadata.GetTableRowCount(TableIndex.ModuleRef))
            .Select(row => metadata.GetString(metadata.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name))
            .Select(name => Path.GetFileNameWithoutExtension(name).ToLowerInvariant()).ToList();
        Assert.Contains("user32", libraries);
        Assert.Empty(libraries.Intersect(Libraries));

        var addresses = new List<string>();
        for (var handle = MetadataTokens.UserStringHandle(1); !handle.IsNil; handle = metadata.GetNextHandle(handle))
        {
            // O XAML montado em texto leva o nome do esquema do WPF, que é só um identificador.
            var text = metadata.GetUserString(handle).Replace("http://schemas.microsoft.com/winfx/", "");
            if (text.Contains("http://", StringComparison.OrdinalIgnoreCase) || text.Contains("https://", StringComparison.OrdinalIgnoreCase))
                addresses.Add(text);
        }
        Assert.Empty(addresses);
    }

    [Fact]
    public void WhatTheOldUpdaterDownloadedIsRemoved()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Visor-testes", "atualizador-antigo");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Visor-2.13.0-instalador.exe"), "");
        Assert.True(OldUpdater.Remove(folder));
        Assert.False(Directory.Exists(folder));
        Assert.True(OldUpdater.Remove(folder)); // quem nunca teve a 2.12.0
    }
}
