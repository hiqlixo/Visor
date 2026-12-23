using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Output;
using Visor.Recognition;
using Visor.Selection;
using Visor.Settings;
using Visor.Tray;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>2.10.0: copiar uma tabela pelo OCR e procurar nas capturas recentes.</summary>
[Collection(WindowTests.Name)]
public class TableAndSearchTests
{
    private static BitmapSource TableImage(string[][] rows, double[] columns)
    {
        int width = 640, height = 24 + rows.Length * 34;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            for (var r = 0; r < rows.Length; r++)
            {
                for (var c = 0; c < rows[r].Length; c++)
                    dc.DrawText(new FormattedText(rows[r][c], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Brushes.Black, 1),
                        new Point(columns[c], 12 + r * 34));
            }
        }
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    [Fact]
    public async Task OcrReadsATableWithItsColumns()
    {
        if (!TextRecognition.IsAvailable)
            return;
        BitmapSource? image = null;
        Sta.Run(() => image = TableImage([["City", "Hotel", "Price"], ["Lisbon", "Central Park", "120"], ["Madrid", "Royal Garden", "245"]], [20, 220, 460]));
        var table = await TextRecognition.RecognizeTableAsync(image!, OcrLanguage.English);
        Assert.Equal((3, 3), (table.Rows.Count, table.Columns));
        Assert.Equal(["Lisbon", "Central Park", "120"], table.Rows[1]);
        Assert.Equal(["Madrid", "Royal Garden", "245"], table.Rows[2]);
    }

    /// <summary>O OCR do Windows pula "€ 70", "€ 10" e "€ 5" sozinhos numa célula: ela é relida ao lado de uma palavra.</summary>
    [Fact]
    public async Task OcrReadsTheShortCellsItSkipped()
    {
        if (!TextRecognition.IsAvailable)
            return;
        string[][] rows = [["Item", "Per day", "Total"], ["Transport", "€ 70", "€ 350"], ["Museum", "€ 10", "€ 50"], ["Breakfast", "€ 5", "€ 25"], ["Souvenirs", "€ 60", "€ 300"], ["Hotel", "€ 80", "€ 400"]];
        BitmapSource? image = null;
        Sta.Run(() => image = TableImage(rows, [20, 220, 460]));
        var table = await TextRecognition.RecognizeTableAsync(image!, OcrLanguage.English);
        Assert.Equal((rows.Length, 3), (table.Rows.Count, table.Columns));
        for (var r = 1; r < rows.Length; r++)
            Assert.Equal(rows[r].Select(text => text.Replace(" ", "")), table.Rows[r].Select(text => text.Replace(" ", "")));
        Assert.Equal(0, table.Unread);
    }

    [Fact]
    public void TheEditorCopiesATable() => Sta.Run(() =>
    {
        var (read, setTable, setText) = (EditorWindow.ReadTable, ClipboardText.SetTable, EditorWindow.SetClipboardText);
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            OcrTable? copied = null;
            string? text = null;
            ClipboardText.SetTable = table => copied = table;
            EditorWindow.SetClipboardText = t => text = t;
            BitmapSource? part = null;
            EditorWindow.ReadTable = image =>
            {
                part = image;
                return Task.FromResult(new OcrTable([["a", "b"], ["c", "d"]]));
            };
            window.CopyTextFrom(new Rect(100, 50, 300, 200), table: true);
            PumpUntil(() => copied is not null && window.HintText.Text.Contains("2 linhas × 2 colunas"));
            Assert.Equal((300, 200), (part!.PixelWidth, part.PixelHeight));
            Assert.Null(text);

            // Sem colunas, vai como texto comum, e o aviso diz isso.
            EditorWindow.ReadTable = _ => Task.FromResult(new OcrTable([["uma linha"]]));
            window.CopyTextFrom(new Rect(100, 50, 300, 200), table: true);
            PumpUntil(() => text is not null && window.HintText.Text.Contains("Não achei colunas"));
            Assert.Equal("uma linha", text);

            EditorWindow.ReadTable = _ => throw new InvalidOperationException("sem idioma");
            window.CopyTextFrom(new Rect(100, 50, 300, 200), table: true);
            PumpUntil(() => window.HintText.Text.Contains("sem idioma"));
        }
        finally
        {
            (EditorWindow.ReadTable, ClipboardText.SetTable, EditorWindow.SetClipboardText) = (read, setTable, setText);
            window.CloseWithoutSaving();
        }
    });

    [Fact]
    public void TheTKeySwitchesBetweenTextAndTableOnlyInTheOcr() => Sta.Run(() =>
    {
        var bounds = new PixelRect(0, 0, 200, 100);
        var snapshot = ScreenSnapshot.FromPixels(bounds, new byte[200 * 100 * 4], [new MonitorInfo(bounds, bounds, true, 1.0)]);
        var text = SelectionSession.CreateDetached(snapshot, SelectionMode.Area, table: false);
        Assert.Contains("T: copiar como tabela", text.Hint);
        Assert.True(text.HandleKey(Key.T));
        Assert.Contains("Selecione a tabela", text.Hint);
        Assert.True(text.HandleKey(Key.T));
        Assert.Contains("Selecione o texto", text.Hint);
        Assert.False(SelectionSession.CreateDetached(snapshot, SelectionMode.Area).HandleKey(Key.T));

        Assert.Contains(MenuCommands.Tools, c => c.Command == "ocrTable" && c.Capture);
        Assert.True(Enum.TryParse<CaptureAction>("ocrTable", ignoreCase: true, out _));
        Assert.False(new AppSettings().Hotkeys.ContainsKey("ocrTable")); // sem atalho de fábrica
        Assert.False(new AppSettings().SearchCaptureText);
    });

    [Fact]
    public void TheSearchLooksAtNameDateAndText()
    {
        var when = new DateTime(2026, 12, 21, 14, 30, 0);
        bool Found(string query, string? text = null) => CaptureSearch.Matches(CaptureSearch.Terms(query), "Captura 2026-12-21 Chrome", when, text);
        Assert.True(Found("chrome"));
        Assert.True(Found("21/12"));
        Assert.True(Found("dezembro CHROME"));
        Assert.False(Found("orçamento"));
        Assert.True(Found("orcamento viagem", "Orçamento da\nVIAGEM a Lisboa"));
        Assert.True(Found("lisboa dezembro", "Viagem a Lisboa")); // uma no texto, outra na data
        Assert.False(Found("lisboa porto", "Viagem a Lisboa"));
        Assert.Empty(CaptureSearch.Terms("   "));

        Assert.Equal("Orçamento da viagem a Lisboa", CaptureSearch.Excerpt(["viagem"], "Orçamento da\r\n viagem a Lisboa"));
        Assert.Null(CaptureSearch.Excerpt(["porto"], "Viagem a Lisboa"));
        var excerpt = CaptureSearch.Excerpt(["agulha"], new string('a', 300) + " agulha " + new string('b', 300))!;
        Assert.True(excerpt.StartsWith('…') && excerpt.EndsWith('…') && excerpt.Contains("agulha"));
    }

    private static string Make(string folder, string name, DateTime when, int size = 40)
    {
        var path = Path.Combine(folder, name);
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        File.WriteAllBytes(path, CaptureOutput.EncodePng(image));
        File.SetLastWriteTime(path, when);
        return path;
    }

    [Fact]
    public void TheIndexReadsOnlyWhatChangedAndIsErasedWhenTurnedOff() => Sta.Run(() =>
    {
        var folder = FreshFolder("indice");
        var file = Path.Combine(FreshFolder("indice-dados"), "texto-capturas.json");
        var a = Make(folder, "a.png", DateTime.Now.AddHours(-2));
        var b = Make(folder, "b.png", DateTime.Now.AddHours(-1));
        File.WriteAllBytes(Path.Combine(folder, "gravação.mp4"), [1, 2, 3]);
        var read = CaptureTextIndex.Read;
        var seen = new List<string>();
        CaptureTextIndex.Read = path =>
        {
            seen.Add(Path.GetFileName(path));
            return Task.FromResult($"texto de {Path.GetFileName(path)}");
        };
        try
        {
            var index = new CaptureTextIndex(file);
            Assert.True(index.Update(folder).Wait(TimeSpan.FromSeconds(20)));
            Assert.Equal(["b.png", "a.png"], seen); // a mais nova primeiro; vídeo não
            Assert.Equal("texto de a.png", index.TextOf(new FileInfo(a)));

            // Aberto de novo, o que já foi lido não é lido outra vez.
            seen.Clear();
            index = new CaptureTextIndex(file);
            Assert.True(index.Update(folder).Wait(TimeSpan.FromSeconds(20)));
            Assert.Empty(seen);

            // Mudou (uma tarja, por exemplo): o texto antigo já não vale, e só ela é lida. Apagada: sai do arquivo.
            Make(folder, "a.png", DateTime.Now, size: 50);
            File.Delete(b);
            Assert.Null(index.TextOf(new FileInfo(a)));
            Assert.True(index.Update(folder).Wait(TimeSpan.FromSeconds(20)));
            Assert.Equal(["a.png"], seen);
            Assert.DoesNotContain("b.png", File.ReadAllText(file));

            CaptureTextIndex.Use(false, file, folder);
            Assert.False(File.Exists(file));
            Assert.Null(CaptureTextIndex.Current);
        }
        finally
        {
            CaptureTextIndex.Read = read;
        }
    });

    [Fact]
    public void TheRecentWindowSearchesTheWholeFolder() => Sta.Run(() =>
    {
        var folder = FreshFolder("busca");
        var file = Path.Combine(FreshFolder("busca-dados"), "texto-capturas.json");
        for (var i = 0; i < 65; i++)
            Make(folder, $"Captura {i:00}.png", DateTime.Today.AddDays(-1).AddMinutes(i));
        var old = Make(folder, "recibo antigo.png", DateTime.Today.AddDays(-40));
        var written = Make(folder, "Captura x.png", DateTime.Today.AddDays(-50));
        var (read, cleared) = (CaptureTextIndex.Read, RecentWindow.ClearedAt);
        CaptureTextIndex.Read = path => Task.FromResult(path == written ? "Passagem para Lisboa" : "");
        var window = RecentWindow.CreateForTest(folder);
        window.Left = window.Top = -20000;
        window.ShowActivated = window.ShowInTaskbar = false;
        window.Show();
        try
        {
            Assert.Equal(60, window.Files.Count);
            Assert.DoesNotContain(old, window.Files);

            window.Query = "recibo";
            Assert.Equal([old], window.Files);
            Assert.Contains("1 encontrada", window.Summary);

            // Também o que foi tirado da lista.
            RecentWindow.ClearedAt = DateTime.Now;
            window.Query = "recibo ";
            Assert.Equal([old], window.Files);

            // Pelo texto, só com a opção ligada; desligada, o vazio diz onde ligar.
            window.Query = "lisboa";
            Assert.Empty(window.Files);
            Assert.Contains("Procurar pelo texto das capturas", window.EmptyText);
            CaptureTextIndex.Use(true, file, folder);
            PumpUntil(() => window.Files.Count == 1);
            Assert.Equal([written], window.Files);
            EditorWindowTests.SaveWindow(window, "recentes-busca.png");

            window.Query = "";
            Assert.Empty(window.Files); // a lista continua limpa
            RecentWindow.ClearedAt = null;
            window.Refresh();
            Assert.Equal(60, window.Files.Count);
        }
        finally
        {
            CaptureTextIndex.Use(false, file, folder);
            (CaptureTextIndex.Read, RecentWindow.ClearedAt) = (read, cleared);
            window.Close();
        }
    });
}
