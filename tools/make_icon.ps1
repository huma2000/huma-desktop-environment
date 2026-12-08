# Draws the Jardines icon (four rounded squares, two greens and two blues, like little garden
# beds) at the standard Windows icon sizes and packs them into src/Huma/Assets/huma.ico.
# Also draws the logos of the Command Palette extension's package (src/Modules/Jardines/Jardines.CommandPalette/Assets).
#   powershell -File tools/make_icon.ps1
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\src\Huma\Assets\huma.ico'),
    [string]$Logos = (Join-Path $PSScriptRoot '..\src\Modules\Jardines\Jardines.CommandPalette\Assets')
)

Add-Type -AssemblyName System.Drawing

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Max(1, [Math]::Min($r * 2, [Math]::Min($w, $h)))
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $margin = [Math]::Max(1, [Math]::Round($size * 0.06))
    $gap = [Math]::Max(1, [Math]::Round($size * 0.08))
    $cell = ($size - 2 * $margin - $gap) / 2
    $radius = if ($size -le 16) { 1 } else { $cell * 0.22 }
    $blue = [System.Drawing.Color]::FromArgb(74, 144, 226)
    $green = [System.Drawing.Color]::FromArgb(96, 190, 120)
    $cells = @(
        @($margin, $margin, $blue), @(($margin + $cell + $gap), $margin, $green),
        @($margin, ($margin + $cell + $gap), $green), @(($margin + $cell + $gap), ($margin + $cell + $gap), $blue)
    )
    foreach ($c in $cells) {
        $path = New-RoundedRect $c[0] $c[1] $cell $cell $radius
        $brush = New-Object System.Drawing.SolidBrush $c[2]
        $g.FillPath($brush, $path)
        if ($size -ge 32) {
            # a lighter top edge, so the beds read as raised
            $shine = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(45, 255, 255, 255))
            $g.SetClip($path)
            $g.FillRectangle($shine, $c[0], $c[1], $cell, $cell * 0.35)
            $g.ResetClip()
            $shine.Dispose()
        }
        $brush.Dispose(); $path.Dispose()
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$images = foreach ($s in $sizes) { ,(New-IconPng $s) }

# ICO file: header, one directory entry per image, then the PNG data.
$buffer = [System.IO.MemoryStream]::new()
$w = [System.IO.BinaryWriter]::new($buffer)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $data = $images[$i]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))  # width (0 means 256)
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))  # height
    $w.Write([byte]0); $w.Write([byte]0)                   # colors, reserved
    $w.Write([UInt16]1); $w.Write([UInt16]32)              # planes, bits per pixel
    $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $w.Write($data) }
$w.Flush()

New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null
[System.IO.File]::WriteAllBytes($Out, $buffer.ToArray())
"Wrote $Out ($($sizes.Count) sizes, $($buffer.Length) bytes)"

# The extension package's logos: the sizes its manifest names (at 200% scale), and the store logo.
New-Item -ItemType Directory -Force -Path $Logos | Out-Null
$logoSizes = [ordered]@{ 'Square44x44Logo.png' = 88; 'Square150x150Logo.png' = 300; 'StoreLogo.png' = 50 }
foreach ($name in $logoSizes.Keys) {
    [System.IO.File]::WriteAllBytes((Join-Path $Logos $name), (New-IconPng $logoSizes[$name]))
}
"Wrote $($logoSizes.Count) logos to $Logos"
