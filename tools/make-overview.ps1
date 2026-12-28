# Puts the README picture together from build\Tests.exe --screens build\screens
Add-Type -AssemblyName System.Drawing
$in = "$PSScriptRoot\..\build\screens"
New-Item -ItemType Directory -Force "$PSScriptRoot\..\docs\images" | Out-Null
$bitmap = New-Object Drawing.Bitmap 2000, 1140
$g = [Drawing.Graphics]::FromImage($bitmap)
$g.InterpolationMode = 'HighQualityBicubic'
$g.Clear([Drawing.Color]::FromArgb(38, 70, 83))
function Add-Picture($name, $x, $y, $width) {
    $picture = [Drawing.Image]::FromFile("$in\$name.png")
    $g.DrawImage($picture, $x, $y, $width, [int]($width * $picture.Height / $picture.Width))
    $picture.Dispose()
}
Add-Picture 'panel-home' 80 80 600
Add-Picture 'setup-5' 760 80 860
Add-Picture 'circle-menu' 1420 580 500
Add-Picture 'panel-buttons' 760 740 560
$bitmap.Save("$PSScriptRoot\..\docs\images\overview.png")
