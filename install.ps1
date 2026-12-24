# Installs Plain Files for the current user, with Desktop and Start menu shortcuts.
# Run build.ps1 first. Use -Remove to uninstall (your files are never touched).
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Plain Files'
$links = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Plain Files.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'Plain Files.lnk')
)

$files = 'PlainFiles.exe', 'PlainFiles.exe.config', 'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll', 'WebView2Loader.dll', 'LICENSE.txt', 'NOTICE.txt'

if ($Remove) {
    foreach ($f in $links + ($files | ForEach-Object { "$target\$_" })) {
        if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f }
    }
    if ((Test-Path $target) -and -not (Get-ChildItem $target -Force)) { Remove-Item $target }
    Write-Host 'Plain Files was removed.'
    return
}

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item ($files | ForEach-Object { "$PSScriptRoot\dist\$_" }) $target -Force
$shell = New-Object -ComObject WScript.Shell
foreach ($link in $links) {
    $s = $shell.CreateShortcut($link)
    $s.TargetPath = "$target\PlainFiles.exe"
    $s.WorkingDirectory = $target
    $s.Description = 'A simple, friendly file manager'
    $s.Save()
}
Write-Host "Installed to $target"
