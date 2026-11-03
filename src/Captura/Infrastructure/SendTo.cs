namespace Captura.Infrastructure;

/// <summary>
/// "Enviar para > Visor (converter ou PDF)" no clique direito do Explorer (em "Mostrar mais
/// opções" no Windows 11): manda todos os arquivos selecionados de uma vez para a janela de lote.
/// É um atalho na pasta SendTo do usuário, criado uma vez pela cópia instalada.
/// </summary>
internal static class SendTo
{
    private const string Name = AppInfo.Name + " (converter ou PDF).lnk";
    private const string OldName = AppInfo.OldName + " (converter ou PDF).lnk";

    public static void Ensure(string exe, AppState state)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        var path = Path.Combine(folder, Name);
        try
        {
            // O atalho do tempo em que o app se chamava Captura vira o do nome novo.
            var old = Path.Combine(folder, OldName);
            if (File.Exists(old))
            {
                File.Delete(old);
                state.SendToCreated = false;
            }
            if (state.SendToCreated)
                return;
            if (!File.Exists(path))
                Autostart.CreateShortcut(path, exe, "batch", $"Converter imagens ou juntar em PDF no {AppInfo.Name}");
            state.SendToCreated = true;
            state.Save();
            Log.Info($"Atalho do \"Enviar para\" criado ({path})");
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao criar o atalho do \"Enviar para\"", ex);
        }
    }

    /// <summary>Desinstalação: apaga o atalho do "Enviar para" (e o do nome antigo) que abre <paramref name="exe"/>.</summary>
    public static void Remove(string exe)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        Autostart.DeleteIfFor(Path.Combine(folder, Name), exe);
        Autostart.DeleteIfFor(Path.Combine(folder, OldName), exe);
    }
}
