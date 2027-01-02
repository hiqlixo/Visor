using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Visor.Editor;

/// <summary>
/// Uma anotação sobre a captura, em pixels da imagem original. Imutável: mover ou recolorir
/// cria outra, e cada estado do documento é só uma lista (o desfazer fica trivial).
/// </summary>
internal abstract record Annotation
{
    public abstract Rect Bounds { get; }

    /// <summary>
    /// Já existia quando a imagem foi recortada: fica cortada pelo recorte e não aumenta a tela (as novas, que
    /// passam da borda, aumentam; ver <see cref="EditorDocument.Extent"/>).
    /// </summary>
    public bool Clipped { get; init; }

    /// <summary>
    /// Num GIF animado, os quadros em que a anotação aparece (do primeiro ao último, contando de 0); null = em todos.
    /// Numa imagem parada não vale (o documento tira ao receber).
    /// </summary>
    public FrameSpan? Frames { get; init; }

    /// <summary>Aparece no quadro <paramref name="frame"/> (num GIF animado).</summary>
    public bool ShowsOn(int frame) => Frames is not { } span || span.Contains(frame);

    /// <summary>
    /// Desenhada para fora da imagem, aumenta a tela. As que mexem nos pixels da imagem (esconder, borracha,
    /// holofote) e o marca-texto não: fora da imagem não teriam o que marcar.
    /// </summary>
    public virtual bool GrowsCanvas => true;

    /// <summary>Desenhada só dentro do recorte, mesmo com a tela maior que ele (as que mexem nos pixels da imagem e o marca-texto).</summary>
    public virtual bool StaysInCrop => !GrowsCanvas;

    public abstract Annotation Offset(Vector delta);

    /// <summary>
    /// A anotação depois de girar, espelhar ou redimensionar a imagem (<paramref name="m"/> leva
    /// pontos da imagem antiga para a nova). Espessuras e tamanhos acompanham a escala.
    /// </summary>
    public abstract Annotation Map(Matrix m);

    /// <summary>A mesma anotação em outra cor (as que não têm cor ficam iguais).</summary>
    public virtual Annotation WithColor(Color color) => this;

    /// <summary>A mesma anotação com a espessura (ou o tamanho) do nível 0 a 2 da barra.</summary>
    public virtual Annotation WithSize(int level) => this;

    public virtual bool HitTest(Point point, double tolerance)
    {
        var bounds = Bounds;
        bounds.Inflate(tolerance, tolerance);
        return bounds.Contains(point);
    }

    /// <summary>
    /// Como <see cref="HitTest"/>, mas nas formas só de contorno vale só o traço: com uma ferramenta
    /// de desenho, clicar dentro de um retângulo selecionado desenha outro em vez de mover.
    /// </summary>
    public virtual bool HitStroke(Point point, double tolerance) => HitTest(point, tolerance);

    public abstract void Render(DrawingContext dc, ImagePixels image);

    /// <summary>Quanto as medidas crescem com a transformação (média geométrica dos eixos).</summary>
    protected static double Scale(Matrix m) => Math.Sqrt(Math.Abs(m.Determinant));

    protected static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    protected static Pen Stroke(Color color, double thickness)
    {
        var pen = new Pen(Brush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }
}

/// <summary>
/// Seta que afina da cauda para a ponta, com a cabeça proporcional à espessura. Com
/// <paramref name="Control"/>, vira curva (Bézier quadrática): a alça do meio da seta selecionada
/// entorta, e a cabeça acompanha a direção da curva na ponta. Com <paramref name="BothEnds"/>, tem
/// cabeça nas duas pontas e a haste da mesma largura do começo ao fim.
/// </summary>
internal sealed record ArrowAnnotation(Point From, Point To, Color Color, double Thickness, Point? Control = null, bool BothEnds = false) : Annotation
{
    private const int Samples = 40;

    private double HeadLength => Math.Min(Length * (BothEnds ? 0.4 : 0.6), Math.Max(12, Thickness * 4));

    private double HeadHalfWidth => HeadLength * 0.55;

    /// <summary>Comprimento ao longo da curva (reta, sem ponto de controle).</summary>
    private double Length
    {
        get
        {
            if (Control is null)
                return (To - From).Length;
            var points = Curve();
            var length = 0.0;
            for (var i = 1; i < points.Length; i++)
                length += (points[i] - points[i - 1]).Length;
            return length;
        }
    }

    /// <summary>O ponto do meio da seta: onde fica a alça que entorta.</summary>
    public Point Middle => Control is { } c ? Geometry2D.Bezier(From, c, To, 0.5) : From + (To - From) / 2;

    /// <summary>A seta entortada para a curva passar por <paramref name="middle"/>; perto da reta, volta a ser reta.</summary>
    public ArrowAnnotation BentThrough(Point middle, double snap)
    {
        var straight = From + (To - From) / 2;
        if (Geometry2D.DistanceToSegment(middle, From, To) <= snap || (middle - straight).Length <= snap)
            return this with { Control = null };
        // B(½) = ¼·P0 + ½·P1 + ¼·P2, então P1 = 2·M − (P0 + P2)/2.
        return this with { Control = new Point(2 * middle.X - (From.X + To.X) / 2, 2 * middle.Y - (From.Y + To.Y) / 2) };
    }

    public override Rect Bounds
    {
        get
        {
            var bounds = new Rect(From, To);
            if (Control is not null)
            {
                foreach (var point in Curve())
                    bounds.Union(point);
            }
            bounds.Inflate(HeadHalfWidth, HeadHalfWidth);
            return bounds;
        }
    }

    public override Annotation Offset(Vector delta) =>
        this with { From = From + delta, To = To + delta, Control = Control + delta };

    public override Annotation Map(Matrix m) => this with
    {
        From = m.Transform(From),
        To = m.Transform(To),
        Control = Control is { } c ? m.Transform(c) : null,
        Thickness = Thickness * Scale(m),
    };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitTest(Point point, double tolerance)
    {
        var reach = Math.Max(Thickness, HeadHalfWidth * 0.6) + tolerance;
        if (Control is null)
            return Geometry2D.DistanceToSegment(point, From, To) <= reach;
        var points = Curve();
        for (var i = 1; i < points.Length; i++)
        {
            if (Geometry2D.DistanceToSegment(point, points[i - 1], points[i]) <= reach)
                return true;
        }
        return false;
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        if (Length < 1)
            return;
        var geometry = Control is null ? Straight() : Curved();
        geometry.Freeze();
        // O contorno fino da mesma cor arredonda os cantos da cabeça.
        dc.DrawGeometry(Brush(Color), Stroke(Color, Math.Max(1, Thickness * 0.3)), geometry);
    }

    private StreamGeometry Straight()
    {
        var vector = To - From;
        var along = vector / vector.Length;
        var across = new Vector(-along.Y, along.X);
        var headBase = To - along * HeadLength;
        double tail = Thickness * 0.3, neck = Thickness * 0.6;

        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        if (BothEnds)
        {
            // Da ponta de trás, contornando as duas cabeças, com a haste reta entre elas.
            var startBase = From + along * HeadLength;
            ctx.BeginFigure(From, isFilled: true, isClosed: true);
            ctx.PolyLineTo(
            [
                startBase + across * HeadHalfWidth, startBase + across * neck, headBase + across * neck, headBase + across * HeadHalfWidth, To,
                headBase - across * HeadHalfWidth, headBase - across * neck, startBase - across * neck, startBase - across * HeadHalfWidth,
            ], isStroked: true, isSmoothJoin: true);
            return geometry;
        }
        ctx.BeginFigure(From + across * tail, isFilled: true, isClosed: true);
        ctx.PolyLineTo(
        [
            headBase + across * neck, headBase + across * HeadHalfWidth, To,
            headBase - across * HeadHalfWidth, headBase - across * neck, From - across * tail,
        ], isStroked: true, isSmoothJoin: true);
        return geometry;
    }

    /// <summary>
    /// A haste segue a curva, afinando da cauda até o pescoço (ou da mesma largura, com duas pontas);
    /// cada cabeça aponta na direção da curva na ponta dela.
    /// </summary>
    private StreamGeometry Curved()
    {
        var points = Curve();
        var head = HeadLength;
        var last = points.Length - 1;
        while (last > 1 && (points[last] - To).Length < head)
            last--;
        var first = 0;
        if (BothEnds)
        {
            while (first < last - 1 && (points[first] - From).Length < head)
                first++;
        }
        var headBase = points[last];
        var along = To - headBase;
        along.Normalize();
        var across = new Vector(-along.Y, along.X);
        double tail = Thickness * 0.3, neck = Thickness * 0.6;

        var left = new List<Point>(last - first + 1);
        var right = new List<Point>(last - first + 1);
        var startNormal = default(Vector);
        for (var i = first; i <= last; i++)
        {
            var tangent = points[Math.Min(i + 1, last)] - points[Math.Max(i - 1, first)];
            if (i == last)
                tangent = along;
            else if (i == first && BothEnds)
                tangent = points[first] - From;
            tangent.Normalize();
            var normal = new Vector(-tangent.Y, tangent.X);
            if (i == first)
                startNormal = normal;
            var width = BothEnds ? neck : tail + (neck - tail) * i / Math.Max(1, last);
            left.Add(points[i] + normal * width);
            right.Add(points[i] - normal * width);
        }
        right.Reverse();

        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        if (BothEnds)
        {
            var startBase = points[first];
            ctx.BeginFigure(From, isFilled: true, isClosed: true);
            ctx.PolyLineTo([startBase + startNormal * HeadHalfWidth, .. left, headBase + across * HeadHalfWidth, To,
                headBase - across * HeadHalfWidth, .. right, startBase - startNormal * HeadHalfWidth], isStroked: true, isSmoothJoin: true);
            return geometry;
        }
        ctx.BeginFigure(left[0], isFilled: true, isClosed: true);
        ctx.PolyLineTo([.. left.Skip(1), headBase + across * HeadHalfWidth, To, headBase - across * HeadHalfWidth, .. right], isStroked: true, isSmoothJoin: true);
        return geometry;
    }

    private Point[] Curve()
    {
        var control = Control ?? From + (To - From) / 2;
        var points = new Point[Samples + 1];
        for (var i = 0; i <= Samples; i++)
            points[i] = Geometry2D.Bezier(From, control, To, i / (double)Samples);
        return points;
    }
}

/// <summary>
/// A régua (2.16.0): a distância entre dois pontos, em pixels da imagem, com um tracinho em cada ponta e a medida no
/// meio (numa diagonal, também a largura e a altura). Curta demais para a medida caber nela, a medida fica ao lado.
/// O número sai dos pontos: puxar uma ponta ou redimensionar a imagem mede de novo.
/// </summary>
internal sealed record MeasureAnnotation(Point From, Point To, Color Color, double Thickness) : Annotation
{
    private static readonly Typeface Face = new(TextAnnotation.Family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private double Line => Math.Max(1, Thickness * 0.5);

    private double Tick => Math.Max(5, Thickness * 2);

    private double FontSize => Thickness * 4;

    /// <summary>A distância em pixels da imagem.</summary>
    public double Length => (To - From).Length;

    /// <summary>A direção dos tracinhos das pontas.</summary>
    private Vector Across => new Vector(From.Y - To.Y, To.X - From.X) / Length;

    /// <summary>"120 px" na horizontal ou na vertical; "150 px · 120 × 90" na diagonal.</summary>
    public string Label
    {
        get
        {
            int width = (int)Math.Round(Math.Abs(To.X - From.X)), height = (int)Math.Round(Math.Abs(To.Y - From.Y));
            var length = $"{Math.Round(Length).ToString("0", CultureInfo.InvariantCulture)} px";
            return width == 0 || height == 0 ? length : $"{length} · {width} × {height}";
        }
    }

    /// <summary>De <paramref name="from"/> a <paramref name="to"/>, nas bordas dos pixels (a medida sai inteira); Shift trava de 45 em 45°.</summary>
    public static Point Snap(Point from, Point to, bool shift) => Whole(shift ? Geometry2D.SnapAngle(from, to) : to);

    public static Point Whole(Point p) => new(Math.Round(p.X), Math.Round(p.Y));

    public override Rect Bounds
    {
        get
        {
            var bounds = new Rect(From, To);
            if (Length < 1)
            {
                bounds.Inflate(Tick, Tick);
                return bounds;
            }
            // Os tracinhos só saem para os lados: medir a imagem de ponta a ponta não aumenta a tela.
            var tick = Across * Tick;
            foreach (var end in new[] { From - tick, From + tick, To - tick, To + tick })
                bounds.Union(end);
            bounds.Inflate(Line / 2 + 1, Line / 2 + 1);
            bounds.Union(LabelBox(Format()));
            return bounds;
        }
    }

    public override Annotation Offset(Vector delta) => this with { From = From + delta, To = To + delta };

    public override Annotation Map(Matrix m) => this with { From = m.Transform(From), To = m.Transform(To), Thickness = Thickness * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitTest(Point point, double tolerance)
    {
        if (Geometry2D.DistanceToSegment(point, From, To) <= Line / 2 + tolerance)
            return true;
        if (Length < 1)
            return false;
        var label = LabelBox(Format());
        label.Inflate(tolerance, tolerance);
        return label.Contains(point);
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var contrast = TextAnnotation.ContrastOn(Color);
        var halo = Stroke(Color.FromArgb(0xB0, contrast.R, contrast.G, contrast.B), Line + 2);
        var pen = Stroke(Color, Line);
        if (Length < 1)
        {
            // O primeiro clique: só a marca, à espera do segundo.
            dc.DrawEllipse(null, halo, From, Tick / 2, Tick / 2);
            dc.DrawEllipse(null, pen, From, Tick / 2, Tick / 2);
            return;
        }
        var tick = Across * Tick;
        foreach (var stroke in new[] { halo, pen })
        {
            dc.DrawLine(stroke, From, To);
            dc.DrawLine(stroke, From - tick, From + tick);
            dc.DrawLine(stroke, To - tick, To + tick);
        }
        var text = Format();
        var box = LabelBox(text);
        dc.DrawRoundedRectangle(Brush(Color), Stroke(Color.FromArgb(0xB0, contrast.R, contrast.G, contrast.B), 1), box, FontSize * 0.3, FontSize * 0.3);
        text.SetForegroundBrush(Brush(contrast));
        dc.DrawText(text, new Point(box.X + (box.Width - text.Width) / 2, box.Y + (box.Height - text.Height) / 2));
    }

    private FormattedText Format() =>
        new(Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, Brushes.Black, 1.0);

    /// <summary>A etiqueta no meio da linha, ou ao lado (em cima; numa vertical, à direita) se ela taparia a linha.</summary>
    private Rect LabelBox(FormattedText text)
    {
        var size = new Size(text.Width + FontSize * 0.8, text.Height + FontSize * 0.2);
        var middle = From + (To - From) / 2;
        var along = To - From;
        along.Normalize();
        if (Length < Math.Abs(along.X) * size.Width + Math.Abs(along.Y) * size.Height + 4 * Tick)
        {
            var side = new Vector(along.Y, -along.X);
            if (side.Y > 0.01 || (Math.Abs(side.Y) <= 0.01 && side.X < 0))
                side = -side;
            middle += side * ((Math.Abs(side.X) * size.Width + Math.Abs(side.Y) * size.Height) / 2 + Tick + 3);
        }
        return new Rect(new Point(middle.X - size.Width / 2, middle.Y - size.Height / 2), size);
    }
}

internal sealed record LineAnnotation(Point From, Point To, Color Color, double Thickness) : Annotation
{
    public override Rect Bounds
    {
        get
        {
            var bounds = new Rect(From, To);
            bounds.Inflate(Thickness / 2, Thickness / 2);
            return bounds;
        }
    }

    public override Annotation Offset(Vector delta) => this with { From = From + delta, To = To + delta };

    public override Annotation Map(Matrix m) => this with { From = m.Transform(From), To = m.Transform(To), Thickness = Thickness * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitTest(Point point, double tolerance) =>
        Geometry2D.DistanceToSegment(point, From, To) <= Thickness / 2 + tolerance;

    public override void Render(DrawingContext dc, ImagePixels image) => dc.DrawLine(Stroke(Color, Thickness), From, To);
}

/// <summary>Anotações definidas por um retângulo.</summary>
internal abstract record BoxAnnotation(Rect Rect) : Annotation
{
    public override Rect Bounds => Rect;

    public override Annotation Offset(Vector delta)
    {
        var moved = Rect;
        moved.Offset(delta);
        return this with { Rect = moved };
    }

    public override Annotation Map(Matrix m) => this with { Rect = MapRect(Rect, m) };

    /// <summary>
    /// Só a borda: com uma ferramenta de desenho, começar outro marca-texto (ou pixelização) dentro do
    /// que acabou de ser feito desenha um novo, em vez de arrastar o anterior.
    /// </summary>
    public override bool HitStroke(Point point, double tolerance)
    {
        var outer = Rect;
        outer.Inflate(tolerance, tolerance);
        var inner = Rect;
        inner.Inflate(-tolerance, -tolerance);
        return outer.Contains(point) && (inner.IsEmpty || !inner.Contains(point));
    }

    /// <summary>Giros de 90°, espelhos e escalas levam retângulo em retângulo.</summary>
    protected static Rect MapRect(Rect rect, Matrix m)
    {
        rect.Transform(m);
        return rect;
    }
}

/// <summary>Como o retângulo e a elipse são preenchidos por dentro.</summary>
internal enum ShapeFill
{
    /// <summary>Só o contorno.</summary>
    None,

    /// <summary>Cheio, na cor do contorno (tapa o que está embaixo).</summary>
    Solid,

    /// <summary>Contorno e um véu translúcido da mesma cor.</summary>
    Translucent,
}

internal sealed record RectangleAnnotation(Rect Rect, Color Color, double Thickness, ShapeFill Fill = ShapeFill.None) : BoxAnnotation(Rect)
{
    public override Rect Bounds
    {
        get
        {
            var bounds = Rect;
            bounds.Inflate(Thickness / 2, Thickness / 2);
            return bounds;
        }
    }

    public override Annotation Map(Matrix m) => this with { Rect = MapRect(Rect, m), Thickness = Thickness * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitStroke(Point point, double tolerance)
    {
        var outer = Rect;
        outer.Inflate(Thickness / 2 + tolerance, Thickness / 2 + tolerance);
        var inner = Rect;
        inner.Inflate(-(Thickness / 2 + tolerance), -(Thickness / 2 + tolerance));
        return outer.Contains(point) && (inner.IsEmpty || !inner.Contains(point));
    }

    public override void Render(DrawingContext dc, ImagePixels image) =>
        dc.DrawRoundedRectangle(Inside(Color, Fill), Stroke(Color, Thickness), Rect, Thickness * 0.8, Thickness * 0.8);

    /// <summary>O pincel de dentro da forma (null = vazia).</summary>
    public static Brush? Inside(Color color, ShapeFill fill) => fill switch
    {
        ShapeFill.Solid => Brush(color),
        ShapeFill.Translucent => Brush(Color.FromArgb(0x50, color.R, color.G, color.B)),
        _ => null,
    };
}

internal sealed record EllipseAnnotation(Rect Rect, Color Color, double Thickness, ShapeFill Fill = ShapeFill.None) : BoxAnnotation(Rect)
{
    public override Rect Bounds
    {
        get
        {
            var bounds = Rect;
            bounds.Inflate(Thickness / 2, Thickness / 2);
            return bounds;
        }
    }

    public override Annotation Map(Matrix m) => this with { Rect = MapRect(Rect, m), Thickness = Thickness * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitStroke(Point point, double tolerance)
    {
        // Distância aproximada até a elipse: o ponto em coordenadas normalizadas (círculo de raio 1).
        double rx = Math.Max(1, Rect.Width / 2), ry = Math.Max(1, Rect.Height / 2);
        var dx = (point.X - (Rect.X + rx)) / rx;
        var dy = (point.Y - (Rect.Y + ry)) / ry;
        var off = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - 1) * Math.Min(rx, ry);
        return off <= Thickness / 2 + tolerance;
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var center = new Point(Rect.X + Rect.Width / 2, Rect.Y + Rect.Height / 2);
        dc.DrawEllipse(RectangleAnnotation.Inside(Color, Fill), Stroke(Color, Thickness), center, Rect.Width / 2, Rect.Height / 2);
    }
}

/// <summary>Marca-texto: retângulo translúcido por cima do conteúdo.</summary>
internal sealed record HighlightAnnotation(Rect Rect, Color Color) : BoxAnnotation(Rect)
{
    public override bool GrowsCanvas => false;

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override void Render(DrawingContext dc, ImagePixels image) =>
        dc.DrawRectangle(Brush(Color.FromArgb(0x60, Color.R, Color.G, Color.B)), null, Rect);
}

/// <summary>
/// Tarja: um retângulo cheio por cima dos dados (o padrão do Esconder desde a 2.9.0). É a única das três formas de
/// esconder que não deixa nada do original na imagem final. Cobre pixels inteiros (a borda não fica translúcida) e
/// também o que passa da imagem, como uma captura colada na beirada.
/// </summary>
internal sealed record RedactAnnotation(Rect Rect, Color Color) : BoxAnnotation(Rect)
{
    /// <summary>A cor de uma tarja nova; a barra de cores troca a da selecionada.</summary>
    public static readonly Color DefaultColor = Color.FromRgb(0, 0, 0);

    public override bool GrowsCanvas => false;

    public override bool StaysInCrop => false;

    public override Annotation WithColor(Color color) => this with { Color = Color.FromRgb(color.R, color.G, color.B) };

    public override void Render(DrawingContext dc, ImagePixels image) => dc.DrawRectangle(Brush(Color), null, Covered);

    /// <summary>A área coberta: o retângulo aumentado até os pixels inteiros.</summary>
    public Rect Covered => new(
        new Point(Math.Floor(Rect.Left), Math.Floor(Rect.Top)),
        new Point(Math.Ceiling(Rect.Right), Math.Ceiling(Rect.Bottom)));
}

/// <summary>
/// Pixelização da imagem original na região (as anotações por baixo ficam cobertas). Cada bloco vira a média das
/// cores dele. É um efeito visual: quem sabe a fonte e o tamanho da letra pode recuperar um texto curto comparando os
/// blocos, então para dados use a tarja (<see cref="RedactAnnotation"/>). Com <paramref name="TextOnly"/>, só os blocos com letras (o que não é a cor do fundo) mudam.
/// </summary>
internal sealed record PixelateAnnotation(Rect Rect, int BlockSize, bool TextOnly = false) : BoxAnnotation(Rect)
{
    public override bool GrowsCanvas => false;

    private static readonly ConditionalWeakTable<PixelateAnnotation, PixelsCache> Cache = new();

    public override Annotation Map(Matrix m) =>
        this with { Rect = MapRect(Rect, m), BlockSize = Math.Max(2, (int)Math.Round(BlockSize * Scale(m))) };

    public override Annotation WithSize(int level) => this with { BlockSize = EditorPalette.Block[level] };

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var region = image.Clamp(Rect);
        if (region.IsEmpty)
            return;
        dc.DrawImage(PixelsCache.For(Cache, this, image, () => image.Pixelate(region, BlockSize, TextOnly)), new Rect(region.X, region.Y, region.Width, region.Height));
    }
}

/// <summary>
/// Desfoque da imagem original na região (as bordas se misturam com o que está em volta). Com
/// <paramref name="TextOnly"/>, só as letras e o que mais se destaca do fundo ficam borrados; o fundo continua nítido.
/// </summary>
internal sealed record BlurAnnotation(Rect Rect, int Radius, bool TextOnly = false) : BoxAnnotation(Rect)
{
    public override bool GrowsCanvas => false;

    private static readonly ConditionalWeakTable<BlurAnnotation, PixelsCache> Cache = new();

    public override Annotation Map(Matrix m) =>
        this with { Rect = MapRect(Rect, m), Radius = Math.Max(1, (int)Math.Round(Radius * Scale(m))) };

    public override Annotation WithSize(int level) => this with { Radius = EditorPalette.BlurRadius[level] };

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var region = image.Clamp(Rect);
        if (region.IsEmpty)
            return;
        dc.DrawImage(PixelsCache.For(Cache, this, image, () => image.Blur(region, Radius, TextOnly)), new Rect(region.X, region.Y, region.Width, region.Height));
    }
}

/// <summary>Borracha inteligente: cobre a região com o fundo em volta dela (ver <see cref="Eraser"/>).</summary>
internal sealed record EraseAnnotation(Rect Rect) : BoxAnnotation(Rect)
{
    public override bool GrowsCanvas => false;

    private static readonly ConditionalWeakTable<EraseAnnotation, PixelsCache> Cache = new();

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var region = image.Clamp(Rect);
        if (region.IsEmpty)
            return;
        dc.DrawImage(PixelsCache.For(Cache, this, image, () => image.Erase(region)), new Rect(region.X, region.Y, region.Width, region.Height));
    }
}

/// <summary>
/// O resultado da pixelização ou da borracha, lembrando de qual imagem base saiu: depois de um ajuste
/// (brilho, contraste) a base muda e a anotação continua a mesma, então o cálculo precisa ser refeito
/// (antes ficavam as cores de antes do ajuste).
/// </summary>
internal sealed record PixelsCache(ImagePixels Source, BitmapSource Bitmap)
{
    public static BitmapSource For<T>(ConditionalWeakTable<T, PixelsCache> cache, T key, ImagePixels image, Func<BitmapSource> compute)
        where T : class
    {
        if (cache.TryGetValue(key, out var cached) && cached.Source == image)
            return cached.Bitmap;
        var bitmap = compute();
        cache.AddOrUpdate(key, new PixelsCache(image, bitmap));
        return bitmap;
    }
}

/// <summary>Imagem colada com Ctrl+V por cima da base; move e apaga como as outras anotações.</summary>
/// <param name="Opacity">1 = opaca; menos deixa ver o que está embaixo (sobrepor duas capturas, como no Shottr; 2.6.0).</param>
internal sealed record ImageAnnotation(Rect Rect, BitmapSource Image, double Opacity = 1) : BoxAnnotation(Rect)
{
    /// <summary>As opacidades da barra (a imagem selecionada): opaca, 75%, 50% e 25%.</summary>
    public static readonly double[] Opacities = [1, 0.75, 0.5, 0.25];

    /// <summary>Entre 5% e 100% (uma imagem invisível não teria como ser achada para voltar).</summary>
    public static double ClampOpacity(double opacity) => double.IsFinite(opacity) ? Math.Clamp(opacity, 0.05, 1) : 1;

    public override Annotation Map(Matrix m)
    {
        // O retângulo cuida da posição e da escala; giro e espelho também viram o conteúdo.
        var orientation = new Matrix(Math.Sign(m.M11), Math.Sign(m.M12), Math.Sign(m.M21), Math.Sign(m.M22), 0, 0);
        var image = Image;
        if (!orientation.IsIdentity)
        {
            var turned = new TransformedBitmap(Image, new MatrixTransform(orientation));
            turned.Freeze();
            image = turned;
        }
        return this with { Rect = MapRect(Rect, m), Image = image };
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var translucent = Opacity < 0.999;
        if (translucent)
            dc.PushOpacity(ClampOpacity(Opacity));
        Draw(dc);
        if (translucent)
            dc.Pop();
    }

    private void Draw(DrawingContext dc)
    {
        if (Math.Abs(Rect.Width - Image.PixelWidth) < 0.5 && Math.Abs(Rect.Height - Image.PixelHeight) < 0.5)
        {
            dc.DrawImage(Image, Rect); // no tamanho original: pixel a pixel, como a imagem de baixo
            return;
        }
        // Reduzida (a colada grande entra a 80% do recorte) ou puxada pelas alças: sempre suavizada, igual
        // na tela e no arquivo. Sem isto, a tela com zoom de 100% ou mais pulava pixels e o arquivo saía
        // com o serrilhado do bilinear.
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
        using (var inner = group.Open())
            inner.DrawImage(Image, Rect);
        dc.DrawDrawing(group);
    }
}

/// <summary>Círculo numerado (1, 2, 3…) para indicar passos.</summary>
internal sealed record CounterAnnotation(Point Center, int Number, Color Color, double Radius) : Annotation
{
    private static readonly Typeface Face = new(TextAnnotation.Family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public override Rect Bounds => new(Center.X - Radius, Center.Y - Radius, 2 * Radius, 2 * Radius);

    public override Annotation Offset(Vector delta) => this with { Center = Center + delta };

    public override Annotation Map(Matrix m) => this with { Center = m.Transform(Center), Radius = Radius * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Radius = EditorPalette.CounterRadius[level] };

    public override bool HitTest(Point point, double tolerance) => (point - Center).Length <= Radius + tolerance;

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        dc.DrawEllipse(Brush(Color), Stroke(Colors.White, Math.Max(1.5, Radius / 8)), Center, Radius, Radius);
        var number = new FormattedText(Number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Face, Radius * (Number < 10 ? 1.2 : 0.95), Brush(TextAnnotation.ContrastOn(Color)), 1.0);
        dc.DrawText(number, new Point(Center.X - number.Width / 2, Center.Y - number.Height / 2));
    }
}

/// <summary>
/// Holofote: escurece tudo fora do retângulo, mais ou menos conforme <paramref name="Level"/> (0 a 2,
/// os tamanhos da barra). Não desenha nada sozinho; todos os holofotes entram juntos em
/// <see cref="Spotlights.Render"/>, para que dois deles não se escureçam.
/// </summary>
internal sealed record SpotlightAnnotation(Rect Rect, int Level = 1) : BoxAnnotation(Rect)
{
    public override bool GrowsCanvas => false;

    public override Annotation WithSize(int level) => this with { Level = level };

    public override void Render(DrawingContext dc, ImagePixels image)
    {
    }
}

/// <summary>
/// Lupa: um círculo (ou elipse, puxada pelas alças com Shift) que mostra ampliado o pedaço da imagem em volta do
/// centro dele, com uma borda na cor da barra. Amplia a imagem base, não as anotações; mover a lupa muda o que ela
/// mostra. <paramref name="Level"/> (0 a 2, os tamanhos da barra) é o aumento: 1,5×, 2× e 3×.
/// </summary>
internal sealed record MagnifierAnnotation(Rect Rect, Color Color, int Level = 1) : BoxAnnotation(Rect)
{
    public static readonly double[] Zooms = [1.5, 2, 3];

    private static readonly Brush Paper = Brush(Colors.White);

    /// <summary>Fora da imagem não há o que ampliar.</summary>
    public override bool GrowsCanvas => false;

    public double Zoom => Zooms[Math.Clamp(Level, 0, Zooms.Length - 1)];

    /// <summary>A borda acompanha o tamanho da lupa (de 2 a 8 px).</summary>
    public double Border => Math.Clamp(Math.Min(Rect.Width, Rect.Height) / 30, 2, 8);

    public override Rect Bounds
    {
        get
        {
            var bounds = Rect;
            bounds.Inflate(Border / 2, Border / 2);
            return bounds;
        }
    }

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Level = level };

    public override bool HitTest(Point point, double tolerance)
    {
        double rx = Math.Max(1, Rect.Width / 2), ry = Math.Max(1, Rect.Height / 2);
        var dx = (point.X - (Rect.X + rx)) / (rx + tolerance);
        var dy = (point.Y - (Rect.Y + ry)) / (ry + tolerance);
        return dx * dx + dy * dy <= 1;
    }

    /// <summary>Só a borda (como a elipse): com a ferramenta, clicar dentro de uma lupa faz outra.</summary>
    public override bool HitStroke(Point point, double tolerance)
    {
        double rx = Math.Max(1, Rect.Width / 2), ry = Math.Max(1, Rect.Height / 2);
        var dx = (point.X - (Rect.X + rx)) / rx;
        var dy = (point.Y - (Rect.Y + ry)) / ry;
        var off = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - 1) * Math.Min(rx, ry);
        return off <= Border / 2 + tolerance;
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        if (Rect.Width < 1 || Rect.Height < 1)
            return;
        var center = new Point(Rect.X + Rect.Width / 2, Rect.Y + Rect.Height / 2);
        var lens = new EllipseGeometry(center, Rect.Width / 2, Rect.Height / 2);
        lens.Freeze();
        dc.PushClip(lens);
        dc.DrawRectangle(Paper, null, Rect); // onde a imagem acaba (perto da borda), branco
        var group = new DrawingGroup { Transform = new ScaleTransform(Zoom, Zoom, center.X, center.Y) };
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
        using (var inner = group.Open())
            inner.DrawImage(image.Bitmap, new Rect(0, 0, image.Width, image.Height));
        dc.DrawDrawing(group);
        dc.Pop();
        dc.DrawEllipse(null, Stroke(Color, Border), center, Rect.Width / 2, Rect.Height / 2);
    }
}

/// <summary>Como a ferramenta do ponteiro desenha a seta.</summary>
internal enum PointerLook
{
    /// <summary>A seta do Windows: branca com contorno preto.</summary>
    White,

    /// <summary>Preta com contorno branco (o esquema "Preto" do Windows).</summary>
    Black,

    /// <summary>Na cor da barra, com contorno branco (para chamar atenção num tutorial).</summary>
    Colored,

    /// <summary>A seta branca com um anel na cor da barra em volta da ponta: "clique aqui".</summary>
    Click,
}

/// <summary>
/// O ponteiro do mouse por cima da imagem. Feito pela ferramenta (U), é uma seta desenhada (<paramref name="Look"/>)
/// com a ponta no canto de cima à esquerda de <paramref name="Rect"/>; vindo da captura (<paramref name="Image"/>),
/// é o ponteiro de verdade, com a imagem e a posição do instante do atalho (o editor liga e desliga). Move e muda de
/// tamanho pelos cantos (mantém a proporção); a cor só vale na seta colorida e no anel do clique. Girar ou espelhar a
/// imagem leva o ponteiro junto, mas ele continua de pé, como na tela.
/// </summary>
internal sealed record PointerAnnotation(Rect Rect, PointerLook Look, Color Color, BitmapSource? Image = null) : BoxAnnotation(Rect)
{
    /// <summary>As alturas da seta desenhada nos três tamanhos da barra (a do Windows a 100% tem uns 20 px).</summary>
    public static readonly double[] Heights = [22, 32, 46];

    /// <summary>O ponteiro da captura cresce por estes fatores nos tamanhos da barra.</summary>
    public static readonly double[] ImageScales = [1, 1.5, 2];

    // A seta em unidades: a ponta em (0, 0) e 20 de altura, com o contorno (1 unidade) dentro da caixa (Margin).
    private const double Margin = 0.6;
    private const double UnitWidth = 12.2 + 2 * Margin;
    private const double UnitHeight = 18.6 + 2 * Margin;

    private static readonly Geometry Arrow = MakeArrow();

    /// <summary>É o ponteiro de verdade, gravado na captura.</summary>
    public bool Captured => Image is not null;

    /// <summary>O da captura fica cortado na borda da imagem, como estava na tela (perto da borda, não aumenta a tela).</summary>
    public override bool GrowsCanvas => !Captured;

    /// <summary>A seta desenhada com a ponta em <paramref name="tip"/>, no tamanho do nível da barra.</summary>
    public static PointerAnnotation At(Point tip, PointerLook look, Color color, int level)
    {
        var height = Heights[Math.Clamp(level, 0, Heights.Length - 1)];
        var scale = height / UnitHeight;
        return new PointerAnnotation(new Rect(tip.X - Margin * scale, tip.Y - Margin * scale, UnitWidth * scale, height), look, color);
    }

    /// <summary>O ponteiro gravado na captura, no lugar dele.</summary>
    public static PointerAnnotation From(Visor.Capture.PointerShot shot) =>
        new(new Rect(shot.X, shot.Y, shot.Width, shot.Height), PointerLook.White, EditorPalette.Swatches[0], shot.Image);

    /// <summary>Onde fica a ponta (o ponto do clique) da seta desenhada.</summary>
    public Point Tip => new(Rect.X + Margin * Rect.Width / UnitWidth, Rect.Y + Margin * Rect.Height / UnitHeight);

    /// <summary>O anel do clique em volta da ponta: centro e raio.</summary>
    private (Point Center, double Radius, double Thickness) Ring => (Tip, Rect.Height * 0.42, Math.Max(1.5, Rect.Height * 0.07));

    public override Rect Bounds
    {
        get
        {
            if (Image is not null || Look != PointerLook.Click)
                return Rect;
            var (center, radius, thickness) = Ring;
            var outer = radius + thickness / 2;
            var bounds = Rect;
            bounds.Union(new Rect(center.X - outer, center.Y - outer, 2 * outer, 2 * outer));
            return bounds;
        }
    }

    public override Annotation Map(Matrix m)
    {
        // Continua de pé: o canto da ponta vai para onde a imagem levou a ponta, e o tamanho acompanha a escala.
        var scale = Scale(m);
        var corner = m.Transform(Rect.TopLeft);
        return this with { Rect = new Rect(corner, new Size(Rect.Width * scale, Rect.Height * scale)) };
    }

    /// <summary>O ponteiro da captura é uma imagem: a cor da barra não muda ele.</summary>
    public override Annotation WithColor(Color color) => Captured ? this : this with { Color = color };

    public override Annotation WithSize(int level)
    {
        level = Math.Clamp(level, 0, Heights.Length - 1);
        var height = Image is { } image ? image.PixelHeight * ImageScales[level] : Heights[level];
        var scale = height / Rect.Height;
        return this with { Rect = new Rect(Rect.X, Rect.Y, Rect.Width * scale, height) };
    }

    /// <summary>O nível da barra mais perto do tamanho de agora.</summary>
    public int Level
    {
        get
        {
            double[] sizes = Image is { } image ? [.. ImageScales.Select(s => s * image.PixelHeight)] : Heights;
            var best = 0;
            for (var i = 1; i < sizes.Length; i++)
                if (Math.Abs(sizes[i] - Rect.Height) < Math.Abs(sizes[best] - Rect.Height))
                    best = i;
            return best;
        }
    }

    /// <summary>Pequeno como é, o ponteiro pega o clique pela caixa inteira (com qualquer ferramenta, clicar nele move).</summary>
    public override bool HitStroke(Point point, double tolerance) => HitTest(point, tolerance);

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        if (Rect.Width < 1 || Rect.Height < 1)
            return;
        if (Image is { } picture)
        {
            if (Math.Abs(Rect.Width - picture.PixelWidth) < 0.5 && Math.Abs(Rect.Height - picture.PixelHeight) < 0.5)
            {
                dc.DrawImage(picture, Rect); // no tamanho de verdade: pixel a pixel
                return;
            }
            var group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
            using (var inner = group.Open())
                inner.DrawImage(picture, Rect);
            dc.DrawDrawing(group);
            return;
        }
        if (Look == PointerLook.Click)
        {
            var (center, radius, thickness) = Ring;
            dc.DrawEllipse(Brush(Color.FromArgb(0x48, Color.R, Color.G, Color.B)), Stroke(Color, thickness), center, radius, radius);
        }
        var (fill, edge) = Look switch
        {
            PointerLook.Black => (Colors.Black, Colors.White),
            PointerLook.Colored => (Color, Colors.White),
            _ => (Colors.White, Colors.Black),
        };
        double sx = Rect.Width / UnitWidth, sy = Rect.Height / UnitHeight;
        // Uma sombra leve, como a do ponteiro do Windows 11: três camadas um pouco deslocadas.
        var shadow = Brush(Color.FromArgb(0x1C, 0, 0, 0));
        foreach (var (dx, dy) in new[] { (0.35, 0.7), (0.7, 1.2), (1.0, 1.7) })
        {
            dc.PushTransform(new MatrixTransform(sx, 0, 0, sy, Rect.X + (Margin + dx) * sx, Rect.Y + (Margin + dy) * sy));
            dc.DrawGeometry(shadow, null, Arrow);
            dc.Pop();
        }
        var pen = new Pen(Brush(edge), 1) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.PushTransform(new MatrixTransform(sx, 0, 0, sy, Rect.X + Margin * sx, Rect.Y + Margin * sy));
        dc.DrawGeometry(Brush(fill), pen, Arrow);
        dc.Pop();
    }

    /// <summary>A seta clássica do Windows, com a ponta em (0, 0).</summary>
    private static Geometry MakeArrow()
    {
        var geometry = Geometry.Parse("M0,0 L0,16.3 L4,12.6 L6.6,18.6 L9.3,17.4 L6.8,11.6 L12.2,11.6 Z");
        geometry.Freeze();
        return geometry;
    }
}

internal static class Spotlights
{
    private static readonly Brush[] Dims = [FrozenDim(0x55), FrozenDim(0x8C), FrozenDim(0xC4)];

    /// <summary>Escurece <paramref name="area"/> menos a união dos holofotes (cantos arredondados), no nível do mais forte.</summary>
    public static void Render(DrawingContext dc, IEnumerable<Annotation> annotations, Rect area)
    {
        Geometry? holes = null;
        var level = 0;
        foreach (var spotlight in annotations.OfType<SpotlightAnnotation>())
        {
            var hole = new RectangleGeometry(spotlight.Rect, 6, 6);
            holes = holes is null ? hole : Geometry.Combine(holes, hole, GeometryCombineMode.Union, null);
            level = Math.Max(level, spotlight.Level);
        }
        if (holes is not null)
            dc.DrawGeometry(Dims[Math.Clamp(level, 0, Dims.Length - 1)], null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(area), holes));
    }

    private static SolidColorBrush FrozenDim(byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0));
        brush.Freeze();
        return brush;
    }
}

/// <summary>Traço à mão livre (caneta). Os pontos já vêm simplificados; o desenho passa curvas suaves por eles.</summary>
internal sealed record FreehandAnnotation(Point[] Points, Color Color, double Thickness) : Annotation
{
    public override Rect Bounds
    {
        get
        {
            var bounds = new Rect(Points[0], Points[0]);
            foreach (var point in Points)
                bounds.Union(point);
            bounds.Inflate(Thickness / 2, Thickness / 2);
            return bounds;
        }
    }

    public override Annotation Offset(Vector delta) => this with { Points = [.. Points.Select(p => p + delta)] };

    public override Annotation Map(Matrix m) => this with { Points = [.. Points.Select(m.Transform)], Thickness = Thickness * Scale(m) };

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { Thickness = EditorPalette.Stroke[level] };

    public override bool HitTest(Point point, double tolerance)
    {
        var reach = Thickness / 2 + tolerance;
        if (Points.Length == 1)
            return (point - Points[0]).Length <= reach;
        for (var i = 1; i < Points.Length; i++)
        {
            if (Geometry2D.DistanceToSegment(point, Points[i - 1], Points[i]) <= reach)
                return true;
        }
        return false;
    }

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        if (Points.Length == 1)
        {
            dc.DrawEllipse(Brush(Color), null, Points[0], Thickness / 2, Thickness / 2); // um clique é um ponto
            return;
        }
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(Points[0], isFilled: false, isClosed: false);
            // Curvas pelos pontos médios entre os pontos do mouse: sem quinas onde ele mudou de direção.
            for (var i = 1; i < Points.Length - 1; i++)
                ctx.QuadraticBezierTo(Points[i], Points[i] + (Points[i + 1] - Points[i]) / 2, isStroked: true, isSmoothJoin: true);
            ctx.LineTo(Points[^1], isStroked: true, isSmoothJoin: true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, Stroke(Color, Thickness), geometry);
    }
}

/// <summary>Como o texto aparece sobre a imagem.</summary>
internal enum TextLook
{
    /// <summary>Contorno de contraste (branco em letra escura, escuro em letra clara): legível em qualquer fundo.</summary>
    Outline,

    /// <summary>Etiqueta: fundo arredondado na cor escolhida e a letra em contraste.</summary>
    Box,

    /// <summary>Sombra suave embaixo e à direita.</summary>
    Shadow,

    /// <summary>Só a letra, sem nada em volta.</summary>
    Plain,
}

/// <summary>
/// Texto com estilo (contorno, etiqueta, sombra ou simples), fonte e negrito escolhidos na barra do texto.
/// <paramref name="Width"/> é a largura da caixa em pixels da imagem: com ela, as linhas quebram sozinhas entre as
/// palavras (como no PowerPoint); null é a caixa do tamanho do texto, que só quebra no Enter.
/// </summary>
internal sealed record TextAnnotation(
    Point Position,
    string Text,
    Color Color,
    double FontSize,
    TextLook Look = TextLook.Outline,
    string Font = TextAnnotation.DefaultFont,
    bool Bold = true,
    double? Width = null) : Annotation
{
    public const string DefaultFont = "Segoe UI";

    /// <summary>A caixa mais estreita: uma letra larga e meia (menos que isso, cada letra numa linha).</summary>
    public double MinWidth => FontSize * 1.5;

    /// <summary>As fontes da barra do texto (todas vêm com o Windows).</summary>
    public static readonly (string Name, string Label)[] Fonts =
    [
        ("Segoe UI", "Segoe UI"),
        ("Georgia", "Georgia · com serifa"),
        ("Consolas", "Consolas · de código"),
        ("Segoe Print", "Segoe Print · à mão"),
        ("Impact", "Impact · de destaque"),
    ];

    public static readonly FontFamily Family = new(DefaultFont);
    private static readonly Dictionary<(string, bool), Typeface> Faces = [];

    private double Halo => Math.Max(2, FontSize / 7);

    /// <summary>Folga da etiqueta em volta do texto.</summary>
    private Vector Padding => new(FontSize * 0.4, FontSize * 0.14);

    public override Rect Bounds
    {
        get
        {
            var bounds = TextRect(Format());
            switch (Look)
            {
                case TextLook.Outline:
                    bounds.Inflate(Halo, Halo);
                    break;
                case TextLook.Box:
                    bounds.Inflate(Padding.X, Padding.Y);
                    break;
                case TextLook.Shadow:
                    bounds.Width += ShadowOffset.X * 2;
                    bounds.Height += ShadowOffset.Y * 2;
                    break;
            }
            return bounds;
        }
    }

    private Vector ShadowOffset => new(Math.Max(1, FontSize * 0.05), Math.Max(1.5, FontSize * 0.07));

    public override Annotation Offset(Vector delta) => this with { Position = Position + delta };

    public override Annotation Map(Matrix m)
    {
        // O texto continua na horizontal: quem acompanha a imagem é o centro dele.
        var rect = TextRect(Format());
        var size = new Vector(rect.Width, rect.Height);
        var center = m.Transform(Position + size / 2);
        var scale = Scale(m);
        return this with { Position = center - size * scale / 2, FontSize = FontSize * scale, Width = Width * scale };
    }

    public override Annotation WithColor(Color color) => this with { Color = color };

    public override Annotation WithSize(int level) => this with { FontSize = EditorPalette.TextSize[level] };

    public override void Render(DrawingContext dc, ImagePixels image)
    {
        var text = Format();
        var geometry = text.BuildGeometry(Position);
        switch (Look)
        {
            case TextLook.Box:
                var box = TextRect(text);
                box.Inflate(Padding.X, Padding.Y);
                var radius = FontSize * 0.28;
                dc.DrawRoundedRectangle(Brush(Color), null, box, radius, radius);
                dc.DrawGeometry(Brush(ContrastOn(Color)), null, geometry);
                break;
            case TextLook.Shadow:
                // Duas cópias deslocadas e translúcidas fazem uma sombra macia sem efeito de desfoque
                // (que sairia diferente na tela e no arquivo).
                dc.PushTransform(new TranslateTransform(ShadowOffset.X * 1.6, ShadowOffset.Y * 1.6));
                dc.DrawGeometry(Brush(Color.FromArgb(0x30, 0, 0, 0)), null, geometry);
                dc.Pop();
                dc.PushTransform(new TranslateTransform(ShadowOffset.X, ShadowOffset.Y));
                dc.DrawGeometry(Brush(Color.FromArgb(0x70, 0, 0, 0)), null, geometry);
                dc.Pop();
                dc.DrawGeometry(Brush(Color), null, geometry);
                break;
            case TextLook.Plain:
                dc.DrawGeometry(Brush(Color), null, geometry);
                break;
            default:
                dc.DrawGeometry(null, Stroke(ContrastOn(Color), Halo * 2), geometry);
                dc.DrawGeometry(Brush(Color), null, geometry);
                break;
        }
    }

    /// <summary>Branco sobre cores escuras, quase preto sobre cores claras.</summary>
    public static Color ContrastOn(Color color) =>
        0.299 * color.R + 0.587 * color.G + 0.114 * color.B < 140 ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);

    /// <summary>A fonte e o peso como o WPF usa (para a caixa de digitação ficar igual ao resultado).</summary>
    public static Typeface FaceOf(string font, bool bold)
    {
        lock (Faces)
        {
            if (!Faces.TryGetValue((font, bold), out var face))
            {
                face = new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                Faces[(font, bold)] = face;
            }
            return face;
        }
    }

    /// <summary>O retângulo do texto, sem a folga do estilo: com largura, a da caixa (as alças não pulam a cada letra).</summary>
    public Rect TextRect() => TextRect(Format());

    private Rect TextRect(FormattedText text) =>
        new(Position, new Size(Width ?? Math.Max(1, text.WidthIncludingTrailingWhitespace), text.Height));

    /// <summary>A largura que o texto pede sem quebrar (a linha mais comprida), sem contar os espaços do fim.</summary>
    public double NaturalWidth => (Width is null ? this : this with { Width = null }).Format().Width;

    /// <summary>
    /// Até onde vai a linha de um texto sem largura escolhida, em pixels da imagem (2.16.0): umas 45 letras, ou a borda
    /// da imagem, se ela vem antes (<paramref name="room"/> é o que falta até ela). Encostado na borda, um mínimo que
    /// ainda dá para ler: a tela cresce um pouco.
    /// </summary>
    public static double AutoWidth(double fontSize, double room = double.PositiveInfinity) =>
        Math.Min(fontSize * 24, Math.Max(room - fontSize * 0.5, fontSize * 8)); // a folga é a do contorno e da etiqueta

    /// <summary>O texto quebrado em <paramref name="limit"/>, se não tem largura e passa dele; senão, como está.</summary>
    public TextAnnotation WrappedAt(double limit) => Width is null && NaturalWidth > limit ? this with { Width = limit } : this;

    private FormattedText Format()
    {
        var text = new FormattedText(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FaceOf(Font, Bold), FontSize, Brushes.Black, 1.0);
        if (Width is double width)
            text.MaxTextWidth = Math.Max(width, MinWidth); // quebra entre as palavras (uma palavra mais larga quebra no meio)
        return text;
    }
}

/// <summary>Do quadro <paramref name="First"/> ao <paramref name="Last"/> de um GIF animado (contando de 0, os dois incluídos).</summary>
internal readonly record struct FrameSpan(int First, int Last)
{
    public bool Contains(int frame) => frame >= First && frame <= Last;

    /// <summary>
    /// O mesmo trecho depois de apagar quadros: <paramref name="newIndex"/> dá a posição nova de cada quadro antigo
    /// (−1 se saiu). Null se todos os quadros do trecho saíram.
    /// </summary>
    public FrameSpan? Remap(IReadOnlyList<int> newIndex)
    {
        int first = -1, last = -1;
        for (var i = Math.Max(0, First); i <= Math.Min(Last, newIndex.Count - 1); i++)
        {
            if (newIndex[i] < 0)
                continue;
            if (first < 0)
                first = newIndex[i];
            last = newIndex[i];
        }
        return first < 0 ? null : new FrameSpan(first, last);
    }
}
