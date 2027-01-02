using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Visor.Editor;

namespace Visor.Annotating;

/// <summary>
/// A caixa de digitação do texto, a mesma no editor e no quadro (1.9.1): uma TextBox com a cara do resultado (fonte,
/// peso, cor e, na etiqueta, o fundo colorido) e as alças do texto pronto: os lados mudam a largura (as linhas quebram
/// entre as palavras), os cantos mudam a letra com o canto oposto parado e a de cima, com a seta, move. Fica numa
/// camada (<see cref="Canvas"/>) por cima da área de desenho; as medidas do texto são as do documento (pixels da imagem
/// no editor, coordenadas do quadro no quadro), e <c>toLayer</c> e <c>scale</c> dizem onde e de que tamanho elas
/// aparecem na camada.
/// <para>
/// Esc e Ctrl+Enter confirmam nas duas telas (antes o Esc do editor jogava o texto fora). O Enter confirma no editor
/// (<c>enterCommits</c>; Shift+Enter quebra a linha) e quebra a linha no quadro, onde texto de várias linhas é o comum.
/// Sem largura escolhida, a caixa segue o texto até o limite de <see cref="TextAnnotation.AutoWidth"/> (a borda da imagem
/// ou umas 45 letras), e daí as linhas quebram sozinhas (2.16.0; antes ela crescia sem parar).
/// Perder o foco confirma, menos durante o arrasto de uma alça. Quem abriu recebe <see cref="Finished"/> e lê o resultado.
/// </para>
/// </summary>
internal sealed class TypingBox
{
    /// <summary>O que a caixa tem a mais que o texto na largura (borda e margem, 3 DIPs de cada lado).</summary>
    public const double Slack = 6;

    private readonly Canvas _layer;
    private readonly Func<Point, Point> _toLayer;
    private readonly Func<double> _scale;
    private readonly Brush _accent;
    private readonly Brush _idleBackground;
    private readonly bool _enterCommits;
    private readonly Func<Point, double>? _room;
    private readonly List<Border> _grips = [];

    private double _ownWidth; // a linha mais comprida que o texto já tinha, em letras: não é quebrada à força
    private double? _wrap;    // a largura em que a caixa está quebrando agora (a escolhida ou a automática)

    // Arrasto de uma alça em andamento: de onde o mouse saiu, e o texto (posição, letra, largura e caixa) no começo.
    private (Border Grip, Point From, Point Position, double Size, double Width, Vector Box)? _drag;

    /// <param name="layer">A camada onde a caixa e as alças ficam.</param>
    /// <param name="toLayer">Um ponto do documento na camada.</param>
    /// <param name="scale">DIPs da camada por unidade do documento.</param>
    /// <param name="idleBackground">O fundo da caixa fora da etiqueta (escuro translúcido no editor, transparente no quadro).</param>
    /// <param name="room">Quanto falta da posição da caixa até a borda da imagem; sem ele (o quadro), não há borda.</param>
    public TypingBox(Canvas layer, Func<Point, Point> toLayer, Func<double> scale, Brush accent, Brush idleBackground, bool enterCommits, TextAnnotation start,
        Func<Point, double>? room = null)
    {
        _room = room;
        _layer = layer;
        _toLayer = toLayer;
        _scale = scale;
        _accent = accent;
        _idleBackground = idleBackground;
        _enterCommits = enterCommits;
        Position = start.Position;
        Size = start.FontSize;
        Width = start.Width;
        Color = start.Color;
        Look = start.Look;
        Font = start.Font;
        Bold = start.Bold;

        Box = new TextBox
        {
            Text = start.Text,
            BorderBrush = accent,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
            AcceptsReturn = true,
            AcceptsTab = false,
            MinWidth = 24,
        };
        KeepShape(); // um texto comprido de antes abre como estava
        Restyle();
        Box.TextChanged += (_, _) =>
        {
            if (WrapWidth != _wrap)
                Restyle();
        };
        Box.PreviewKeyDown += (_, e) =>
        {
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            if (e.Key == Key.Escape || (e.Key == Key.Enter && (ctrl || (_enterCommits && !shift))))
            {
                e.Handled = true;
                Finished?.Invoke();
            }
        };
        Box.LostKeyboardFocus += (_, e) =>
        {
            // Arrastar uma das alças não confirma o texto (o mouse fica preso nela, e o foco volta ao soltar), nem ir ao
            // campo do tamanho da letra (a janela devolve o foco depois).
            if (_drag is null && IsOpen && StaysOpenFor?.Invoke(e.NewFocus) != true)
                Finished?.Invoke();
        };
        _layer.Children.Add(Box);
        MakeGrip(null);
        foreach (var handle in (Handle[])[Handle.TopLeft, Handle.TopRight, Handle.BottomRight, Handle.BottomLeft, Handle.Left, Handle.Right])
            MakeGrip(handle);
        Box.SizeChanged += (_, _) => PlaceGrips();
        Place();
        Box.Focus();
        Box.CaretIndex = Box.Text.Length;
    }

    /// <summary>Pediram para terminar (Esc, Ctrl+Enter, Enter no editor, perder o foco): quem abriu confirma e fecha.</summary>
    public event Action? Finished;

    public TextBox Box { get; }

    /// <summary>O foco pode ir para este elemento sem confirmar o texto (o campo do tamanho da letra na barra).</summary>
    public Func<IInputElement?, bool>? StaysOpenFor { get; set; }

    /// <summary>A de mover, os quatro cantos e os dois lados.</summary>
    public IReadOnlyList<Border> Grips => _grips;

    public bool IsOpen { get; private set; } = true;

    public Point Position { get; private set; }

    public double Size { get; set; }

    /// <summary>A largura escolhida (unidades do documento); null segue o texto até o limite automático.</summary>
    public double? Width { get; set; }

    public Color Color { get; set; }

    public TextLook Look { get; set; }

    public string Font { get; set; }

    public bool Bold { get; set; }

    /// <summary>O mouse está na caixa ou numa das alças (o clique é delas, não do fundo).</summary>
    public bool IsMouseOver => Box.IsMouseOver || _grips.Any(g => g.IsMouseOver);

    /// <summary>O texto como vai ficar (o digitado, sem os espaços do fim).</summary>
    public TextAnnotation Result => Draft.WrappedAt(AutoLimit);

    private TextAnnotation Draft => new(Position, Box.Text.TrimEnd(), Color, Size, Look, Font, Bold, Width);

    private double AutoLimit => Math.Max(TextAnnotation.AutoWidth(Size, _room?.Invoke(Position) ?? double.PositiveInfinity), _ownWidth * Size);

    /// <summary>Onde as linhas quebram: a largura escolhida, ou a automática se o texto já passa dela; null, sem quebra.</summary>
    private double? WrapWidth => Result.Width;

    /// <summary>
    /// Antes de mover a caixa ou mudar a letra pelos cantos: as quebras de agora ficam (o limite automático depende do
    /// lugar e da letra, e as linhas mudariam no meio do arrasto).
    /// </summary>
    private void KeepShape()
    {
        if (Width is not null)
            return;
        if (_wrap is double wrap)
            Width = wrap;
        else
            _ownWidth = Math.Max(_ownWidth, Draft.NaturalWidth / Size + 0.05);
    }

    /// <summary>O tamanho da caixa nas unidades do documento.</summary>
    public Vector BoxSize => new Vector(Math.Max(1, Box.ActualWidth), Math.Max(1, Box.ActualHeight)) / _scale();

    /// <summary>A largura do texto: a escolhida, ou a da caixa enquanto ela segue o texto.</summary>
    public double CurrentWidth => WrapWidth ?? Math.Max(1, Box.ActualWidth - Slack) / _scale();

    /// <summary>A caixa com a cara do resultado: fonte, peso, cor, letra no zoom e, na etiqueta, o fundo colorido.</summary>
    public void Restyle()
    {
        var scale = _scale();
        Box.FontFamily = new FontFamily(Font);
        Box.FontWeight = Bold ? FontWeights.Bold : FontWeights.Normal;
        Box.FontSize = Math.Max(1, Size * scale);
        var label = Look == TextLook.Box;
        var foreground = label ? TextAnnotation.ContrastOn(Color) : Color;
        Box.Foreground = new SolidColorBrush(foreground);
        // Um cursor branco some num fundo claro (o quadro): aí fica preto.
        Box.CaretBrush = new SolidColorBrush(!label && _idleBackground is SolidColorBrush { Color.A: 0 } && foreground.R + foreground.G + foreground.B > 0x2D0 ? Colors.Black : foreground);
        Box.Background = label ? new SolidColorBrush(Color) : _idleBackground;
        // Com largura, a caixa fica parada e as linhas quebram entre as palavras, como vão sair.
        _wrap = WrapWidth;
        if (_wrap is double width)
        {
            Box.TextWrapping = TextWrapping.Wrap;
            Box.Width = Math.Max(width, Size * 1.5) * scale + Slack;
        }
        else
        {
            Box.TextWrapping = TextWrapping.NoWrap;
            Box.Width = double.NaN;
        }
    }

    /// <summary>Põe a caixa no lugar (depois de mover a vista ou mudar o zoom, chame <see cref="Restyle"/> antes).</summary>
    public void Place()
    {
        // A borda e a margem interna da caixa empurram o texto uns 3 DIPs; compensa para ele não pular ao confirmar.
        var at = _toLayer(Position);
        Canvas.SetLeft(Box, at.X - 3);
        Canvas.SetTop(Box, at.Y - 1);
        PlaceGrips();
    }

    /// <summary>A caixa vai para <paramref name="position"/>.</summary>
    public void Move(Point position)
    {
        KeepShape();
        Position = position;
        Place();
    }

    /// <summary>
    /// O lado (ou canto) <paramref name="handle"/> andou <paramref name="dx"/> desde o começo do arrasto, quando o texto
    /// estava em <paramref name="startPosition"/> com a largura <paramref name="startWidth"/>: a caixa fica mais larga ou
    /// mais estreita, com o lado oposto parado, e as linhas quebram de novo.
    /// </summary>
    public void Widen(Handle handle, Point startPosition, double startWidth, double dx)
    {
        var left = handle is Handle.Left or Handle.TopLeft or Handle.BottomLeft;
        var width = Math.Max(startWidth + (left ? -dx : dx), Size * 1.5);
        Width = width;
        Restyle();
        Move(left ? new Point(startPosition.X + startWidth - width, startPosition.Y) : startPosition);
    }

    /// <summary>
    /// O canto <paramref name="corner"/> andou <paramref name="delta"/> desde o começo do arrasto, quando o texto estava
    /// em <paramref name="startPosition"/>, com a letra <paramref name="startSize"/>, a largura <paramref name="startWidth"/>
    /// e a caixa <paramref name="startBox"/>: a letra (e a largura, se a caixa tem uma) muda na proporção do quanto a
    /// diagonal andou, entre 6 e 400, e o canto oposto fica onde estava. Conta tudo a partir do começo do arrasto (o
    /// tamanho da caixa na tela só muda depois do layout).
    /// </summary>
    public void ScaleCorner(Handle corner, Point startPosition, double startSize, double startWidth, Vector startBox, Vector delta)
    {
        KeepShape();
        var start = new Rect(startPosition, new System.Windows.Size(startBox.X, startBox.Y));
        var (from, anchor) = AnnotationHandles.Diagonal(start, corner);
        var diagonal = from - anchor;
        var ratio = Vector.Multiply(from + delta - anchor, diagonal) / diagonal.LengthSquared;
        Size = Math.Clamp(startSize * ratio, 6, 400);
        var k = Size / startSize;
        if (Width is not null)
            Width = startWidth * k;
        var grown = startBox * k;
        var left = corner is Handle.TopLeft or Handle.BottomLeft ? anchor.X - grown.X : anchor.X;
        var top = corner is Handle.TopLeft or Handle.TopRight ? anchor.Y - grown.Y : anchor.Y;
        Restyle();
        Move(new Point(left, top));
    }

    /// <summary>Tira a caixa e as alças da camada (o texto continua em <see cref="Result"/>).</summary>
    public void Close()
    {
        if (!IsOpen)
            return;
        IsOpen = false; // antes de remover a caixa: a perda de foco avisaria de novo
        _drag = null;
        _layer.Children.Remove(Box);
        foreach (var grip in _grips)
            _layer.Children.Remove(grip);
        _grips.Clear();
    }

    /// <summary>Uma alça: <paramref name="handle"/> null é a de mover.</summary>
    private void MakeGrip(Handle? handle)
    {
        var grip = handle is null
            ? new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = _accent,
                Cursor = Cursors.SizeAll,
                ToolTip = "Arraste para mover o texto",
                Child = new TextBlock
                {
                    Text = "",
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 10,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            }
            : new Border
            {
                // Como as alças quadradas do desenho, um pouco maiores (fica mais fácil de pegar em cima da caixa).
                Width = 11,
                Height = 11,
                Background = Brushes.White,
                BorderBrush = _accent,
                BorderThickness = new Thickness(1.5),
                Cursor = AnnotationHandles.CursorFor(handle.Value),
                ToolTip = handle is Handle.Left or Handle.Right
                    ? "Arraste para mudar a largura (as linhas quebram sozinhas)"
                    : "Arraste para mudar o tamanho da letra",
            };
        grip.Tag = handle;
        grip.Focusable = false;
        grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // não chega à área de desenho (que confirmaria o texto) nem ao fundo
            if (!IsOpen)
                return;
            _drag = (grip, e.GetPosition(_layer), Position, Size, CurrentWidth, BoxSize);
            grip.CaptureMouse();
        };
        grip.MouseMove += (_, e) =>
        {
            if (_drag is not { } drag || drag.Grip != grip)
                return;
            var delta = (e.GetPosition(_layer) - drag.From) / _scale(); // em unidades do documento
            if (grip.Tag is not Handle side)
                Move(drag.Position + delta);
            else if (side is not (Handle.Left or Handle.Right))
                ScaleCorner(side, drag.Position, drag.Size, drag.Width, drag.Box, delta);
            else
                Widen(side, drag.Position, drag.Width, delta.X);
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            EndDrag(grip);
        };
        grip.LostMouseCapture += (_, _) => EndDrag(grip);
        _grips.Add(grip);
        _layer.Children.Add(grip);
    }

    private void EndDrag(Border grip)
    {
        if (_drag?.Grip != grip)
            return;
        _drag = null;
        grip.ReleaseMouseCapture();
        if (IsOpen)
            Box.Focus();
    }

    private void PlaceGrips()
    {
        double left = Canvas.GetLeft(Box), top = Canvas.GetTop(Box), right = left + Box.ActualWidth, bottom = top + Box.ActualHeight;
        foreach (var grip in _grips)
        {
            var (x, y) = grip.Tag switch
            {
                Handle.TopLeft => (left, top),
                Handle.TopRight => (right, top),
                Handle.BottomRight => (right, bottom),
                Handle.BottomLeft => (left, bottom),
                Handle.Left => (left, (top + bottom) / 2),
                Handle.Right => (right, (top + bottom) / 2),
                _ => (left + grip.Width / 2, top - grip.Height / 2 - 8), // a de mover: em cima, longe do canto
            };
            Canvas.SetLeft(grip, x - grip.Width / 2);
            Canvas.SetTop(grip, y - grip.Height / 2);
        }
    }
}
