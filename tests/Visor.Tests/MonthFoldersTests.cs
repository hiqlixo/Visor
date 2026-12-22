using System.Windows;
using System.Windows.Media;
using Visor.Editor;
using Visor.Output;
using Visor.Settings;
using static Visor.Tests.RecentWindowTests;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>As capturas numa pasta por mês ("Capturas\2026-12"): onde gravam e quem as encontra depois.</summary>
[Collection(WindowTests.Name)]
public class MonthFoldersTests
{
    [Fact]
    public void EachMonthHasItsFolderAndTheOptionIsOnByDefault()
    {
        Assert.Equal(Path.Combine("Capturas", "2026-12"), CaptureFolders.For("Capturas", new DateTime(2026, 12, 31, 23, 59, 59), monthly: true));
        Assert.Equal(Path.Combine("Capturas", "2027-01"), CaptureFolders.For("Capturas", new DateTime(2027, 1, 1), monthly: true));
        Assert.Equal("Capturas", CaptureFolders.For("Capturas", new DateTime(2026, 12, 21), monthly: false));

        // O settings.json de uma versão anterior, sem a opção: liga e regrava. Desligada, continua desligada.
        Assert.True(AppSettings.Parse("{}", out var rewrite).MonthFolders);
        Assert.True(rewrite);
        Assert.False(AppSettings.Parse("""{ "monthFolders": false }""", out _).MonthFolders);
    }

    [Fact]
    public void TheListReadsTheRootAndTheMonthsButNotTheOtherFolders()
    {
        var root = FreshFolder("meses-lista");
        string Make(string relative, int minutesAgo)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-minutesAgo));
            return path;
        }
        var loose = Make("solta.png", 30);
        var november = Make(Path.Combine("2026-11", "a.png"), 20);
        var december = Make(Path.Combine("2026-12", "b.png"), 10);
        Make(Path.Combine("Convertidas", "c.png"), 1);
        Make(Path.Combine("2026-13", "d.png"), 1);
        Make(Path.Combine("2026-12", "viagem", "e.png"), 1);

        Assert.Equal(new[] { loose, november, december }.Order(), CaptureFolders.Files(root).Select(f => f.FullName).Order());
        Assert.Equal(december, CaptureOutput.Latest(root)); // "Editar a última captura"
        File.SetLastWriteTimeUtc(loose, DateTime.UtcNow);
        Assert.Equal(loose, CaptureOutput.Latest(root));
        Assert.Empty(CaptureFolders.Files(Path.Combine(root, "não existe")));
    }

    [Theory]
    [InlineData(true, "a.png")]
    [InlineData(true, "2026-12")]
    [InlineData(true, "2026-12", "a.png")]
    [InlineData(true, "2026-12", "a.mp4")]
    [InlineData(false, "2026-12", "~a.gif.parcial")]
    [InlineData(false, "Quadros")]
    [InlineData(false, "Quadros", "Quadro 1.quadro")]
    [InlineData(false, "Convertidas", "a.png")]
    [InlineData(false, "2026-12", "viagem", "a.png")]
    public void OnlyWhatTheListShowsMakesItRefresh(bool affects, params string[] parts)
    {
        var root = Path.Combine(Path.GetTempPath(), "Capturas");
        Assert.Equal(affects, CaptureFolders.Affects(root, Path.Combine([root, .. parts])));
    }

    [Fact]
    public void RecentCapturesFollowTheMonthFolderEvenWhenItIsNew()
    {
        Sta.Run(() =>
        {
            var root = FreshFolder("meses-recentes");
            var png = CaptureOutput.EncodePng(Solid(120, 80, Colors.SteelBlue));
            var loose = Path.Combine(root, "solta.png");
            File.WriteAllBytes(loose, png);
            File.SetLastWriteTime(loose, DateTime.Now.AddMinutes(-10));
            var window = RecentWindow.CreateForTest(root);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                WaitFor(() => window.ThumbnailsReady);
                Assert.Equal([loose], window.Files);

                // A primeira captura do mês cria a pasta com a janela já aberta.
                var month = CaptureFolders.For(root, DateTime.Now, monthly: true);
                var fresh = CaptureOutput.SaveFile(Solid(120, 80, Colors.Coral), month);
                Assert.Equal(month, Path.GetDirectoryName(fresh));
                WaitFor(() => window.Files.Count == 2 && window.Files[0] == fresh && window.ThumbnailsReady);

                // A pasta do mês inteira apagada no Explorer sai da lista.
                Directory.Delete(month, recursive: true);
                WaitFor(() => window.Files.Count == 1 && window.Files[0] == loose);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheEditorSavesANewCaptureInTheMonthFolderAndStillSeesItAsACapture()
    {
        Sta.Run(() =>
        {
            var root = FreshFolder("meses-editor");
            var (savedFolder, savedMonthly) = (EditorWindow.SaveFolder, CaptureFolders.Monthly);
            EditorWindow.SaveFolder = root;
            CaptureFolders.Monthly = true;
            var window = EditorWindow.Create(EditorWindowTests.SampleImage(), null);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                Assert.Equal(root, CaptureFolders.ForDialog(root)); // a pasta do mês ainda não existe
                window.HandleKeyPress(System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.Control);
                EditorWindowTests.Pump();
                var path = window.Document.Path!;
                Assert.Matches("^[0-9]{4}-[0-9]{2}$", Path.GetRelativePath(root, Path.GetDirectoryName(path)!));
                Assert.True(File.Exists(path));
                Assert.True(window.IsCapture); // Ctrl+S de novo não pergunta se pode substituir
                Assert.Equal(Path.GetDirectoryName(path), CaptureFolders.ForDialog(root));
            }
            finally
            {
                window.CloseWithoutSaving();
                (EditorWindow.SaveFolder, CaptureFolders.Monthly) = (savedFolder, savedMonthly);
            }
        });
    }
}
