using System.Net.Http;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Visor.Infrastructure;
using Visor.Output;
using Visor.Settings;
using Visor.Tray;

namespace Visor.Tests;

/// <summary>O aviso de versão nova. Nenhum teste usa a internet: a resposta do GitHub é de mentira.</summary>
[Collection(WindowTests.Name)]
public class UpdateCheckTests
{
    private static string Release(string tag, string asset = "Visor-instalador.exe", string state = "uploaded") =>
        $$"""{ "tag_name": "{{tag}}", "draft": false, "assets": [ { "name": "{{asset}}", "state": "{{state}}" } ] }""";

    private static UpdateCheck Create(AppState state, Func<Task<string>> fetch, string current = "2.8.0.0", Action? save = null) =>
        new(state, save ?? (() => { }), new Version(current), fetch);

    [Theory]
    [InlineData("v2.8.0", null)]      // a mesma: 2.8.0.0 (a do .exe) não pode parecer diferente de 2.8.0
    [InlineData("v2.7.9", null)]      // a instalada pelo publicar.ps1 fica à frente de Releases
    [InlineData("v2.8.1", "2.8.1")]
    [InlineData("v2.10.0", "2.10.0")] // número, não texto: 10 > 8
    [InlineData("3.0", "3.0.0")]
    [InlineData("teste", null)]
    public async Task OnlyANewerVersionIsOffered(string tag, string? expected)
    {
        var updates = Create(new AppState(), () => Task.FromResult(Release(tag)));
        Assert.True(await updates.CheckAsync());
        Assert.Equal(expected, updates.Available);
    }

    [Fact]
    public void AReleaseWithoutTheInstallerDoesNotCount()
    {
        Assert.Equal((new Version(2, 9, 0), null), UpdateCheck.ReadRelease(Release("v2.9.0")));
        Assert.Null(UpdateCheck.ReadRelease(Release("v2.9.0", asset: "notas.txt")));
        Assert.Null(UpdateCheck.ReadRelease(Release("v2.9.0", state: "starter")));
        Assert.Null(UpdateCheck.ReadRelease("""{ "message": "Not Found" }"""));
        Assert.Null(UpdateCheck.ReadRelease("[]"));
    }

    [Fact]
    public async Task EachVersionNotifiesOnceAndIsAskedOnceADay()
    {
        var state = new AppState();
        var saved = 0;
        var tag = "v2.9.0";
        var updates = Create(state, () => Task.FromResult(Release(tag)), save: () => saved++);
        Assert.True(updates.IsDue(DateTime.UtcNow));
        Assert.False(updates.ShouldNotify);

        await updates.CheckAsync();
        Assert.Equal(1, saved);
        Assert.True(updates.ShouldNotify);
        updates.MarkNotified();
        Assert.False(updates.ShouldNotify);
        Assert.Equal("2.9.0", updates.Available); // o item do menu continua

        var last = state.UpdateCheckedAt!.Value;
        Assert.False(updates.IsDue(last.AddHours(23)));
        Assert.True(updates.IsDue(last.AddHours(24)));
        Assert.True(updates.IsDue(last.AddDays(-3))); // relógio do PC adiantado e depois acertado

        tag = "v2.9.1";
        await updates.CheckAsync();
        Assert.True(updates.ShouldNotify);

        // Reaberto já na versão nova: não há mais o que avisar.
        Assert.Null(Create(state, () => Task.FromResult(""), current: "2.9.1.0").Available);
    }

    [Fact]
    public async Task WithoutInternetWhatWasKnownStays()
    {
        var state = new AppState { UpdateLatest = "2.9.0" };
        foreach (var fetch in new Func<Task<string>>[]
        {
            () => throw new HttpRequestException("sem internet"),
            () => throw new TaskCanceledException("demorou"),
            () => Task.FromResult("<html>página de login do Wi-Fi</html>"),
        })
        {
            var updates = Create(state, fetch);
            Assert.False(await updates.CheckAsync());
            Assert.Equal("2.9.0", updates.Available);
            Assert.True(updates.IsDue(DateTime.UtcNow)); // tenta de novo na próxima hora
        }
    }

    [Fact]
    public void TheOptionIsOnByDefaultAndCanBeTurnedOff()
    {
        Assert.True(AppSettings.Parse("{}", out _).NotifyUpdates);
        Assert.False(AppSettings.Parse("""{ "notifyUpdates": false }""", out _).NotifyUpdates);
        Assert.True(AppSettings.Parse("{}", out _).AutoUpdate);
        Assert.False(AppSettings.Parse("""{ "autoUpdate": false }""", out _).AutoUpdate);
    }

    [Fact]
    public void TheTrayMenuOffersTheDownloadOnlyWithANewVersion()
    {
        Sta.Run(() =>
        {
            var ran = new List<string>();
            var (menu, items) = TrayIcon.BuildMenu(ran.Add);
            var item = items["update"];
            Assert.False(item.Available);
            TrayIcon.SetUpdate(items, "2.9.0");
            Assert.True(item.Available);
            Assert.Equal("Atualizar para a 2.9.0", item.Text);
            item.PerformClick();
            Assert.Equal(["update"], ran);
            TrayIcon.SetUpdate(items, null);
            Assert.False(item.Available);
            menu.Dispose();
        });
    }

    [Fact]
    public void TheSideMenuOffersTheDownloadOnlyWithANewVersion()
    {
        Sta.Run(() =>
        {
            var folder = ViewerTests.FreshFolder("recentes-versao");
            var original = RecentWindow.UpdateVersion;
            try
            {
                foreach (var version in new[] { null, "2.9.0" })
                {
                    RecentWindow.UpdateVersion = version;
                    var window = RecentWindow.CreateForTest(folder);
                    Show(window);
                    try
                    {
                        var update = SettingsTests.FindAll<Button>(window).SingleOrDefault(b => b.Tag is "update");
                        Assert.Equal(version is not null, update is not null);
                        if (update is not null)
                        {
                            Assert.Contains("Atualizar para a 2.9.0", SettingsTests.FindAll<TextBlock>(update).Select(t => t.Text));
                            EditorWindowTests.SaveWindow(window, "recentes-versao-nova.png");
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally
            {
                RecentWindow.UpdateVersion = original;
            }
        });
    }

    [Fact]
    public void TheSettingsSearchNowAndThenOfferTheDownload()
    {
        Sta.Run(() =>
        {
            var answer = new TaskCompletionSource<string>();
            var updates = Create(new AppState(), () => answer.Task);
            var downloads = 0;
            var settings = new AppSettings();
            var window = SettingsWindow.CreateForTest(settings,
                new SettingsHost(_ => [], () => { }, true, _ => { }, _ => { }, updates, () => downloads++));
            Show(window);
            try
            {
                string[] Texts() => [.. SettingsTests.FindAll<TextBlock>(window).Select(t => t.Text)];
                Assert.Contains("Versão 2.8.0", Texts());
                var button = SettingsTests.FindAll<Button>(window).Single(b => b.Content is "Procurar agora");
                button.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.False(button.IsEnabled);
                Assert.Contains("Procurando…", Texts());
                Assert.Equal(0, downloads);

                answer.SetResult(Release("v2.9.0"));
                EditorWindowTests.Pump();
                Assert.True(button.IsEnabled);
                Assert.Equal("Atualizar", button.Content);
                Assert.Contains("A versão 2.9.0 está disponível.", Texts());
                button.BringIntoView();
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "configuracoes-versao-nova.png");

                button.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(1, downloads);

                // O andamento aparece na mesma linha, e o botão espera.
                updates.Activity = "Baixando a versão 2.9.0… 40%";
                Assert.Contains("Baixando a versão 2.9.0… 40%", Texts());
                Assert.False(button.IsEnabled);
                updates.Activity = null;
                Assert.True(button.IsEnabled);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void Show(System.Windows.Window window)
    {
        window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        EditorWindowTests.Pump();
    }
}
