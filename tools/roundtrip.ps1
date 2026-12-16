# Uninstalls Roman Wallpaper, records what is left, reinstalls the given MSI, records state again,
# and triggers the desktop menu command. Output: tools\roundtrip-out.txt
param([string]$Msi)
$Msi = (Resolve-Path $Msi).Path
function Show-State([string]$label) {
    "=== $label"
    "EXE: $(Test-Path (Join-Path $env:LOCALAPPDATA 'Programs\Roman Wallpaper\RomanWallpaper.exe'))"
    "Task: $([bool](Get-ScheduledTask -TaskName 'Roman Wallpaper' -ErrorAction SilentlyContinue))"
    "Menu: $(Test-Path 'HKCU:\Software\Classes\DesktopBackground\Shell\RomanWallpaperNext')"
    "StartMenu: $(Test-Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'Roman Wallpaper.lnk'))"
    "JPEGImportQuality: $((Get-ItemProperty 'HKCU:\Control Panel\Desktop' -Name JPEGImportQuality -ErrorAction SilentlyContinue).JPEGImportQuality)"
    "Product: $((Get-Package -Name 'Roman Wallpaper' -ProviderName msi -ErrorAction SilentlyContinue).Version)"
}
& {
    Get-Process RomanWallpaper -ErrorAction SilentlyContinue | Stop-Process -Force
    $code = (Get-Package -Name 'Roman Wallpaper' -ProviderName msi).Metadata['ProductCode']
    $p = Start-Process msiexec.exe -ArgumentList @('/x', $code, '/qn') -Wait -PassThru
    "uninstall exit: $($p.ExitCode)"
    Show-State 'after uninstall'
    $p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$Msi`"") -Wait -PassThru
    "install exit: $($p.ExitCode)"
    Show-State 'after reinstall'
    Start-Sleep 20
    $cmd = (Get-ItemProperty 'HKCU:\Software\Classes\DesktopBackground\Shell\RomanWallpaperNext\command').'(default)'
    "Desktop menu command: $cmd"
    $exe, $arg = $cmd -split '" ', 2
    Start-Process $exe.Trim('"') -ArgumentList $arg -Wait
    "--- log"
    Get-Content (Join-Path $env:LOCALAPPDATA 'RomanWallpaper\log.txt') -Tail 6
} *> (Join-Path $PSScriptRoot 'roundtrip-out.txt')
