using Captura.Infrastructure;

namespace Captura.Tests;

/// <summary>A desinstalação (Captura.exe uninstall) só apaga o que aponta para a própria cópia.</summary>
public class UninstallTests
{
    [Fact]
    public void OnlyTheShortcutsOfThisCopyAreRemoved()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Captura-testes", "atalhos");
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
            var mine = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            var other = Path.Combine(Environment.SystemDirectory, "calc.exe");
            var ours = Path.Combine(folder, "desta cópia.lnk");
            var theirs = Path.Combine(folder, "de outra cópia.lnk");
            Autostart.CreateShortcut(ours, mine, "", "teste");
            Autostart.CreateShortcut(theirs, other, "", "teste");
            Assert.Equal(mine, Autostart.ShortcutTarget(ours), ignoreCase: true);

            Autostart.DeleteIfFor(ours, mine);
            Autostart.DeleteIfFor(theirs, mine);
            Assert.False(File.Exists(ours));
            Assert.True(File.Exists(theirs)); // o atalho de outra cópia fica
            Assert.Null(Autostart.ShortcutTarget(ours));
            Autostart.DeleteIfFor(ours, mine); // já apagado: não reclama
        });
    }
}
