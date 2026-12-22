using Visor.Infrastructure;

namespace Visor.Output;

/// <summary>
/// Os arquivos temporários do arrastar e das gravações com "Salvar cada captura em arquivo" desligado
/// (<c>%TEMP%\Visor</c>). O app apaga os antigos ao abrir: o Windows não limpa essa pasta sozinho, e ali ficavam
/// capturas que a pessoa escolheu não guardar.
/// </summary>
internal static class TempCaptures
{
    /// <summary>Quanto um arquivo fica: dá tempo de um programa que recebeu o arquivo (um envio, um rascunho) terminar.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(2);

    public static string Folder => Path.Combine(Path.GetTempPath(), AppInfo.Name);

    /// <summary>Apaga os arquivos de <paramref name="folder"/> (sem as subpastas) mais velhos que <see cref="Keep"/>; devolve quantos.</summary>
    public static int Clean(string folder, DateTime nowUtc)
    {
        var removed = 0;
        try
        {
            if (!Directory.Exists(folder))
                return 0;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                try
                {
                    if (nowUtc - file.LastWriteTimeUtc < Keep)
                        continue;
                    file.Delete();
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Aberto em outro programa: sai na próxima vez.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Não deu para limpar {folder}: {ex.Message}");
        }
        if (removed > 0)
            Log.Info($"{removed} arquivos temporários antigos apagados de {folder}");
        return removed;
    }
}
