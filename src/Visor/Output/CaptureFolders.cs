using System.Globalization;
using System.Text.RegularExpressions;
using Visor.Editor;
using Visor.Preview;

namespace Visor.Output;

/// <summary>
/// As pastas de cada mês dentro da pasta das capturas ("Capturas\2026-12"; ano antes do mês, para o Explorer pôr
/// em ordem). Quem grava pergunta <see cref="For"/>; quem lista (capturas recentes, "Editar a última captura") lê a
/// raiz e as pastas dos meses, com a opção ligada ou não: ligar ou desligar nunca esconde o que já foi capturado.
/// As outras subpastas (Quadros, Convertidas, as que a pessoa criou) ficam de fora.
/// </summary>
internal static partial class CaptureFolders
{
    /// <summary>Uma pasta por mês (das configurações, posto pelo App).</summary>
    public static bool Monthly { get; set; }

    [GeneratedRegex("^[0-9]{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex Month();

    /// <summary>Onde fica uma captura feita em <paramref name="when"/>. Não cria a pasta: isso é de quem grava.</summary>
    public static string For(string root, DateTime when, bool monthly) =>
        monthly ? Path.Combine(root, when.ToString("yyyy-MM", CultureInfo.InvariantCulture)) : root;

    /// <summary>Onde uma captura de agora é gravada, pela opção atual.</summary>
    public static string Current(string root) => For(root, DateTime.Now, Monthly);

    /// <summary>Onde o "Salvar como" de uma captura sem arquivo começa: a pasta do mês, se ela já existe.</summary>
    public static string ForDialog(string root) => Current(root) is var folder && Directory.Exists(folder) ? folder : root;

    /// <summary>Os arquivos da raiz e das pastas dos meses, sem ordem; vazio se a raiz não existe.</summary>
    public static IEnumerable<FileInfo> Files(string root)
    {
        var directory = new DirectoryInfo(root);
        if (!directory.Exists)
            return [];
        return directory.EnumerateFiles()
            .Concat(directory.EnumerateDirectories().Where(d => Month().IsMatch(d.Name)).SelectMany(d => d.EnumerateFiles()));
    }

    /// <summary>
    /// Uma mudança em <paramref name="path"/> pode mudar o que <see cref="Files"/> lista: uma imagem ou um vídeo na
    /// raiz ou num mês, ou a própria pasta de um mês (apagada, trazida de volta). O quadro branco, que grava em
    /// Quadros a cada segundo de edição, não conta.
    /// </summary>
    public static bool Affects(string root, string path)
    {
        var parts = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
        return parts.Length switch
        {
            1 => Month().IsMatch(parts[0]) || IsMedia(path),
            2 => Month().IsMatch(parts[0]) && IsMedia(path),
            _ => false,
        };
    }

    private static bool IsMedia(string path) => ImageFiles.IsImage(path) || VideoFiles.IsVideo(path);
}
