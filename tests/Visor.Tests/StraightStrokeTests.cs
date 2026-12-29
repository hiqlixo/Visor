using System.Windows;
using System.Windows.Input;
using Visor.Annotating;
using Visor.Board;
using Visor.Editor;
using Visor.Ink;
using static Visor.Tests.ViewerTests;

namespace Visor.Tests;

/// <summary>
/// 2.15.0: Shift deixa reto o traço da caneta (editor, quadro e desenho na tela), e a barra do editor em duas linhas:
/// as ferramentas nunca saem do lugar, e as opções ficam embaixo.
/// </summary>
[Collection(WindowTests.Name)]
public class StraightStrokeTests
{
    private static Point[] Draw(Action<PenStroke> moves)
    {
        var stroke = new PenStroke(new Point(100, 100));
        moves(stroke);
        return stroke.Finish(0.6, 0.5);
    }

    [Fact]
    public void ShiftDrawsOneStraightLineToTheMouse()
    {
        // A mão treme e passeia: com Shift desde o começo só ficam o começo e o fim.
        var free = Draw(s =>
        {
            for (var i = 1; i <= 40; i++)
                s.Move(new Point(100 + i * 5, 100 + i * 2 + (i % 2) * 15), true, 0.6);
            s.Move(new Point(300, 180), true, 0.6);
        });
        Assert.Equal([new Point(100, 100), new Point(300, 180)], free); // ~22°: qualquer direção vale

        // Perto da horizontal, da vertical e da diagonal, encaixa.
        Assert.Equal([new Point(100, 100), new Point(400, 100)], Draw(s => s.Move(new Point(400, 112), true, 0.6)));
        Assert.Equal([new Point(100, 100), new Point(100, 20)], Draw(s => s.Move(new Point(104, 20), true, 0.6)));
        var diagonal = Draw(s => s.Move(new Point(200, 206), true, 0.6))[^1];
        Assert.Equal(diagonal.X, diagonal.Y, 6);
        Assert.Equal(203, diagonal.X, 6);
    }

    [Fact]
    public void ShiftInTheMiddleStraightensFromThereAndReleasingGoesBackToFreehand()
    {
        var smoothing = EditorCanvas.PenSmoothing;
        EditorCanvas.PenSmoothing = 0;
        try
        {
            var points = Draw(s =>
            {
                s.Move(new Point(130, 140), false, 0.6);
                s.Move(new Point(160, 100), false, 0.6); // aqui o Shift
                s.Move(new Point(200, 130), true, 0.6);
                s.Move(new Point(300, 103), true, 0.6);
                s.Move(new Point(301, 103), false, 0.6); // soltou o Shift: ainda perto, nada muda
                s.Move(new Point(320, 160), false, 0.6);
            });
            // A emenda repete o ponto, para a curva dela não entortar a reta.
            Assert.Equal(
                [new Point(100, 100), new Point(130, 140), new Point(160, 100), new Point(160, 100), new Point(300, 100), new Point(300, 100), new Point(320, 160)],
                points);

            // Soltar o Shift um instante antes do botão não deixa um rabinho.
            Assert.Equal([new Point(100, 100), new Point(300, 100)], Draw(s =>
            {
                s.Move(new Point(300, 110), true, 0.6);
                s.Move(new Point(301, 111), false, 0.6);
            }));
            // Um clique com Shift é um ponto; apertar e soltar no lugar não muda o traço.
            Assert.Equal([new Point(100, 100)], Draw(s => s.Move(new Point(100, 100), true, 0.6)));
            Assert.Equal([new Point(100, 100), new Point(200, 130)], Draw(s =>
            {
                s.Move(new Point(200, 130), false, 0.6);
                s.Move(new Point(200, 130), true, 0.6);
            }));
        }
        finally
        {
            EditorCanvas.PenSmoothing = smoothing;
        }
    }

    [Fact]
    public void TheEditorTheBoardAndTheScreenAllDrawItStraight() => Sta.Run(() =>
    {
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            window.HandleKeyPress(Key.D, ModifierKeys.None);
            window.Surface.PointerDown(new Point(120, 500));
            for (var i = 1; i <= 30; i++)
                window.Surface.PointerMove(new Point(120 + i * 15, 500 + i % 7), shift: true);
            window.Surface.PointerUp();
            var pen = Assert.IsType<FreehandAnnotation>(Assert.Single(window.Document.Annotations));
            Assert.Equal([new Point(120, 500), new Point(570, 500)], pen.Points);

            // Sem Shift, continua à mão livre.
            window.Surface.PointerDown(new Point(120, 560));
            for (var i = 1; i <= 30; i++)
                window.Surface.PointerMove(new Point(120 + i * 15, 560 + 40 * Math.Sin(i / 3.0)), shift: false);
            window.Surface.PointerUp();
            Assert.True(((FreehandAnnotation)window.Document.Annotations[1]).Points.Length > 5);
        }
        finally
        {
            window.CloseWithoutSaving();
        }

        foreach (var tool in new[] { BoardTool.Pen, BoardTool.Highlighter })
        {
            var board = new BoardCanvas(new BoardDocument()) { Tool = tool };
            board.Measure(new Size(800, 600));
            board.Arrange(new Rect(0, 0, 800, 600));
            board.PointerDown(new Point(100, 100), MouseButton.Left, ModifierKeys.Shift);
            for (var i = 1; i <= 20; i++)
                board.PointerMove(new Point(100 + i * 10, 100 + i % 5), ModifierKeys.Shift);
            board.PointerUp(new Point(300, 104), ModifierKeys.Shift);
            Assert.Equal(2, Assert.IsType<FreehandAnnotation>(Assert.Single(board.Document.Items)).Points.Length);
        }

        using var ink = new ScreenInk(live: false);
        ink.Toggle();
        ink.PointerDown(new Point(100, 100), 1);
        for (var i = 1; i <= 20; i++)
            ink.PointerMove(new Point(100 + i * 10, 100 + i % 5), straight: true);
        ink.PointerUp();
        Assert.Equal([new Point(100, 100), new Point(300, 100)], Assert.Single(ink.Strokes).Points);
    });

    [Fact]
    public void ChangingToolsNeverMovesTheToolbar() => Sta.Run(() =>
    {
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            window.Width = window.MinWidth;
            EditorWindowTests.Pump();
            double X(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), window.TopBar).X;
            var pen = window.Tools.Children.OfType<System.Windows.Controls.RadioButton>().Single(b => (string)b.Tag == "Pen");
            var places = (X(pen), X(window.UndoButton), X(window.SaveButton), window.Scroller.ActualHeight);
            var colors = X(window.Swatches);
            foreach (var button in window.Tools.Children.OfType<System.Windows.Controls.RadioButton>())
            {
                button.IsChecked = true;
                EditorWindowTests.Pump();
                Assert.Equal(places, (X(pen), X(window.UndoButton), X(window.SaveButton), window.Scroller.ActualHeight));
                if (window.Surface.Tool != EditorTool.Crop)
                    Assert.Equal(colors, X(window.Swatches));
                // As opções da ferramenta cabem na linha, com a dica à direita.
                var end = window.OptionsRow.TranslatePoint(new Point(window.OptionsRow.ActualWidth, 0), window.OptionsBar).X;
                Assert.True(end < window.OptionsBar.ActualWidth - 150, $"{button.Tag}: as opções terminam em {end}");
                EditorWindowTests.SaveWindow(window, $"barra-{((string)button.Tag).ToLowerInvariant()}.png");
            }
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    });

    [Fact]
    public void ColorsAndSizesThatDoNotApplyAreDimmed() => Sta.Run(() =>
    {
        var window = Offscreen(EditorWindow.Create(EditorWindowTests.SampleImage(), null));
        try
        {
            void Expect(Key key, bool colors, bool sizes)
            {
                window.HandleKeyPress(key, ModifierKeys.None);
                Assert.Equal((colors, sizes), (window.Swatches.IsEnabled, window.Sizes.IsEnabled));
            }
            Expect(Key.D, true, true);
            Expect(Key.H, true, false);  // marca-texto: só a cor
            Expect(Key.B, false, false); // borracha
            Expect(Key.S, false, true);  // holofote: o quanto escurece
            Expect(Key.P, false, false); // tarja
            window.SetHideMode(HideMode.Blur);
            Assert.True(window.Sizes.IsEnabled); // desfocar tem intensidade

            // A tarja selecionada muda de cor pela barra.
            window.SetHideMode(HideMode.Solid);
            window.Surface.PointerDown(new Point(100, 100));
            window.Surface.PointerMove(new Point(300, 160), shift: false);
            window.Surface.PointerUp();
            Assert.IsType<RedactAnnotation>(window.Surface.SelectedAnnotation);
            Assert.True(window.Swatches.IsEnabled);

            // Texto: o estilo e a letra ficam no lugar das espessuras.
            window.HandleKeyPress(Key.T, ModifierKeys.None);
            Assert.Equal((Visibility.Visible, Visibility.Collapsed), (window.TextBar.Visibility, window.Sizes.Visibility));
            window.HandleKeyPress(Key.A, ModifierKeys.None);
            Assert.Equal((Visibility.Collapsed, Visibility.Visible), (window.TextBar.Visibility, window.Sizes.Visibility));
        }
        finally
        {
            window.CloseWithoutSaving();
        }
    });
}
