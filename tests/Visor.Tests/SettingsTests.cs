using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Editor;
using Visor.Settings;
using Visor.Tray;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>Janela de configurações, menu da bandeja e a prévia dos ajustes de imagem.</summary>
[Collection(WindowTests.Name)]
public class SettingsTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Visor-testes");

    [Fact]
    public void HotkeyTextsFollowTheSettingsFormat()
    {
        Assert.Equal("Ctrl+Shift+2", HotkeyBox.Format(Key.D2, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal("Alt+F9", HotkeyBox.Format(Key.F9, ModifierKeys.Alt));
        Assert.Equal("F8", HotkeyBox.Format(Key.F8, ModifierKeys.None));
        Assert.Equal("PrintScreen", HotkeyBox.Format(Key.Snapshot, ModifierKeys.None));
        Assert.Equal("Ctrl+Win+S", HotkeyBox.Format(Key.S, ModifierKeys.Control | ModifierKeys.Windows));
        Assert.Null(HotkeyBox.Format(Key.A, ModifierKeys.None));      // letra sozinha roubaria a digitação
        Assert.Null(HotkeyBox.Format(Key.D5, ModifierKeys.None));
        // Só com Shift também é digitação (maiúscula, "@" no ABNT2), e Shift+Tab volta de campo em todo programa.
        Assert.Null(HotkeyBox.Format(Key.A, ModifierKeys.Shift));
        Assert.Null(HotkeyBox.Format(Key.D2, ModifierKeys.Shift));
        Assert.Null(HotkeyBox.Format(Key.Tab, ModifierKeys.Shift));
        Assert.Null(HotkeyBox.Format(Key.Space, ModifierKeys.Alt));   // menu da janela
        Assert.Equal("Shift+F5", HotkeyBox.Format(Key.F5, ModifierKeys.Shift));
        // AltGr é Ctrl+Alt no ABNT2: Ctrl+Alt+Q tiraria a "/" do teclado; com Shift, não.
        Assert.True(SettingsWindow.TypesWithAltGr("Ctrl+Alt+Q"));
        Assert.True(SettingsWindow.TypesWithAltGr("Ctrl+Alt+2"));
        Assert.False(SettingsWindow.TypesWithAltGr("Ctrl+Alt+Shift+Q"));
        Assert.False(SettingsWindow.TypesWithAltGr("Ctrl+Alt+F5"));
        Assert.True(HotkeyBox.Same("ctrl+shift+2", "Ctrl+Shift+2"));
        Assert.False(HotkeyBox.Same("Ctrl+2", "Ctrl+Shift+2"));
    }

    [Fact]
    public void SettingsWindowAppliesEveryChangeAndRecordsHotkeys()
    {
        Sta.Run(() =>
        {
            var settings = new AppSettings
            {
                Hotkeys = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["area"] = ["PrintScreen", "Ctrl+Shift+2"],
                    ["fullscreen"] = ["Ctrl+Shift+1"],
                    ["ocr"] = ["Ctrl+Shift+4"],
                },
            };
            var applied = 0;
            var suspended = 0;
            var host = new SettingsHost(
                s =>
                {
                    applied++;
                    return s.Hotkeys["area"].Contains("PrintScreen") ? ["PrintScreen"] : [];
                },
                () => suspended++,
                CanStartWithWindows: true,
                OpenFile: _ => throw new InvalidOperationException("não deveria abrir arquivos"),
                OpenFolder: _ => throw new InvalidOperationException("não deveria abrir pastas"));
            var window = SettingsWindow.CreateForTest(settings, host);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            EditorWindowTests.Pump();
            try
            {
                // Ao abrir, o PrtSc (ocupado por outro programa) aparece como recusado.
                var area = window.HotkeyBoxes.Where(b => b.Action == "area").Select(b => b.Box).ToArray();
                Assert.True(area[0].Refused);
                Assert.False(area[1].Refused);
                EditorWindowTests.SaveWindow(window, "configuracoes.png");
                // Cada seção da lateral mostra só a página dela (e deixa o print, para a revisão visual).
                for (var page = window.PageCount - 1; page >= 0; page--)
                {
                    window.ShowPage(page);
                    EditorWindowTests.Pump();
                    Assert.Equal(1, window.VisiblePages);
                    EditorWindowTests.SaveWindow(window, $"configuracoes-secao-{page + 1}.png");
                }

                // Liga e desliga: cada mudança grava na hora.
                var switches = FindAll<ToggleButton>(window).Where(t => t.Style == Ui.Theme.Switch).ToList();
                var before = applied;
                switches[0].IsChecked = false; // copiar para a área de transferência
                Assert.False(settings.CopyToClipboard);
                Assert.Equal(before + 1, applied);

                // Formato do arquivo: PNG vem marcado; JPEG grava na hora e acende a qualidade.
                var formats = FindAll<System.Windows.Controls.RadioButton>(window).Where(r => r.Content is "PNG" or "JPEG").ToList();
                Assert.Equal(["PNG", "JPEG"], formats.Select(r => (string)r.Content));
                Assert.True(formats[0].IsChecked);
                var seventy = FindAll<System.Windows.Controls.RadioButton>(window).Single(r => r.Content is "70");
                Assert.False(seventy.IsEnabled);
                formats[1].IsChecked = true;
                Assert.Equal(AppSettings.FormatJpeg, settings.CaptureFormat);
                Assert.Equal(before + 2, applied);
                Assert.True(seventy.IsEnabled);
                seventy.IsChecked = true;
                Assert.Equal(70, settings.JpegQuality);

                // Apaga o PrtSc e grava Ctrl+Shift+4 no lugar dele: o OCR perde esse atalho.
                area[0].StartRecording();
                Assert.Equal(1, suspended);
                Assert.True(area[0].Press(Key.Delete, ModifierKeys.None));
                Assert.Equal(["Ctrl+Shift+2"], settings.Hotkeys["area"]);
                area[0].StartRecording();
                Assert.True(area[0].Press(Key.LeftCtrl, ModifierKeys.Control)); // só o modificador: espera a tecla
                Assert.True(area[0].Press(Key.D4, ModifierKeys.Control | ModifierKeys.Shift));
                Assert.Equal(["Ctrl+Shift+4", "Ctrl+Shift+2"], settings.Hotkeys["area"]);
                Assert.Empty(settings.Hotkeys["ocr"]);
                Assert.Contains("Copiar texto da tela", window.Note);
                Assert.False(area[0].Refused);

                // Letra sozinha não vale: continua gravando.
                var full = window.HotkeyBoxes.First(b => b.Action == "fullscreen").Box;
                full.StartRecording();
                Assert.True(full.Press(Key.G, ModifierKeys.None));
                Assert.Equal(["Ctrl+Shift+1"], settings.Hotkeys["fullscreen"]);
                Assert.True(full.Press(Key.Escape, ModifierKeys.None));
                Assert.Equal("Ctrl+Shift+1", full.Value);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TrayMenuIsDarkAndListsTheShortcuts()
    {
        Sta.Run(() =>
        {
            var (menu, items) = TrayIcon.BuildMenu(_ => { });
            var settings = new AppSettings();
            TrayIcon.UpdateShortcuts(items, settings);
            Assert.Equal("Ctrl+Shift+7", items["scrollCapture"].ShortcutKeyDisplayString);
            Assert.Equal("PrtSc, Ctrl+Shift+2", items["area"].ShortcutKeyDisplayString);
            Assert.Equal($"Área em {settings.DelaySeconds} s", items["areaDelayed"].Text);
            Assert.Contains("settings", items.Keys);
            Assert.DoesNotContain("reload", items.Keys); // recarregar e log saíram do menu (estão nas configurações)

            // Desenha o menu sem mostrar na tela (para conferir as cores).
            menu.Size = menu.GetPreferredSize(System.Drawing.Size.Empty);
            using var bitmap = new System.Drawing.Bitmap(menu.Width, menu.Height);
            menu.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, menu.Width, menu.Height));
            Directory.CreateDirectory(Folder);
            bitmap.Save(Path.Combine(Folder, "menu-bandeja.png"));
            var background = bitmap.GetPixel(menu.Width / 2, menu.Height - 6);
            Assert.True(background.R < 60 && background.G < 60 && background.B < 60, $"fundo do menu: {background}");

            // Texto na altura do ícone: o meio da primeira letra (maiúscula) de cada item fica no meio
            // do ícone. Antes o texto ficava uns 4 px acima.
            bool Bright(int x, int y) => bitmap.GetPixel(x, y).R > 150;
            var rows = new List<(int Top, int Bottom)>();
            int? start = null;
            for (var y = 0; y < bitmap.Height; y++)
            {
                var any = Enumerable.Range(4, 196).Any(x => Bright(x, y));
                if (any && start is null)
                    start = y;
                else if (!any && start is int top)
                {
                    rows.Add((top, y - 1));
                    start = null;
                }
            }
            // Cada ícone tem um desenho (o conta-gotas fica mais alto na caixa dele), então vale a mediana.
            var offsets = new List<double>();
            foreach (var (top, bottom) in rows)
            {
                var span = Enumerable.Range(top, bottom - top + 1).ToList();
                var iconRows = span.Where(y => Enumerable.Range(4, 22).Any(x => Bright(x, y))).ToList();
                var textColumns = Enumerable.Range(34, 60).Where(x => span.Any(y => Bright(x, y))).ToList();
                if (iconRows.Count == 0 || textColumns.Count == 0)
                    continue; // separador
                var letterRows = span.Where(y => Enumerable.Range(textColumns[0], 6).Any(x => Bright(x, y))).ToList();
                offsets.Add((letterRows.Min() + letterRows.Max()) / 2.0 - (iconRows.Min() + iconRows.Max()) / 2.0);
            }
            Assert.True(offsets.Count >= 15, $"só {offsets.Count} itens conferidos");
            var median = offsets.Order().ElementAt(offsets.Count / 2);
            Assert.True(Math.Abs(median) <= 1.5, $"o texto está {median:0.#} px fora do meio dos ícones ({string.Join(", ", offsets)})");
            menu.Dispose();
        });
    }

    [Fact]
    public void BrightnessReachesWhitesAndBlacks()
    {
        Sta.Run(() =>
        {
            var white = ImagePixels.From(Solid(8, 8, Colors.White));
            var black = ImagePixels.From(Solid(8, 8, Colors.Black));
            var darker = new Adjustments(Brightness: -50).Apply(white);
            var lighter = new Adjustments(Brightness: 50).Apply(black);
            Assert.InRange(PixelAt(darker, 4, 4).R, 190, 225);   // o fundo branco de um print escurece
            Assert.InRange(PixelAt(lighter, 4, 4).R, 30, 70);    // o texto preto clareia
            Assert.Equal(255, PixelAt(new Adjustments(Brightness: 50).Apply(white), 4, 4).R);
        });
    }

    [Fact]
    public void AdjustDialogPreviewsOnTheCanvasAndExplainsAnUselessAuto()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(PrintLike(), null));
            AdjustDialog? dialog = null;
            try
            {
                dialog = AdjustDialog.CreateLive(window.Document.Pixels, frame => window.Surface.LiveFrame = frame);
                dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                dialog.Left = -20000;
                dialog.Top = -20000;
                dialog.ShowActivated = false;
                dialog.Show();
                EditorWindowTests.Pump();

                dialog.Set(new Adjustments(Brightness: -60));
                var frame = WaitForFrame(window);
                var pixel = new byte[4];
                frame.CopyPixels(new Int32Rect(2, 2, 1, 1), pixel, 4, 0);
                Assert.True(pixel[2] < 215, $"a prévia deveria escurecer o branco: {pixel[2]}");

                // Print com preto e branco puros: o automático não tem o que fazer, e a janela diz isso.
                dialog.Set(new Adjustments(Auto: true));
                Assert.True(dialog.NoteVisible);
                EditorWindowTests.SaveWindow(dialog, "ajustes-aviso.png");
                dialog.Set(new Adjustments());
                Assert.False(dialog.NoteVisible);
                WaitFor(() => window.Surface.LiveFrame is null);
            }
            finally
            {
                dialog?.Close();
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void DarkMessageNamesTheActions()
    {
        Sta.Run(() =>
        {
            var dialog = DarkMessage.CreateForPreview("Substituir o arquivo original?", "foto.jpg", @"C:\Fotos\foto.jpg", destructive: true,
                ("Substituir", MessageBoxResult.Yes), ("Salvar uma cópia", MessageBoxResult.No), ("Cancelar", MessageBoxResult.Cancel));
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -20000;
            dialog.Top = -20000;
            dialog.ShowActivated = false;
            dialog.Show();
            EditorWindowTests.Pump();
            var buttons = FindAll<System.Windows.Controls.Button>(dialog).ToList();
            Assert.Equal(["Substituir", "Salvar uma cópia", "Cancelar"], buttons.Select(b => b.Content as string));
            // Ação que substitui: o Enter fica no Cancelar.
            Assert.Equal(["Cancelar"], buttons.Where(b => b.IsDefault).Select(b => b.Content as string));
            EditorWindowTests.SaveWindow(dialog, "pergunta-escura.png");
            dialog.Close();
        });
    }

    /// <summary>Fundo branco com faixas pretas, como um print de texto.</summary>
    private static BitmapSource PrintLike()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 200, 120));
            for (var y = 20; y < 110; y += 20)
                dc.DrawRectangle(Brushes.Black, null, new Rect(20, y, 150, 6));
        }
        var target = new RenderTargetBitmap(200, 120, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var bitmap = new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource WaitForFrame(EditorWindow window)
    {
        WaitFor(() => window.Surface.LiveFrame is not null);
        return window.Surface.LiveFrame!;
    }

    private static void WaitFor(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > 5000)
                throw new TimeoutException("A prévia não chegou a tempo");
            EditorWindowTests.Pump();
            Thread.Sleep(10);
        }
    }

    internal static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in FindAll<T>(child))
                yield return nested;
        }
    }
}
