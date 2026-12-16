# Reports the Windows 11 menu package state into tools\menucheck-out.txt
& {
    Get-AppxPackage -Name RomanWallpaper.ShellMenu | Select-Object Name, Version, Status, IsDevelopmentMode, InstallLocation | Format-List | Out-String
    "Classic key present: $(Test-Path 'HKCU:\Software\Classes\DesktopBackground\Shell\RomanWallpaperNext')"
    "Cert trusted: $([bool](Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -eq 'CN=Roman Wallpaper (self-signed)'))"
    Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Programs\Roman Wallpaper') | Select-Object Name, Length | Format-Table | Out-String
    Get-Content (Join-Path $env:LOCALAPPDATA 'RomanWallpaper\log.txt') -Tail 6
} *> (Join-Path $PSScriptRoot 'menucheck-out.txt')
