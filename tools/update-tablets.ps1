# Rebuilds src/Tablets/tablets.json from a checkout of OpenTabletDriver.
#   git clone --depth 1 https://github.com/OpenTabletDriver/OpenTabletDriver ..\OpenTabletDriver
#   .\tools\update-tablets.ps1 ..\OpenTabletDriver
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'

function Convert-Identifier($id, $attributes, [bool]$aux) {
    $o = [ordered]@{ Vid = $id.VendorID; Pid = $id.ProductID; Format = $id.ReportParser.Split('.')[-1] }
    if ($id.InputReportLength) { $o.In = $id.InputReportLength }
    if ($id.OutputReportLength) { $o.Out = $id.OutputReportLength }
    if ($id.FeatureInitReport) { $o.Feature = @($id.FeatureInitReport) }
    if ($id.OutputInitReport) { $o.Output = @($id.OutputInitReport) }
    if ($id.InitializationStrings) { $o.Wake = @($id.InitializationStrings) }
    if ($id.DeviceStrings) { $o.Strings = $id.DeviceStrings }
    $interface = if ($id.Attributes.Interface) { $id.Attributes.Interface } else { $attributes.Interface }
    if ($interface) { $o.Interface = [int]$interface }
    if ($attributes.FeatureInitDelayMs) { $o.Delay = [int]$attributes.FeatureInitDelayMs }
    if ($aux) { $o.ButtonsOnly = $true }
    $o
}

$tablets = foreach ($file in Get-ChildItem "$Source\OpenTabletDriver.Configurations\Configurations" -Recurse -Filter *.json | Sort-Object FullName) {
    $t = Get-Content $file.FullName -Raw | ConvertFrom-Json
    $s = $t.Specifications
    [ordered]@{
        Name = $t.Name
        Width = $s.Digitizer.Width; Height = $s.Digitizer.Height; MaxX = $s.Digitizer.MaxX; MaxY = $s.Digitizer.MaxY
        MaxPressure = $s.Pen.MaxPressure; PenButtons = [int]$s.Pen.ButtonCount; Buttons = [int]$s.AuxiliaryButtons.ButtonCount
        Wheels = @($s.Wheels | Where-Object { $_ }).Count
        Ids = @(@($t.DigitizerIdentifiers | ForEach-Object { Convert-Identifier $_ $t.Attributes $false }) + @($t.AuxiliaryDeviceIdentifiers | Where-Object { $_ } | ForEach-Object { Convert-Identifier $_ $t.Attributes $true }))
    }
}
# One tablet per line keeps diffs readable.
$lines = $tablets | ForEach-Object { '  ' + ($_ | ConvertTo-Json -Depth 8 -Compress) }
$text = "[`n" + ($lines -join ",`n") + "`n]`n"
[IO.File]::WriteAllText("$PSScriptRoot\..\src\Tablets\tablets.json", $text)
"$(@($tablets).Count) tablets"
