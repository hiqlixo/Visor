namespace Visor.Infrastructure;

/// <summary>
/// "Enviar para > Visor (converter ou PDF)" no clique direito do Explorer (em "Mostrar mais
/// opções" no Windows 11): manda todos os arquivos selecionados de uma vez para a janela de lote.
/// É um atalho na pasta SendTo do usuário, criado pelo instalador (tarefa "Enviar para") e pelo
/// tools\publicar.ps1. Até a 1.9.3 o próprio app criava o atalho ao abrir pela primeira vez; um
/// programa que se põe sozinho nos menus do Explorer é um dos padrões que os antivírus vigiam.
/// Aqui fica só a limpeza da desinstalação.
/// </summary>
internal static class SendTo
{
    private const string Name = AppInfo.Name + " (converter ou PDF).lnk";
    private const string OldName = AppInfo.OldName + " (converter ou PDF).lnk";

    public static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), Name);

    /// <summary>Desinstalação: apaga o atalho do "Enviar para" (e o do nome antigo) que abre <paramref name="exe"/>.</summary>
    public static void Remove(string exe)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        Autostart.DeleteIfFor(ShortcutPath, exe);
        Autostart.DeleteIfFor(Path.Combine(folder, OldName), exe);
    }
}
