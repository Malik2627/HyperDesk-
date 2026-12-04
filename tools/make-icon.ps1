# Renders the HyperDesk logo (logo/image.png) as a multi-size .ico.
# Usage: pwsh tools/make-icon.ps1  ->  agent/PhoneBox.Agent/phonebox.ico
Add-Type -AssemblyName System.Drawing
$outDir = Join-Path $PSScriptRoot '..\agent\PhoneBox.Agent'
$out = Join-Path (Resolve-Path -LiteralPath $outDir).Path 'phonebox.ico'
$logoPath = Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\logo\image.png')
$srcBmp = [System.Drawing.Bitmap]::FromFile($logoPath.Path)

# Locate the non-transparent mark bounds so small 16px/32px favicons fill cleanly.
$minX = $srcBmp.Width; $minY = $srcBmp.Height; $maxX = 0; $maxY = 0
for ($y = 0; $y -lt $srcBmp.Height; $y++) {
    for ($x = 0; $x -lt $srcBmp.Width; $x++) {
        if ($srcBmp.GetPixel($x, $y).A -gt 20) {
            if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }; if ($y -gt $maxY) { $maxY = $y }
        }
    }
}
$cropRect = New-Object System.Drawing.Rectangle $minX, $minY, ($maxX - $minX + 1), ($maxY - $minY + 1)

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-Brush([string]$hex) { New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($hex)) }

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    $g.FillPath((New-Brush '#0F1318'), (New-RoundRect 0 0 ($size - 1) ($size - 1) (56 * $s)))
    $pad = $size * 0.15
    $drawSize = $size - ($pad * 2)
    $aspect = $cropRect.Width / [float]$cropRect.Height
    $dw = if ($aspect -ge 1) { $drawSize } else { $drawSize * $aspect }
    $dh = if ($aspect -ge 1) { $drawSize / $aspect } else { $drawSize }
    $dx = ($size - $dw) / 2.0
    $dy = ($size - $dh) / 2.0
    $dstRect = New-Object System.Drawing.RectangleF $dx, $dy, $dw, $dh
    $g.DrawImage($srcBmp, $dstRect, $cropRect, [System.Drawing.GraphicsUnit]::Pixel)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) { , (New-IconPng $sz) }
$srcBmp.Dispose()

$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $images[$i].Length
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $bw.Write([byte[]]$img) }
$bw.Close()
"icon written: $out ($((Get-Item $out).Length) bytes)"
