namespace Captura.Editor;

/// <summary>
/// Ajustes rápidos da imagem base, como no XnView: automático (níveis), brilho, contraste,
/// saturação, preto e branco, nitidez e o modo "Documento" (foto de papel vira página branca
/// com texto escuro). Os valores vão de -100 a 100 (nitidez, de 0 a 100); 0 não muda nada.
/// </summary>
internal sealed record Adjustments(
    int Brightness = 0,
    int Contrast = 0,
    int Saturation = 0,
    int Sharpness = 0,
    bool Auto = false,
    bool Gray = false,
    bool Document = false)
{
    public bool IsNeutral => this == new Adjustments();

    /// <summary>A imagem ajustada (outra; a original não muda). Pode rodar fora da thread da interface.</summary>
    public ImagePixels Apply(ImagePixels source)
    {
        int width = source.Width, height = source.Height;
        var bgra = (byte[])source.Bgra.Clone();
        if (Document)
            Paper(bgra, width, height);
        var curve = Curve(Auto && !Document ? Levels(bgra, source.HasAlpha) : (0, 255));
        var factor = Gray || Document ? 0 : 1 + Saturation / 100.0; // 0 = cinza, 1 = igual, 2 = cores fortes
        Parallel.For(0, height, y =>
        {
            for (var i = y * width * 4; i < (y + 1) * width * 4; i += 4)
            {
                int b = curve[bgra[i]], g = curve[bgra[i + 1]], r = curve[bgra[i + 2]];
                if (factor != 1)
                {
                    var gray = (r * 299 + g * 587 + b * 114) / 1000.0;
                    b = Clamp(gray + (b - gray) * factor);
                    g = Clamp(gray + (g - gray) * factor);
                    r = Clamp(gray + (r - gray) * factor);
                }
                bgra[i] = (byte)b;
                bgra[i + 1] = (byte)g;
                bgra[i + 2] = (byte)r;
            }
        });
        if (Sharpness > 0)
            bgra = Sharpen(bgra, width, height, Sharpness / 100.0 * 2);
        return ImagePixels.FromBgra(bgra, width, height, source.HasAlpha);
    }

    /// <summary>
    /// Tabela de cada valor de 0 a 255: estica os níveis de <paramref name="levels"/> para 0–255,
    /// depois o brilho e o contraste (em volta do cinza do meio). O brilho mexe nos tons médios
    /// (gama) e também nas pontas: para cima clareia o preto, para baixo escurece o branco. Só a
    /// gama quase não mudava prints (fundo branco e texto preto já estão nas pontas).
    /// </summary>
    private byte[] Curve((int Black, int White) levels)
    {
        var amount = Brightness / 100.0;
        var gamma = Math.Pow(2, -amount);
        var contrast = Contrast >= 0 ? 1 + Contrast * 0.015 : 1 + Contrast * 0.008;
        var curve = new byte[256];
        for (var v = 0; v < 256; v++)
        {
            var x = Math.Clamp((v - levels.Black) / (double)(levels.White - levels.Black), 0, 1);
            x = Math.Pow(x, gamma);
            x = amount >= 0 ? 1 - (1 - x) * (1 - 0.4 * amount) : x * (1 + 0.4 * amount);
            curve[v] = (byte)Clamp(((x - 0.5) * contrast + 0.5) * 255);
        }
        return curve;
    }

    /// <summary>O "Automático" muda alguma coisa nesta imagem? (Prints quase sempre já vão do preto ao branco.)</summary>
    public static bool AutoChanges(ImagePixels image)
    {
        var (black, white) = Levels(image.Bgra, image.HasAlpha);
        return black > 6 || white < 249;
    }

    /// <summary>"Automático": os tons mais escuro e mais claro de verdade (ignorando 0,5% de cada ponta) viram preto e branco.</summary>
    private static (int Black, int White) Levels(byte[] bgra, bool hasAlpha)
    {
        var histogram = new long[256];
        long total = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            if (hasAlpha && bgra[i + 3] == 0)
                continue;
            histogram[(bgra[i + 2] * 299 + bgra[i + 1] * 587 + bgra[i] * 114) / 1000]++;
            total++;
        }
        var clip = total / 200;
        int black = 0, white = 255;
        for (long seen = 0; black < 255 && (seen += histogram[black]) <= clip; black++)
        {
        }
        for (long seen = 0; white > 0 && (seen += histogram[white]) <= clip; white--)
        {
        }
        return white - black < 16 ? (0, 255) : (black, white); // imagem quase lisa: esticar só faria ruído
    }

    /// <summary>
    /// Modo "Documento": divide cada ponto pela claridade do papel em volta (a sombra da mão e a
    /// luz desigual somem), passa para tons de cinza e deixa o papel branco e a tinta escura.
    /// </summary>
    private static void Paper(byte[] bgra, int width, int height)
    {
        // Grade de blocos com o tom mais claro de cada um: é o papel (a tinta é sempre mais escura).
        var block = Math.Max(8, Math.Max(width, height) / 48);
        int columns = (width + block - 1) / block, rows = (height + block - 1) / block;
        var paper = new double[columns * rows];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var cell = y / block * columns + x / block;
                paper[cell] = Math.Max(paper[cell], Luma(bgra, (y * width + x) * 4));
            }
        }
        // Blocos tomados por um título ou uma figura pegam o papel dos vizinhos; depois suaviza.
        paper = Spread(paper, columns, rows, Math.Max);
        for (var pass = 0; pass < 2; pass++)
            paper = Spread(paper, columns, rows, null);

        Parallel.For(0, height, y =>
        {
            var gy = Math.Clamp((y + 0.5) / block - 0.5, 0, rows - 1);
            int y0 = (int)gy, y1 = Math.Min(y0 + 1, rows - 1);
            var fy = gy - y0;
            for (var x = 0; x < width; x++)
            {
                var gx = Math.Clamp((x + 0.5) / block - 0.5, 0, columns - 1);
                int x0 = (int)gx, x1 = Math.Min(x0 + 1, columns - 1);
                var fx = gx - x0;
                var light = (paper[y0 * columns + x0] * (1 - fx) + paper[y0 * columns + x1] * fx) * (1 - fy)
                    + (paper[y1 * columns + x0] * (1 - fx) + paper[y1 * columns + x1] * fx) * fy;
                var i = (y * width + x) * 4;
                var value = Luma(bgra, i) * 255 / Math.Max(light, 24);
                // Papel (perto de 255) fica branco de vez; o texto escurece.
                var output = (byte)Clamp((value - 50) * 255 / (228 - 50));
                bgra[i] = bgra[i + 1] = bgra[i + 2] = output;
            }
        });
    }

    /// <summary>Cada bloco vira o máximo (ou a média, com <paramref name="combine"/> null) dele com os 8 vizinhos.</summary>
    private static double[] Spread(double[] grid, int columns, int rows, Func<double, double, double>? combine)
    {
        var output = new double[grid.Length];
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                double result = combine is null ? 0 : grid[y * columns + x];
                var count = 0;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= columns || ny >= rows)
                            continue;
                        var value = grid[ny * columns + nx];
                        result = combine is null ? result + value : combine(result, value);
                        count++;
                    }
                }
                output[y * columns + x] = combine is null ? result / count : result;
            }
        }
        return output;
    }

    /// <summary>Máscara de nitidez: cada ponto se afasta da média dos vizinhos (desfoque 3×3) por <paramref name="amount"/>.</summary>
    private static byte[] Sharpen(byte[] bgra, int width, int height, double amount)
    {
        var output = (byte[])bgra.Clone();
        var stride = width * 4;
        Parallel.For(1, height - 1, y =>
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * stride + x * 4;
                for (var c = 0; c < 3; c++)
                {
                    var p = i + c;
                    var blur = (bgra[p - stride - 4] + 2 * bgra[p - stride] + bgra[p - stride + 4]
                        + 2 * bgra[p - 4] + 4 * bgra[p] + 2 * bgra[p + 4]
                        + bgra[p + stride - 4] + 2 * bgra[p + stride] + bgra[p + stride + 4]) / 16.0;
                    output[p] = (byte)Clamp(bgra[p] + (bgra[p] - blur) * amount);
                }
            }
        });
        return output;
    }

    private static double Luma(byte[] bgra, int i) => (bgra[i + 2] * 299 + bgra[i + 1] * 587 + bgra[i] * 114) / 1000.0;

    private static int Clamp(double value) => (int)Math.Clamp(Math.Round(value), 0, 255);
}
