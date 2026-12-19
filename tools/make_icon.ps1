# Makes HDE's icon from its mark (src/Core/Huma.Core/Themes/Logo.xaml, which HDE itself shows too)
# at the standard Windows icon sizes and packs them into src/Huma/Assets/huma.ico.
# Also makes the logos of the Command Palette extension's package (src/Huma.CommandPalette/Assets).
#   powershell -STA -File tools/make_icon.ps1
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\src\Huma\Assets\huma.ico'),
    [string]$Logos = (Join-Path $PSScriptRoot '..\src\Huma.CommandPalette\Assets')
)

Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$stream = [System.IO.File]::OpenRead((Join-Path $PSScriptRoot '..\src\Core\Huma.Core\Themes\Logo.xaml'))
$mark = [System.Windows.Markup.XamlReader]::Load($stream)
$stream.Dispose()

function New-IconPng([int]$size) {
    # Small: bolder and to the edges, so the H is still one.
    $drawing = if ($size -le 24) { $mark['Huma.Logo.Small'] } else { $mark['Huma.Logo'] }
    $visual = New-Object System.Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $context.PushTransform((New-Object System.Windows.Media.ScaleTransform ($size / 256), ($size / 256)))
    $context.DrawDrawing($drawing)
    $context.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $ms = New-Object System.IO.MemoryStream
    $encoder.Save($ms)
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
