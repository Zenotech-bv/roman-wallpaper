# Dumps the app's current settings, rendered files and recent log into tools\state-out.txt
$d = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
& {
    (Get-Content (Join-Path $d 'settings.json') -Raw | ConvertFrom-Json).Current | Format-List | Out-String
    Get-ChildItem (Join-Path $d 'rendered') | Select-Object Name, Length, LastWriteTime | Format-Table | Out-String
    Get-Content (Join-Path $d 'log.txt') -Tail 10
} *> (Join-Path $PSScriptRoot 'state-out.txt')
