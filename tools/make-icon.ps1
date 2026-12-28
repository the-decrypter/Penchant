# Draws assets/penchant.ico from the same nib the taskbar icon uses. Run after build.ps1.
Add-Type -AssemblyName System.Drawing
$draw = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$PSScriptRoot\..\build\Penchant.exe")).GetType('Penchant.Host').GetMethod('DrawNib')
$sizes = 16, 20, 24, 32, 48, 64, 256
$images = foreach ($size in $sizes) {
    $tile = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($tile)
    $g.SmoothingMode = 'AntiAlias'
    $r = [int]($size * 0.22) * 2
    $shape = New-Object Drawing.Drawing2D.GraphicsPath
    $m = $size - $r - 0.5
    $shape.AddArc(0, 0, $r, $r, 180, 90); $shape.AddArc($m, 0, $r, $r, 270, 90); $shape.AddArc($m, $m, $r, $r, 0, 90); $shape.AddArc(0, $m, $r, $r, 90, 90); $shape.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(38, 70, 83))), $shape)
    $n = [int]($size * 0.68)
    $g.DrawImage($draw.Invoke($null, @([int]$n, [Drawing.Color]::FromArgb(244, 241, 232))), [int](($size - $n) / 2), [int](($size - $n) / 2))
    $png = New-Object IO.MemoryStream
    $tile.Save($png, [Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $tile.Save("$PSScriptRoot\..\assets\penchant.png") }
    , $png.ToArray()
}
$out = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\..\assets\penchant.ico"))
$out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $out.Write([byte]($sizes[$i] % 256)); $out.Write([byte]($sizes[$i] % 256)); $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]32)
    $out.Write([uint32]$images[$i].Length); $out.Write([uint32]$offset); $offset += $images[$i].Length
}
$images | ForEach-Object { $out.Write([byte[]]$_) }
$out.Close()
