using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Captura.Editor;
using Captura.Output;
using static Captura.Tests.ViewerTests;

namespace Captura.Tests;

/// <summary>A janela das capturas recentes (clique esquerdo na bandeja), numa pasta de mentira e fora da tela.</summary>
[Collection(WindowTests.Name)]
public class RecentWindowTests
{
    [Fact]
    public void ShowsTheNewestCapturesByDayAndFollowsTheFolder()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("recentes");
            string Make(string name, DateTime when, Color color, int width = 320, int height = 200)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllBytes(path, CaptureOutput.EncodePng(Solid(width, height, color)));
                File.SetLastWriteTime(path, when);
                return path;
            }
            var morning = Make("Captura a.png", DateTime.Today.AddHours(9), Colors.SteelBlue);
            var afternoon = Make("Captura b.png", DateTime.Today.AddHours(15), Colors.Coral, 200, 320);
            var yesterday = Make("Captura c.png", DateTime.Today.AddDays(-1).AddHours(10), Colors.SeaGreen);
            var older = Make("Captura d.png", DateTime.Today.AddDays(-3).AddHours(18), Colors.Goldenrod);
            File.WriteAllText(Path.Combine(folder, "notas.txt"), "não é imagem");

            var opened = new List<string>();
            var recycled = new List<string>();
            var originalOpen = RecentWindow.OpenInEditor;
            var originalRecycle = EditorWindow.Recycle;
            RecentWindow.OpenInEditor = opened.Add;
            EditorWindow.Recycle = path =>
            {
                recycled.Add(path);
                File.Delete(path);
            };
            var window = RecentWindow.CreateForTest(folder);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                WaitFor(() => window.ThumbnailsReady);
                Assert.Equal([afternoon, morning, yesterday, older], window.Files); // a mais nova primeiro; o .txt fica de fora
                var olderTitle = DateTime.Today.AddDays(-3).ToString("dddd, d 'de' MMMM", CultureInfo.GetCultureInfo("pt-BR"));
                if (DateTime.Today.AddDays(-3).Year != DateTime.Today.Year)
                    olderTitle = DateTime.Today.AddDays(-3).ToString("d 'de' MMMM 'de' yyyy", CultureInfo.GetCultureInfo("pt-BR"));
                Assert.Equal(["Hoje", "Ontem", olderTitle], window.DayTitles);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "recentes.png");

                window.OpenFile(morning);
                Assert.Equal([morning], opened);

                window.Recycle(yesterday, confirm: false);
                Assert.Equal([yesterday], recycled);
                Assert.Equal([afternoon, morning, older], window.Files);
                Assert.Contains("Lixeira", window.Note);

                // Uma captura nova na pasta aparece sozinha.
                var fresh = Make("Captura e.png", DateTime.Today.AddHours(23), Colors.MediumPurple);
                WaitFor(() => window.Files.Count == 4 && window.Files[0] == fresh && window.ThumbnailsReady);
            }
            finally
            {
                RecentWindow.OpenInEditor = originalOpen;
                EditorWindow.Recycle = originalRecycle;
                window.Close();
            }
        });
    }

    [Fact]
    public void ClearingTheListKeepsTheFilesAndRecyclingTakesOnlyTheListed()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("recentes-limpar");
            // Sem horário: fica o da gravação (agora), como numa captura de verdade.
            string Make(string name, DateTime? when = null)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllBytes(path, CaptureOutput.EncodePng(Solid(120, 80, Colors.SteelBlue)));
                if (when is { } time)
                    File.SetLastWriteTime(path, time);
                return path;
            }
            string[] old = [Make("a.png", DateTime.Now.AddMinutes(-30)), Make("b.png", DateTime.Now.AddMinutes(-20)), Make("c.png", DateTime.Now.AddMinutes(-10))];

            var originalCleared = RecentWindow.ClearedAt;
            var originalChanged = RecentWindow.ClearedAtChanged;
            var originalRecycle = EditorWindow.Recycle;
            var saved = new List<DateTime?>();
            var recycled = new List<string>();
            RecentWindow.ClearedAt = null;
            RecentWindow.ClearedAtChanged = saved.Add;
            EditorWindow.Recycle = path =>
            {
                recycled.Add(path);
                File.Delete(path);
            };
            var window = RecentWindow.CreateForTest(folder);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                WaitFor(() => window.ThumbnailsReady);
                Assert.Equal(3, window.Files.Count);

                // Limpar a lista não apaga nada: só as gravadas depois aparecem.
                window.ClearList();
                Assert.Empty(window.Files);
                Assert.All(old, file => Assert.True(File.Exists(file)));
                Assert.NotNull(Assert.Single(saved));
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "recentes-limpa.png");
                var fresh = Make("d.png");
                WaitFor(() => window.Files.Count == 1 && window.Files[0] == fresh);

                // "Mostrar todas de novo" traz as antigas; "Lixeira" leva só as da lista.
                window.ShowAll();
                Assert.Equal(4, window.Files.Count);
                Assert.Null(saved[^1]);
                window.ClearList();
                Assert.Empty(window.Files);
                var newest = Make("e.png");
                WaitFor(() => window.Files.Count == 1 && window.Files[0] == newest);
                window.RecycleAll(confirm: false);
                Assert.Equal([newest], recycled);
                Assert.Empty(window.Files);
                Assert.All(old, file => Assert.True(File.Exists(file)));
            }
            finally
            {
                RecentWindow.ClearedAt = originalCleared;
                RecentWindow.ClearedAtChanged = originalChanged;
                EditorWindow.Recycle = originalRecycle;
                window.Close();
            }
        });
    }

    [Fact]
    public void AnEmptyOrMissingFolderShowsHowToCapture()
    {
        Sta.Run(() =>
        {
            var window = RecentWindow.CreateForTest(Path.Combine(FreshFolder("recentes-vazia"), "não existe"));
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                EditorWindowTests.Pump();
                Assert.Empty(window.Files);
                Assert.Empty(window.DayTitles);
                Assert.True(window.ThumbnailsReady);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void WaitFor(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > 8000)
                throw new TimeoutException("A janela das recentes não se atualizou a tempo");
            EditorWindowTests.Pump();
            Thread.Sleep(20);
        }
    }
}
