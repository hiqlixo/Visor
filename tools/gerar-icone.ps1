# Gera src\Captura\Assets\Captura.ico (16 a 256 px) desenhando o ícone com System.Drawing.
# Uso: powershell -ExecutionPolicy Bypass -File tools\gerar-icone.ps1 [-PreviewDir <pasta>]
# Tamanhos pequenos vão como bitmap 32 bits (compatível com tudo); o de 256 px vai como PNG.
param([string]$PreviewDir)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\Captura\Assets\Captura.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 256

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

$entries = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    if ($PreviewDir) {
        New-Item -ItemType Directory -Force $PreviewDir | Out-Null
        $bmp.Save((Join-Path $PreviewDir "icone-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png)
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

New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
[System.IO.File]::WriteAllBytes($out, $ms.ToArray())
Write-Host "Ícone gerado: $((Resolve-Path $out).Path) ($($ms.Length) bytes)"
