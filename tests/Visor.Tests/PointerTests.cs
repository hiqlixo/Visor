using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Visor.Capture;
using Visor.Editor;
using Visor.Settings;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// Pedido de 07/12/2026 (2.5.0): o ponteiro do mouse na captura. A posição e a imagem do ponteiro ficam gravadas na
/// hora do atalho (o editor liga e desliga com Ctrl+M, e as configurações podem pôr direto no arquivo), e a ferramenta
/// do ponteiro (U) põe uma seta desenhada.
/// </summary>
[Collection(WindowTests.Name)]
public class PointerTests
{
    private static Color PixelOf(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    /// <summary>Um ponteiro de mentira, 6 × 10: vermelho opaco com a ponta (o ponto do clique) em (1, 1).</summary>
    private static PointerShot RedPointer(int x, int y)
    {
        var pixels = new byte[6 * 10 * 4];
        for (var i = 0; i < 60; i++)
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = (0, 0, 255, 255);
        var image = BitmapSource.Create(6, 10, 96, 96, PixelFormats.Bgra32, null, pixels, 6 * 4);
        image.Freeze();
        return new PointerShot(image, x, y, 1, 1);
    }

    [Fact]
    public void DrawingOnBlackAndOnWhiteGivesThePointerWithTransparency()
    {
        Sta.Run(() =>
        {
            // 4 × 2, com o ponto do clique em (1, 0): a linha de cima tem um pixel transparente, um vermelho opaco,
            // um branco pela metade e um que inverte a cor (XOR); a de baixo é toda transparente (sai no corte).
            const int width = 4, height = 2;
            var onBlack = new byte[width * height * 4];
            var onWhite = new byte[width * height * 4];
            void Set(byte[] target, int x, int y, byte b, byte g, byte r)
            {
                var o = (y * width + x) * 4;
                (target[o], target[o + 1], target[o + 2]) = (b, g, r);
            }
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    Set(onBlack, x, y, 0, 0, 0);
                    Set(onWhite, x, y, 255, 255, 255);
                }
            Set(onBlack, 1, 0, 0, 0, 255);
            Set(onWhite, 1, 0, 0, 0, 255);
            Set(onBlack, 2, 0, 128, 128, 128); // branco a 50%: sobre preto, 128; sobre branco, 255
            Set(onBlack, 3, 0, 255, 255, 255); // inverte: sobre preto, branco; sobre branco, preto
            Set(onWhite, 3, 0, 0, 0, 0);
            var under = new byte[width * height * 4];
            (under[12], under[13], under[14]) = (10, 20, 30);

            var shot = PointerShot.FromRenders(onBlack, onWhite, under, width, height, left: 100, top: 50, hotX: 1, hotY: 0);

            Assert.NotNull(shot);
            Assert.Equal((3, 1), (shot.Width, shot.Height)); // cortado à parte que aparece: colunas 1 a 3, só a linha de cima
            Assert.Equal((101, 50, 0, 0), (shot.X, shot.Y, shot.HotX, shot.HotY));
            Assert.Equal(Color.FromArgb(255, 255, 0, 0), PixelOf(shot.Image, 0, 0));
            var half = PixelOf(shot.Image, 1, 0);
            Assert.InRange(half.A, 126, 129);
            Assert.True(half.R > 250 && half.G > 250, $"branco pela metade: {half}");
            Assert.Equal(Color.FromArgb(255, 225, 235, 245), PixelOf(shot.Image, 2, 0)); // o inverso do que estava embaixo

            // Nada aparece: nada de ponteiro.
            Assert.Null(PointerShot.FromRenders(new byte[16], [255, 255, 255, 0, 255, 255, 255, 0, 255, 255, 255, 0, 255, 255, 255, 0], null, 2, 2, 0, 0, 0, 0));
        });
    }

    [Fact]
    public void OnlyAPointerInsideTheAreaGoesIntoTheCaptureAndDrawsInPlace()
    {
        Sta.Run(() =>
        {
            var shot = RedPointer(-300, 40); // num monitor à esquerda do principal
            var area = new PixelRect(-310, 20, 100, 100);
            var inside = shot.Within(area);
            Assert.NotNull(inside);
            Assert.Equal((10, 20), (inside.X, inside.Y));
            // O ponto do clique fora da área (mesmo com um pedaço do ponteiro dentro): fica de fora.
            Assert.Null(shot.Within(new PixelRect(-298, 0, 100, 100)));

            var capture = EditorWindowTests.SampleImage();
            var drawn = inside.DrawOn(capture);
            Assert.Equal((capture.PixelWidth, capture.PixelHeight), (drawn.PixelWidth, drawn.PixelHeight));
            Assert.Equal(Color.FromRgb(255, 0, 0), WithoutAlpha(PixelOf(drawn, 12, 25)));
            Assert.Equal(WithoutAlpha(PixelOf(capture, 30, 25)), WithoutAlpha(PixelOf(drawn, 30, 25))); // fora do ponteiro, igual

            // Na borda da imagem: só a parte de dentro, sem erro.
            var edge = RedPointer(capture.PixelWidth - 2, capture.PixelHeight - 3).DrawOn(capture);
            Assert.Equal(Color.FromRgb(255, 0, 0), WithoutAlpha(PixelOf(edge, capture.PixelWidth - 1, capture.PixelHeight - 1)));
        });
    }

    private static Color WithoutAlpha(Color c) => Color.FromRgb(c.R, c.G, c.B);

    [Fact]
    public void PointerToolPutsTheTipWhereTheMouseIsReleased()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorWindowTests.SampleImage(), null);
            var canvas = new EditorCanvas(document) { Tool = EditorTool.Pointer, SizeLevel = 1, PointerLook = PointerLook.Click };

            // Um clique só já põe o ponteiro, com a ponta no clique.
            canvas.PointerDown(new Point(200, 150));
            canvas.PointerUp();
            var placed = Assert.IsType<PointerAnnotation>(Assert.Single(document.Annotations));
            Assert.Equal(200, placed.Tip.X, 3);
            Assert.Equal(150, placed.Tip.Y, 3);
            Assert.Equal(PointerAnnotation.Heights[1], placed.Rect.Height, 3);
            Assert.Equal(PointerLook.Click, placed.Look);
            Assert.False(placed.Captured);
            Assert.True(placed.Bounds.Contains(new Point(placed.Tip.X - placed.Rect.Height * 0.4, placed.Tip.Y)), "o anel do clique passa da seta");
            Assert.Equal(0, canvas.Selected); // selecionado, com as alças

            // Arrastando, ele vai junto e fica onde soltar.
            EditorPolishTests.Drag(canvas, 500, 300, 640, 420);
            var dragged = Assert.IsType<PointerAnnotation>(document.Annotations[^1]);
            Assert.Equal(640, dragged.Tip.X, 3);
            Assert.Equal(420, dragged.Tip.Y, 3);

            // Só alças nos cantos, e elas mantêm a proporção; os tamanhos da barra mudam a altura.
            Assert.All(AnnotationHandles.Of(dragged), h => Assert.True(h.Kind is Handle.TopLeft or Handle.TopRight or Handle.BottomLeft or Handle.BottomRight));
            var bigger = (PointerAnnotation)AnnotationHandles.Drag(dragged, Handle.BottomRight, new Point(dragged.Rect.Right + 40, dragged.Rect.Bottom + 5), shift: false, snap: 4);
            Assert.Equal(dragged.Rect.Width / dragged.Rect.Height, bigger.Rect.Width / bigger.Rect.Height, 3);
            var small = (PointerAnnotation)dragged.WithSize(0);
            Assert.Equal(PointerAnnotation.Heights[0], small.Rect.Height, 3);
            Assert.Equal(0, small.Level);

            // A seta aparece: branca por dentro, com o contorno preto.
            var image = EditorRenderer.Render(document);
            var inside = PixelOf(image, (int)Math.Round(placed.Tip.X + 4), (int)Math.Round(placed.Tip.Y + 12));
            Assert.True(inside.R > 240 && inside.G > 240 && inside.B > 240, $"dentro da seta: {inside}");
        });
    }

    [Fact]
    public void EveryLookIsDrawnForAVisualCheck()
    {
        Sta.Run(() =>
        {
            var document = new EditorDocument(EditorWindowTests.SampleImage(), null);
            var x = 60.0;
            foreach (var look in Enum.GetValues<PointerLook>())
                for (var level = 0; level < 3; level++)
                {
                    document.Add(PointerAnnotation.At(new Point(x, 140 + level * 70), look, EditorPalette.Swatches[0], level));
                    document.Add(PointerAnnotation.At(new Point(x + 760, 140 + level * 70), look, EditorPalette.Swatches[3], level));
                    x += level == 2 ? 70 : 0;
                }
            var image = EditorRenderer.Render(document);
            EditorWindowTests.SavePng(image, "ponteiros.png");
            Assert.Equal(24, document.Annotations.Count);
        });
    }

    [Fact]
    public void CtrlMShowsAndHidesThePointerOfTheCapture()
    {
        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null, RedPointer(300, 200)));
            try
            {
                // Sem o ponteiro no arquivo: ele começa escondido, e o botão da barra de baixo aparece.
                Assert.False(window.ShowsCapturedPointer);
                Assert.Empty(window.Document.Annotations);
                Assert.Equal(Visibility.Visible, window.CapturedPointerButton.Visibility);
                Assert.False(window.HasUnsavedChanges);

                Assert.True(window.HandleKeyPress(Key.M, ModifierKeys.Control));
                var pointer = Assert.IsType<PointerAnnotation>(Assert.Single(window.Document.Annotations));
                Assert.True(pointer.Captured);
                Assert.Equal(new Rect(300, 200, 6, 10), pointer.Rect);
                Assert.False(pointer.GrowsCanvas);
                Assert.Equal(Color.FromRgb(255, 0, 0), WithoutAlpha(PixelOf(EditorRenderer.Render(window.Document), 303, 205)));

                // Movido e escondido: volta onde estava da última vez.
                window.Document.Replace(0, pointer.Offset(new Vector(50, 0)));
                window.ToggleCapturedPointer();
                Assert.Empty(window.Document.Annotations);
                Assert.Equal(Visibility.Visible, window.CapturedPointerButton.Visibility);
                window.ToggleCapturedPointer();
                Assert.Equal(350, Assert.IsType<PointerAnnotation>(Assert.Single(window.Document.Annotations)).Rect.X);

                // A cor da barra não pinta o ponteiro de verdade.
                Assert.Same(pointer, pointer.WithColor(EditorPalette.Swatches[3]));
            }
            finally
            {
                window.CloseWithoutSaving();
            }

            // Uma imagem sem ponteiro gravado: sem o botão, e Ctrl+M só avisa.
            var plain = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                Assert.Equal(Visibility.Collapsed, plain.CapturedPointerButton.Visibility);
                Assert.True(plain.HandleKeyPress(Key.M, ModifierKeys.Control));
                Assert.Empty(plain.Document.Annotations);
            }
            finally
            {
                plain.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void WithThePointerInTheFileTheEditorStartsWithItAndHidingIsAnEdit()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("ponteiro-no-arquivo");
            var file = ShottrTenTests.Capture(folder, "com-ponteiro.png");
            var previous = EditorWindow.SaveFolder;
            EditorWindow.SaveFolder = folder;
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), file, RedPointer(300, 200), pointerInFile: true));
            try
            {
                Assert.True(window.ShowsCapturedPointer);
                Assert.False(window.HasUnsavedChanges); // é como o arquivo está
                window.ToggleCapturedPointer();
                Assert.False(window.ShowsCapturedPointer);
                Assert.True(window.HasUnsavedChanges); // esconder é mudar a captura
                window.Document.Undo();
                Assert.True(window.ShowsCapturedPointer);
            }
            finally
            {
                window.CloseWithoutSaving();
                EditorWindow.SaveFolder = previous;
            }
        });
    }

    [Fact]
    public void ThePointerOfTheCaptureComesBackWithTheSavedEdit()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("ponteiro-guardado");
            var file = ShottrTenTests.Capture(folder, "ponteiro.png");
            using var edits = ShottrTenTests.UseEdits(folder);
            var pixels = ImagePixels.From(EditorWindowTests.SampleImage());
            var captured = PointerAnnotation.From(RedPointer(300, 200));
            EditSessions.Remember(file, new EditSnapshot(pixels, [captured], pixels.Full, null), fileMatches: true);
            Assert.True(EditSessions.Flush(TimeSpan.FromSeconds(20)));
            var (back, matches) = EditSessions.Find(file)!.Value;
            Assert.True(matches);
            var pointer = Assert.IsType<PointerAnnotation>(Assert.Single(back.Annotations));
            Assert.True(pointer.Captured);
            Assert.Equal(captured.Rect, pointer.Rect);
            Assert.Equal(Color.FromRgb(255, 0, 0), WithoutAlpha(PixelOf(pointer.Image!, 2, 2)));

            // Reaberto do disco: o botão aparece ligado, e Ctrl+M esconde.
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            try
            {
                Assert.True(window.ShowsCapturedPointer);
                Assert.Equal(Visibility.Visible, window.CapturedPointerButton.Visibility);
                window.ToggleCapturedPointer();
                Assert.False(window.ShowsCapturedPointer);
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }

    [Fact]
    public void AReopenedCaptureStillOffersThePointerItWasSavedWithout()
    {
        Sta.Run(() =>
        {
            var folder = FreshFolder("ponteiro-lembrado");
            var file = ShottrTenTests.Capture(folder, "sem-ponteiro.png");
            PointerShots.Clear();
            PointerShots.Remember(file, RedPointer(40, 60));
            var window = Offscreen(EditorWindow.Create(ImageFiles.Load(file)));
            try
            {
                Assert.False(window.ShowsCapturedPointer);
                Assert.Equal(Visibility.Visible, window.CapturedPointerButton.Visibility);
                window.ToggleCapturedPointer();
                Assert.Equal(new Rect(40, 60, 6, 10), Assert.IsType<PointerAnnotation>(Assert.Single(window.Document.Annotations)).Rect);
            }
            finally
            {
                window.CloseWithoutSaving();
                PointerShots.Clear();
            }
        });
    }

    [Fact]
    public void ToolKeyLookOptionsAndSetting()
    {
        Assert.Equal("pointer", EditorShortcuts.Tools[^2].Id); // depois dele, só a régua
        Assert.Equal(["U"], EditorShortcuts.Defaults()["pointer"]);
        // Quem já tinha as teclas gravadas ganha o U ao abrir.
        var saved = EditorShortcuts.Defaults();
        saved.Remove("pointer");
        Assert.True(EditorShortcuts.Repair(saved));
        Assert.Equal(["U"], saved["pointer"]);

        var settings = AppSettings.Parse("""{ "copyToClipboard": true }""", out _);
        Assert.False(settings.CapturePointer);
        Assert.Contains("\"capturePointer\": false", settings.ToJson());

        Sta.Run(() =>
        {
            var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
            try
            {
                Assert.True(window.HandleKeyPress(Key.U, ModifierKeys.None));
                Assert.Equal(EditorTool.Pointer, window.Surface.Tool);
                EditorWindowTests.Pump();
                Assert.Equal(Visibility.Visible, window.PointerOptions.Visibility);
                window.SetPointerLook(PointerLook.Black);
                window.Surface.PointerDown(new Point(100, 100));
                window.Surface.PointerUp();
                Assert.Equal(PointerLook.Black, Assert.IsType<PointerAnnotation>(window.Document.Annotations[^1]).Look);
                // Com ele selecionado, outra seta troca a dele.
                window.SetPointerLook(PointerLook.Colored);
                Assert.Equal(PointerLook.Colored, Assert.IsType<PointerAnnotation>(window.Document.Annotations[^1]).Look);
                EditorWindowTests.SaveWindow(window, "editor-ponteiro.png");
            }
            finally
            {
                window.CloseWithoutSaving();
            }
        });
    }
}
