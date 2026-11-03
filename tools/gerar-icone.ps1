# Gera os ícones do app desenhando com System.Drawing (16 a 256 px):
# - src\Captura\Assets\Captura.ico, o do Visor;
# - src\Captura\Assets\Tipos\<tipo>.ico, um para cada tipo de imagem que abre no Visor: uma folha com a
#   ponta dobrada, uma foto e a etiqueta do formato na cor dele. O Windows mostra esses ícones nos arquivos
#   dos tipos em que o Visor é o app padrão (FileAssociations.Types tem a mesma lista).
# Uso: powershell -ExecutionPolicy Bypass -File tools\gerar-icone.ps1 [-PreviewDir <pasta>]
# Tamanhos pequenos vão como bitmap 32 bits (compatível com tudo); o de 256 px vai como PNG.
param([string]$PreviewDir)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\Captura\Assets\Captura.ico'
$typesDir = Join-Path $PSScriptRoot '..\src\Captura\Assets\Tipos'
$sizes = 16, 20, 24, 32, 40, 48, 64, 256

# Id (nome do arquivo e do ProgId "Captura.<id>"), a etiqueta e a cor de cada tipo.
$types = @(
    @{ Id = 'png'; Label = 'PNG'; Color = '#2563EB' },
    @{ Id = 'jpg'; Label = 'JPG'; Color = '#EA580C' },
    @{ Id = 'gif'; Label = 'GIF'; Color = '#DB2777' },
    @{ Id = 'webp'; Label = 'WEBP'; Color = '#16A34A' },
    @{ Id = 'heic'; Label = 'HEIC'; Color = '#7C3AED' },
    @{ Id = 'heif'; Label = 'HEIF'; Color = '#A21CAF' },
    @{ Id = 'avif'; Label = 'AVIF'; Color = '#0D9488' },
    @{ Id = 'jxl'; Label = 'JXL'; Color = '#CA8A04' },
    @{ Id = 'bmp'; Label = 'BMP'; Color = '#64748B' },
    @{ Id = 'tiff'; Label = 'TIFF'; Color = '#B45309' },
    @{ Id = 'ico'; Label = 'ICO'; Color = '#0891B2' }
)

function P([double]$x, [double]$y) { New-Object System.Drawing.PointF ([single]$x), ([single]$y) }

function New-RoundedPath([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $d = 2 * $r
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc([single]$x, [single]$y, [single]$d, [single]$d, 180, 90)
    $path.AddArc([single]($x + $w - $d), [single]$y, [single]$d, [single]$d, 270, 90)
    $path.AddArc([single]($x + $w - $d), [single]($y + $h - $d), [single]$d, [single]$d, 0, 90)
    $path.AddArc([single]$x, [single]($y + $h - $d), [single]$d, [single]$d, 90, 90)
    $path.CloseFigure()
    return $path
}

# Marcas de seleção (os quatro cantos de um recorte) e o ponto do meio, como num visor de câmera.
function Add-Mark($g, [double]$s, [double]$dx, [double]$dy, $color, [double]$width) {
    $pen = New-Object System.Drawing.Pen $color, ([single]$width)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $a = 8.6 * $s + $dx; $b = 23.4 * $s + $dx; $c = 8.6 * $s + $dy; $e = 23.4 * $s + $dy; $l = 5.4 * $s
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P $a ($c + $l)), (P $a $c), (P ($a + $l) $c)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P ($b - $l) $c), (P $b $c), (P $b ($c + $l))))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P $b ($e - $l)), (P $b $e), (P ($b - $l) $e)))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@((P ($a + $l) $e), (P $a $e), (P $a ($e - $l))))
    $r = [Math]::Max(1.25, 2.5 * $s)
    $brush = New-Object System.Drawing.SolidBrush $color
    $g.FillEllipse($brush, [single](16 * $s - $r + $dx), [single](16 * $s - $r + $dy), [single](2 * $r), [single](2 * $r))
    $pen.Dispose(); $brush.Dispose()
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.CompositingQuality = 'HighQuality'
    $s = $size / 32.0

    # Fundo: quadrado bem arredondado (como os ícones do Windows 11), degradê do azul ao violeta.
    $m = [Math]::Max(0.5, 1 * $s); $w = $size - 2 * $m
    $path = New-RoundedPath $m $m $w $w ($w * 0.25)
    $rect = New-Object System.Drawing.RectangleF ([single]$m), ([single]$m), ([single]$w), ([single]$w)
    $from = [System.Drawing.Color]::FromArgb(255, 72, 118, 255)
    $to = [System.Drawing.Color]::FromArgb(255, 139, 61, 245)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $from, $to, 50
    $g.FillPath($brush, $path)

    if ($size -ge 24) {
        # Brilho suave na metade de cima e um pouco de sombra embaixo: dá volume sem desenho a mais.
        $g.SetClip($path)
        $top = New-Object System.Drawing.RectangleF ([single]$m), ([single]$m), ([single]$w), ([single]($w * 0.55))
        $shine = New-Object System.Drawing.Drawing2D.LinearGradientBrush $top, ([System.Drawing.Color]::FromArgb(56, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90
        $g.FillRectangle($shine, $top)
        $low = New-Object System.Drawing.RectangleF ([single]$m), ([single]($m + $w * 0.6)), ([single]$w), ([single]($w * 0.4))
        $shade = New-Object System.Drawing.Drawing2D.LinearGradientBrush $low, ([System.Drawing.Color]::FromArgb(0, 20, 0, 60)), ([System.Drawing.Color]::FromArgb(50, 20, 0, 60)), 90
        $g.FillRectangle($shade, $low)
        $g.ResetClip()
        $shine.Dispose(); $shade.Dispose()
        # Borda clara bem fina (some no fundo escuro sem ela).
        $rim = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(70, 255, 255, 255)), ([single][Math]::Max(1, 0.6 * $s))
        $inner = New-RoundedPath ($m + 0.3 * $s) ($m + 0.3 * $s) ($w - 0.6 * $s) ($w - 0.6 * $s) ($w * 0.24)
        $g.DrawPath($rim, $inner)
        $rim.Dispose(); $inner.Dispose()
    }

    $stroke = [Math]::Max(1.7, 2.5 * $s)
    if ($size -ge 32) {
        # Sombra da marca, um pouco para baixo.
        Add-Mark $g $s 0 (0.7 * $s) ([System.Drawing.Color]::FromArgb(70, 30, 10, 80)) $stroke
    }
    Add-Mark $g $s 0 0 ([System.Drawing.Color]::White) $stroke

    $brush.Dispose(); $path.Dispose(); $g.Dispose()
    return $bmp
}

# O texto da etiqueta como desenho, encolhido para caber em largura × altura e centrado em (cx, cy).
function Add-Label($g, [string]$text, [double]$cx, [double]$cy, [double]$maxWidth, [double]$maxHeight) {
    $family = New-Object System.Drawing.FontFamily 'Segoe UI'
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddString($text, $family, [int][System.Drawing.FontStyle]::Bold, [single]100, (P 0 0), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $path.GetBounds()
    $scale = [Math]::Min($maxWidth / $b.Width, $maxHeight / $b.Height)
    $matrix = New-Object System.Drawing.Drawing2D.Matrix
    $matrix.Translate([single]($cx - ($b.X + $b.Width / 2) * $scale), [single]($cy - ($b.Y + $b.Height / 2) * $scale))
    $matrix.Scale([single]$scale, [single]$scale)
    $path.Transform($matrix)
    $g.FillPath([System.Drawing.Brushes]::White, $path)
    $matrix.Dispose(); $path.Dispose(); $family.Dispose()
}

function New-TypeBitmap([int]$size, $type) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.CompositingQuality = 'HighQuality'
    $s = $size / 32.0
    $color = [System.Drawing.ColorTranslator]::FromHtml($type.Color)

    # Folha de 22 × 29 no quadro de 32, com a ponta de cima à direita dobrada.
    $left = 5 * $s; $top = 1.5 * $s; $right = 27 * $s; $bottom = 30.5 * $s; $fold = 7 * $s; $r = 2 * $s
    $page = New-Object System.Drawing.Drawing2D.GraphicsPath
    $page.AddLine((P ($left + $r) $top), (P ($right - $fold) $top))
    $page.AddLine((P ($right - $fold) $top), (P $right ($top + $fold)))
    $page.AddLine((P $right ($top + $fold)), (P $right ($bottom - $r)))
    $page.AddArc([single]($right - 2 * $r), [single]($bottom - 2 * $r), [single](2 * $r), [single](2 * $r), 0, 90)
    $page.AddArc([single]$left, [single]($bottom - 2 * $r), [single](2 * $r), [single](2 * $r), 90, 90)
    $page.AddArc([single]$left, [single]$top, [single](2 * $r), [single](2 * $r), 180, 90)
    $page.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $page)
    $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 148, 163, 184)), ([single][Math]::Max(1, 0.8 * $s))
    $edge.LineJoin = 'Round'
    $g.DrawPath($edge, $page)

    # A ponta dobrada, um pouco mais escura.
    $flap = New-Object System.Drawing.Drawing2D.GraphicsPath
    $flap.AddPolygon([System.Drawing.PointF[]]@((P ($right - $fold) $top), (P ($right - $fold) ($top + $fold - $r)), (P ($right - $fold + $r) ($top + $fold)), (P $right ($top + $fold))))
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 226, 232, 240))), $flap)
    $g.DrawPath($edge, $flap)

    if ($size -ge 24) {
        # A foto: sol e dois morros na cor do tipo (o de trás mais claro).
        $soft = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(110, $color))
        $full = New-Object System.Drawing.SolidBrush $color
        $g.FillEllipse($soft, [single](9.6 * $s), [single](7.2 * $s), [single](3.6 * $s), [single](3.6 * $s))
        $g.FillPolygon($soft, [System.Drawing.PointF[]]@((P (13 * $s) (17 * $s)), (P (18.4 * $s) (10.4 * $s)), (P (23.6 * $s) (17 * $s))))
        $g.FillPolygon($full, [System.Drawing.PointF[]]@((P (8.4 * $s) (17 * $s)), (P (12.6 * $s) (11.8 * $s)), (P (17.2 * $s) (17 * $s))))
        $soft.Dispose(); $full.Dispose()
        $band = New-RoundedPath (2.5 * $s) (18.6 * $s) (27 * $s) (9 * $s) (2 * $s)
        $labelTop = 18.6 * $s; $labelHeight = 9 * $s
    } else {
        # Pequeno demais para a foto: a etiqueta ocupa mais da folha.
        $band = New-RoundedPath (2.5 * $s) (13 * $s) (27 * $s) (14 * $s) (2.5 * $s)
        $labelTop = 13 * $s; $labelHeight = 14 * $s
    }
    $g.FillPath((New-Object System.Drawing.SolidBrush $color), $band)
    Add-Label $g $type.Label (16 * $s) ($labelTop + $labelHeight / 2) (23 * $s) ($labelHeight * 0.56)

    $edge.Dispose(); $page.Dispose(); $flap.Dispose(); $band.Dispose(); $g.Dispose()
    return $bmp
}

# Entrada de ícone em formato bitmap: BITMAPINFOHEADER (altura dobrada) + pixels BGRA de baixo
# para cima + máscara AND vazia (a transparência vem do canal alfa).
function Get-DibBytes($bmp) {
    $size = $bmp.Width
    $rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $data = $bmp.LockBits($rect, 'ReadOnly', ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $size)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskRow = [int][Math]::Floor(($size + 31) / 32) * 4
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int]40); $bw.Write([int]$size); $bw.Write([int]($size * 2))
    $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
    $bw.Write([int]($size * $size * 4 + $maskRow * $size))
    $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
    for ($y = $size - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $stride, $size * 4) }
    $bw.Write((New-Object byte[] ($maskRow * $size)))
    $bw.Flush()
    return , $ms.ToArray()
}

# Desenha cada tamanho com $draw e grava o .ico (e as prévias, com -PreviewDir).
function Save-Icon([scriptblock]$draw, [string]$path, [string]$preview) {
    $entries = New-Object 'System.Collections.Generic.List[byte[]]'
    foreach ($size in $sizes) {
        $bmp = & $draw $size
        if ($PreviewDir) {
            New-Item -ItemType Directory -Force $PreviewDir | Out-Null
            $bmp.Save((Join-Path $PreviewDir "$preview-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        if ($size -ge 256) {
            $png = New-Object System.IO.MemoryStream
            $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
            $entries.Add($png.ToArray())
        } else {
            $entries.Add((Get-DibBytes $bmp))
        }
        $bmp.Dispose()
    }

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
        $len = $entries[$i].Length
        $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$len); $bw.Write([int]$offset)
        $offset += $len
    }
    foreach ($e in $entries) { $bw.Write($e) }
    $bw.Flush()

    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [System.IO.File]::WriteAllBytes($path, $ms.ToArray())
    Write-Host "Ícone gerado: $((Resolve-Path $path).Path) ($($ms.Length) bytes)"
}

Save-Icon { param($size) New-IconBitmap $size } $out 'icone'
foreach ($type in $types) {
    Save-Icon { param($size) New-TypeBitmap $size $type } (Join-Path $typesDir "$($type.Id).ico") "tipo-$($type.Id)"
}
