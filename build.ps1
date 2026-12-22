# Builds Kontext.exe with the C# compiler that ships with Windows. Nothing to install.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$common = '/nologo', '/codepage:65001', '/optimize+', '/platform:x64', '/warn:3', '/r:System.Web.Extensions.dll'
if ($Test) {
    $exe = Join-Path ([IO.Path]::GetTempPath()) 'kontext-tests.exe'
    & "$fw\csc.exe" $common /target:exe "/out:$exe" "$root\src\Core.cs" "$root\tests\Tests.cs"
    if ($LASTEXITCODE) { exit 1 }
    & $exe "$root\data\context.json" "$root\..\resume\main.tex"
    exit $LASTEXITCODE
}
$refs = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'UIAutomationClient', 'UIAutomationTypes' | ForEach-Object { "/r:$fw\WPF\$_.dll" }
$refs += '/r:System.Xaml.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:Accessibility.dll'
$res = 'Theme.xaml', 'Hub.xaml', 'Popup.xaml', 'Bar.xaml' | ForEach-Object { "/res:$root\src\$_,$_" }
& "$fw\csc.exe" $common $refs $res "/res:$root\kontext.ico,kontext.ico" "/win32icon:$root\kontext.ico" /target:winexe "/out:$root\Kontext.exe" "$root\src\Core.cs" "$root\src\Native.cs" "$root\src\Visuals.cs" "$root\src\App.cs"
if ($LASTEXITCODE) { Write-Host 'Build failed. If Kontext is running, choose Exit in its tray menu first.'; exit 1 }
Write-Host "Built $root\Kontext.exe"
