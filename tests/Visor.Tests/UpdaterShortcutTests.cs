using Visor.Infrastructure;

namespace Visor.Tests;

/// <summary>A atualização não traz de volta um atalho que a pessoa tirou, nem mexe no de outra cópia do Visor.</summary>
public class UpdaterShortcutTests
{
    [Fact]
    public void OnlyTheShortcutsThatOpenThisCopyAreKept()
    {
        Sta.Run(() =>
        {
            var folder = ViewerTests.FreshFolder("atualizacao-atalhos");
            string Link(string name) => Path.Combine(folder, $"{name}.lnk");
            var exe = Path.Combine(folder, "Visor.exe");
            var other = Path.Combine(folder, "outra", "Visor.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.WriteAllText(exe, "");
            File.WriteAllText(other, "");
            string Tasks() => Updater.TasksFor(exe, Link("menu"), Link("area"), Link("iniciar"), Link("enviar"));

            Assert.Equal("", Tasks());
            Autostart.CreateShortcut(Link("menu"), exe, "", "");
            Autostart.CreateShortcut(Link("area"), other, "", "");
            Autostart.CreateShortcut(Link("enviar"), exe, "batch", "");
            Assert.Equal("menuiniciar,enviarpara", Tasks());
            Autostart.CreateShortcut(Link("iniciar"), exe, "", "");
            File.Delete(Link("enviar"));
            Assert.Equal("menuiniciar,iniciar", Tasks());
        });
    }
}
