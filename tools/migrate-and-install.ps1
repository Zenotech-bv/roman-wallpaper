# One-off: move the prototype's cached NASA images into the new app's cache, remove the prototype's
# Start-menu shortcut, then install the MSI with a verbose log.
param([string]$Msi)
$ErrorActionPreference = 'Stop'
$Msi = (Resolve-Path $Msi).Path   # msiexec can't open a package given by relative path
$old = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'Roman Wallpaper'
$new = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
New-Item -ItemType Directory -Force (Join-Path $new 'images') | Out-Null
if (Test-Path (Join-Path $old 'images')) {
    Get-ChildItem (Join-Path $old 'images') -File | Move-Item -Destination (Join-Path $new 'images') -Force
    Write-Host "Moved cached images to $new\images"
}
if ((Test-Path $old) -and -not (Get-ChildItem (Join-Path $old 'images') -File -ErrorAction SilentlyContinue)) {
    Remove-Item $old -Recurse -Force; Write-Host "Removed prototype folder $old"
}
Get-Process RomanWallpaper -ErrorAction SilentlyContinue | Stop-Process -Force
$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Next Roman Wallpaper.lnk'
if (Test-Path $lnk) { Remove-Item $lnk; Write-Host 'Removed old shortcut' }
$log = Join-Path $env:TEMP 'RomanWallpaper-install.log'
$p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$Msi`"", '/l*v', "`"$log`"") -Wait -PassThru
Write-Host "msiexec exit code: $($p.ExitCode)  (log: $log)"
