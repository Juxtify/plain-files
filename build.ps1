# Builds dist\PlainFiles.exe with the compiler that ships with Windows.
# -Test also runs the file-engine tests.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$webview = Join-Path $root 'lib\webview2'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

# A plain folder icon, drawn here so the project needs no binary files.
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $dist 'app.ico'
$images = foreach ($s in 16, 32, 48, 256) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $u = $s / 32.0
    $dark = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 201, 146, 45))
    $light = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 242, 199, 92))
    $paper = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $g.FillRectangle($dark, 2 * $u, 5 * $u, 12 * $u, 6 * $u)
    $g.FillRectangle($dark, 2 * $u, 8 * $u, 28 * $u, 19 * $u)
    $g.FillRectangle($paper, 5 * $u, 10 * $u, 22 * $u, 10 * $u)
    $g.FillRectangle($light, 2 * $u, 13 * $u, 28 * $u, 15 * $u)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , @($s, $ms.ToArray())
}
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($i in $images) {
    $side = if ($i[0] -ge 256) { 0 } else { $i[0] }
    $w.Write([byte]$side); $w.Write([byte]$side); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i[1].Length); $w.Write([uint32]$offset)
    $offset += $i[1].Length
}
foreach ($i in $images) { $w.Write([byte[]]$i[1]) }
$w.Flush()
[System.IO.File]::WriteAllBytes($ico, $out.ToArray())

$core = Get-ChildItem "$root\src\Core\*.cs" | ForEach-Object FullName
$ui = Get-ChildItem "$root\src\UI\*.cs" | ForEach-Object FullName
$refs = @(
    "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
    "$fw\System.Xaml.dll", "$fw\System.Core.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll",
    "$webview\Microsoft.Web.WebView2.Core.dll", "$webview\Microsoft.Web.WebView2.Wpf.dll"
) | ForEach-Object { "/r:$_" }

& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$dist\PlainFiles.exe" "/win32icon:$ico" "/win32manifest:$root\app.manifest" `
    "/resource:$root\src\UI\MainWindow.xaml,MainWindow.xaml" "/resource:$root\src\UI\Theme.xaml,Theme.xaml" @refs @core @ui
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Copy-Item "$root\app.config" "$dist\PlainFiles.exe.config" -Force
Copy-Item "$webview\*" $dist -Force
Write-Host "Built $dist\PlainFiles.exe"

# The single file to hand to other people.
$packed = 'PlainFiles.exe', 'PlainFiles.exe.config', 'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll', 'LICENSE.txt', 'NOTICE.txt' |
    ForEach-Object { "/resource:$dist\$_,$_" }
& "$fw\csc.exe" /nologo /target:winexe /optimize+ "/out:$dist\PlainFiles-Setup.exe" "/win32icon:$ico" "/win32manifest:$root\app.manifest" `
    "/r:$fw\Microsoft.CSharp.dll" "/r:$fw\System.Core.dll" "/r:$fw\System.Windows.Forms.dll" @packed "$root\src\Setup\Setup.cs"
if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
Write-Host "Built $dist\PlainFiles-Setup.exe"

if ($Test) {
    $work = Join-Path $dist 'test'
    New-Item -ItemType Directory -Force $work | Out-Null
    & "$fw\csc.exe" /nologo "/out:$work\coretests.exe" "/r:$fw\System.IO.Compression.dll" "/r:$fw\System.IO.Compression.FileSystem.dll" @core "$root\tests\CoreTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & "$work\coretests.exe" $work
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
