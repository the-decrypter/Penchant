# Builds Penchant with the C# compiler that is part of Windows. Nothing to install.
#   .\build.ps1              app and tests
#   .\build.ps1 -Installer   also the setup file (needs Inno Setup 6)
param([switch]$Installer, [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = (Get-Content VERSION).Trim()
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$references = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.Xaml.dll',
    'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\UIAutomationTypes.dll', 'WPF\UIAutomationClient.dll', 'WPF\System.Speech.dll' | ForEach-Object { "/r:$framework\$_" }
$resources = '/resource:src\Tablets\tablets.json,tablets.json', '/resource:src\Ui\Theme.xaml,Theme.xaml', '/resource:src\Ui\words.txt,words.txt'

New-Item -ItemType Directory -Force build | Out-Null
Set-Content build\Version.cs "[assembly: System.Reflection.AssemblyVersion(`"$version.0`")] [assembly: System.Reflection.AssemblyFileVersion(`"$version.0`")]"
$sources = (Get-ChildItem src -Recurse -Filter *.cs).FullName + (Resolve-Path build\Version.cs).Path

function Invoke-Compiler {
    & "$framework\csc.exe" /nologo /platform:x64 /optimize+ /warn:4 /warnaserror+ /utf8output @args
    if ($LASTEXITCODE) { throw 'Build failed' }
}

Invoke-Compiler /target:winexe /out:build\Penchant.exe /win32icon:assets\penchant.ico /win32manifest:src\app.manifest @references @resources @sources
if (-not $SkipTests) {
    Invoke-Compiler /target:exe /main:Penchant.Tests.Runner /out:build\Tests.exe @references @resources @sources (Get-ChildItem tests -Filter *.cs).FullName
    & .\build\Tests.exe
    if ($LASTEXITCODE) { throw 'Tests failed' }
}

if ($Installer) {
    $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe', "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 is not installed: https://jrsoftware.org/isinfo.php' }
    & $iscc /Qp "/DVersion=$version" installer\penchant.iss
    if ($LASTEXITCODE) { throw 'Installer failed' }
}
