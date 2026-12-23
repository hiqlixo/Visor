namespace Visor.Infrastructure;

/// <summary>
/// O que a 2.12.0 deixou do atualizador, que só existiu nela: <c>dados\atualizacao</c>, com o instalador baixado
/// (~55 MB) e o registro dele. O Visor não usa mais a internet (CLAUDE.md, seção 41).
/// </summary>
internal static class OldUpdater
{
    public static string Folder { get; } = Path.Combine(AppPaths.DataDir, "atualizacao");

    /// <summary>Apaga a pasta; false se algo ainda está em uso (o instalador que acabou de abrir este Visor), e fica para a próxima.</summary>
    public static bool Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
                Log.Info($"Sobra do atualizador antigo apagada ({folder})");
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Não consegui apagar {folder}: {ex.Message}");
            return false;
        }
    }
}
