namespace Captura.Tests;

/// <summary>
/// Os testes que abrem janelas de verdade (fora da tela) rodam um de cada vez. Ao carregar, o editor
/// pega o foco do teclado; com dois abertos ao mesmo tempo, um tirava o foco da caixa de texto do
/// outro, que então se confirmava sozinha (falha de vez em quando, conforme a ordem das threads).
/// Os testes só de contas continuam em paralelo.
/// </summary>
[CollectionDefinition(Name)]
public sealed class WindowTests
{
    public const string Name = "Janelas";
}
