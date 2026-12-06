using System.Text;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Batch;
using Visor.Output;
using Visor.Preview;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>Pré-visualização com Espaço (como o Quick Look): o que ela lê de cada arquivo e a janela fora da tela.</summary>
[Collection(WindowTests.Name)]
public class PreviewTests
{
    /// <summary>Espera o arquivo aparecer; um erro no carregamento aparece aqui, não como uma janela sem tamanho.</summary>
    private static void Shows(PreviewWindow window, string path)
    {
        PumpUntil(() => window.Loading.IsFaulted || (window.Loading.IsCompleted && window.Shown?.Path == path));
        if (window.Loading.Exception is { } error)
            throw error;
        Assert.True(window.IsVisible);
    }

    [Fact]
    public void TellsTextFromBinary()
    {
        Assert.True(FilePreview.LooksLikeText("linha 1\r\nlinha\t2\n\u001b[31mvermelho\u001b[0m"u8));
        Assert.True(FilePreview.LooksLikeText([0xFF, 0xFE, (byte)'a', 0]));            // UTF-16 com marca
        Assert.False(FilePreview.LooksLikeText([(byte)'M', (byte)'Z', 0x90, 0, 3, 0])); // um .exe
        var noise = Enumerable.Range(0, 400).Select(i => (byte)(i % 3 == 0 ? 0x01 : 'a')).ToArray();
        Assert.False(FilePreview.LooksLikeText(noise));
    }

    [Fact]
    public void DecodesUtf8Utf16AndWindows1252()
    {
        Assert.Equal("Olá, coração", FilePreview.DecodeText("Olá, coração"u8));
        Assert.Equal("Olá", FilePreview.DecodeText([0xEF, 0xBB, 0xBF, .. "Olá"u8]));
        Assert.Equal("Olá", FilePreview.DecodeText([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Olá")]));
        // O Bloco de Notas antigo gravava em Windows-1252: "ç" é um byte só (0xE7), que não é UTF-8 válido.
        Assert.Equal("ação", FilePreview.DecodeText([(byte)'a', 0xE7, 0xE3, (byte)'o']));
        // Cortado no meio do "ã" (0xC3 0xA3): continua UTF-8, sem a letra partida.
        Assert.Equal("ma", FilePreview.DecodeText([(byte)'m', (byte)'a', 0xC3], truncated: true));
    }

    [Fact]
    public void ChoosesTheKindByExtensionAndContent()
    {
        var folder = FreshFolder("previa-tipos");
        string Write(string name, byte[] bytes)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        Assert.Equal(PreviewKind.Image, FilePreview.KindOf(Write("a.png", [1, 2, 3])));
        Assert.Equal(PreviewKind.Pdf, FilePreview.KindOf(Write("b.PDF", [1, 2, 3])));
        Assert.Equal(PreviewKind.Text, FilePreview.KindOf(Write("c.json", [])));
        Assert.Equal(PreviewKind.Text, FilePreview.KindOf(Write("LEIAME", "sem extensão, mas é texto"u8.ToArray())));
        Assert.Equal(PreviewKind.Other, FilePreview.KindOf(Write("d.dat", [0, 1, 2, 3])));
        Assert.Equal(PreviewKind.Other, FilePreview.KindOf(Write("e.mp3", "parece texto"u8.ToArray())));
        Assert.Equal(PreviewKind.Video, FilePreview.KindOf(Write("f.mp4", "parece texto"u8.ToArray()))); // vídeo pela extensão
        Assert.Equal(PreviewKind.Other, FilePreview.KindOf(folder));
    }

    [Fact]
    public void ShowsImageTextPdfAndOtherFilesAndClosesWithSpace()
    {
        var folder = FreshFolder("previa-janela");
        var image = Path.Combine(folder, "foto.png");
        File.WriteAllBytes(image, CaptureOutput.EncodePng(Solid(640, 400, Colors.SteelBlue)));
        var text = Path.Combine(folder, "notas.txt");
        File.WriteAllText(text, "primeira linha\nsegunda linha\n");
        var other = Path.Combine(folder, "dados.bin");
        File.WriteAllBytes(other, [0, 1, 2, 3, 4]);
        var pdf = Path.Combine(folder, "duas.pdf");

        Sta.Run(() =>
        {
            var pages = new[] { Path.Combine(folder, "p1.png"), Path.Combine(folder, "p2.png") };
            File.WriteAllBytes(pages[0], CaptureOutput.EncodePng(Solid(300, 200, Colors.Coral)));
            File.WriteAllBytes(pages[1], CaptureOutput.EncodePng(Solid(200, 300, Colors.SeaGreen)));
            using (var stream = File.Create(pdf))
                PdfBook.Create(pages, stream, "Duas páginas", new PdfOptions());

            var opened = new List<string>();
            var originalImage = PreviewWindow.OpenImage;
            var originalOther = PreviewWindow.OpenWithWindows;
            PreviewWindow.OpenImage = opened.Add;
            PreviewWindow.OpenWithWindows = opened.Add;
            PreviewWindow.Offscreen = true;
            var source = new object();
            try
            {
                PreviewWindow.Toggle(image, source);
                var window = PreviewWindow.Current!;
                Shows(window, image);
                Assert.Equal(PreviewKind.Image, window.Shown!.Kind);
                Assert.Equal(640, window.Shown.Picture!.PixelWidth);
                Assert.StartsWith("640 × 400", window.Shown.Details);
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "previa-imagem.png");

                // A lista de onde veio troca a seleção: a mesma janela mostra o texto.
                PreviewWindow.Follow(text, source);
                Shows(window, text);
                Assert.Equal(PreviewKind.Text, window.Shown!.Kind);
                Assert.Equal("primeira linha\nsegunda linha\n", window.Shown.Text);
                Assert.StartsWith("2 linhas", window.Shown.Details);
                PreviewWindow.Follow(image, new object()); // outra lista não mexe nesta janela
                EditorWindowTests.Pump();
                Assert.Equal(text, window.Path);

                PreviewWindow.Follow(pdf, source);
                Shows(window, pdf);
                Assert.Equal(PreviewKind.Pdf, window.Shown!.Kind);
                Assert.Equal(2, window.Shown.Pdf!.Count);
                var firstPage = window.Picture!;
                Assert.True(firstPage.PixelWidth > firstPage.PixelHeight); // A4 deitada: a 1ª imagem é larga
                Assert.True(window.HandleKey(Key.PageDown));
                Assert.Equal(1, window.Page);
                PumpUntil(() => window.PageLoading.IsCompleted);
                Assert.Null(window.PageLoading.Exception);
                var secondPage = window.Picture!;
                Assert.NotSame(firstPage, secondPage);
                Assert.True(secondPage.PixelHeight > secondPage.PixelWidth); // a 2ª, em pé
                EditorWindowTests.Pump();
                EditorWindowTests.SaveWindow(window, "previa-pdf.png");

                PreviewWindow.Follow(other, source);
                Shows(window, other);
                Assert.Equal(PreviewKind.Other, window.Shown!.Kind);
                Assert.Contains("modificado em", window.Shown.Details);
                Assert.True(window.HandleKey(Key.Enter)); // abre no programa padrão e fecha
                Assert.Equal([other], opened);
                Assert.Null(PreviewWindow.Current);

                // Espaço no mesmo arquivo fecha; em outro, troca.
                PreviewWindow.Toggle(image, source);
                PreviewWindow.Toggle(image, source);
                Assert.Null(PreviewWindow.Current);
                PreviewWindow.Toggle(image, source);
                window = PreviewWindow.Current!;
                Shows(window, image);
                Assert.True(window.HandleKey(Key.Space));
                Assert.Null(PreviewWindow.Current);
            }
            finally
            {
                PreviewWindow.CloseIfOpen();
                PreviewWindow.Offscreen = false;
                PreviewWindow.OpenImage = originalImage;
                PreviewWindow.OpenWithWindows = originalOther;
            }
        });
    }

    [Fact]
    public void SpaceInRecentCapturesPreviewsTheOneUnderTheMouse()
    {
        var folder = FreshFolder("previa-recentes");
        string Make(string name, int hour, Color color)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, CaptureOutput.EncodePng(Solid(320, 200, color)));
            File.SetLastWriteTime(path, DateTime.Today.AddHours(hour));
            return path;
        }
        var older = Make("Captura a.png", 9, Colors.SteelBlue);
        var newer = Make("Captura b.png", 15, Colors.Coral);

        Sta.Run(() =>
        {
            PreviewWindow.Offscreen = true;
            var window = RecentWindow.CreateForTest(folder);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                PumpUntil(() => window.Files.Count == 2);
                window.PreviewSpace(); // mouse fora das miniaturas: nada
                Assert.Null(PreviewWindow.Current);

                window.HoverPath = newer;
                window.PreviewSpace();
                var preview = PreviewWindow.Current!;
                Shows(preview, newer);
                Assert.True(PreviewWindow.IsOpenFor(window));
                Assert.Equal(older, window.Neighbor(newer, 1));
                Assert.Null(window.Neighbor(newer, -1));
                Assert.True(preview.HandleKey(Key.Right)); // a próxima da lista (a mais velha)
                Shows(preview, older);

                window.Close(); // fechar as recentes fecha a pré-visualização dela
                Assert.Null(PreviewWindow.Current);
            }
            finally
            {
                PreviewWindow.CloseIfOpen();
                PreviewWindow.Offscreen = false;
                if (window.IsVisible)
                    window.Close();
            }
        });
    }

    [Fact]
    public void SpaceInTheBatchListPreviewsTheSelectedImageAndFollowsTheSelection()
    {
        var folder = FreshFolder("previa-lote");
        var first = Path.Combine(folder, "1.png");
        var second = Path.Combine(folder, "2.png");
        File.WriteAllBytes(first, CaptureOutput.EncodePng(Solid(300, 200, Colors.Coral)));
        File.WriteAllBytes(second, CaptureOutput.EncodePng(Solid(200, 300, Colors.SeaGreen)));

        Sta.Run(() =>
        {
            PreviewWindow.Offscreen = true;
            var window = BatchWindow.Create([first, second]);
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            try
            {
                window.SelectAt(0);
                window.PreviewSpace();
                var preview = PreviewWindow.Current!;
                Shows(preview, first);
                window.SelectAt(1); // a seta para baixo na lista
                Shows(preview, second);
                window.PreviewSpace(); // Espaço de novo fecha
                Assert.Null(PreviewWindow.Current);
            }
            finally
            {
                PreviewWindow.CloseIfOpen();
                PreviewWindow.Offscreen = false;
                window.Close();
            }
        });
    }
}
