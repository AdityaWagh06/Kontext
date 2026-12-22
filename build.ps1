# Builds Kontext.exe and dist\KontextSetup.exe with the C# compiler that ships with Windows. Nothing to install.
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
& "$fw\csc.exe" $common $refs $res "/res:$root\kontext.ico,kontext.ico" "/win32icon:$root\kontext.ico" /target:winexe "/out:$root\Kontext.exe" "$root\src\Version.cs" "$root\src\Core.cs" "$root\src\Native.cs" "$root\src\Visuals.cs" "$root\src\App.cs"
if ($LASTEXITCODE) { Write-Host 'Build failed. If Kontext is running, choose Exit in its tray menu first.'; exit 1 }
New-Item -ItemType Directory -Force "$root\dist" | Out-Null
$setup = "$root\dist\KontextSetup.exe"
& "$fw\csc.exe" $common $refs /r:Microsoft.CSharp.dll "/res:$root\Kontext.exe,Kontext.exe" "/res:$root\src\Setup.xaml,Setup.xaml" "/win32icon:$root\kontext.ico" /target:winexe "/out:$setup" "$root\src\Version.cs" "$root\src\Setup.cs"
if ($LASTEXITCODE) { exit 1 }

# The setup file goes to other people. Stop if anything from the personal data file is inside it.
if (Test-Path "$root\data\context.json") {
    $bytes = [IO.File]::ReadAllBytes($setup)
    $inside = [Text.Encoding]::GetEncoding(28591).GetString($bytes).Replace("`0", '')
    $data = [IO.File]::ReadAllText("$root\data\context.json") | ConvertFrom-Json
    $leaks = $data.entries | Where-Object { $_.category -in 'Email', 'Phone', 'Name & personal', 'Address', 'Links' -and "$($_.text)".Length -ge 5 -and $inside.IndexOf($_.text, [StringComparison]::OrdinalIgnoreCase) -ge 0 }
    if ($leaks) { Remove-Item $setup; Write-Host "Personal data found in the setup file, so it was deleted: $($leaks.title -join ', ')"; exit 1 }
}
Write-Host "Built $root\Kontext.exe and $setup"
