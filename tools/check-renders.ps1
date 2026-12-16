# Renders every approved picture for every monitor (build\RomanWallpaper.exe /check-renders)
# and writes the results to tools\check-out.txt. The images go to %LOCALAPPDATA%\RomanWallpaper\rendered\check.
$exe = Join-Path $PSScriptRoot '..\build\RomanWallpaper.exe'
$log = Join-Path $env:LOCALAPPDATA 'RomanWallpaper\log.txt'
$before = (Get-Content $log).Count
Start-Process $exe -ArgumentList '/check-renders' -Wait
Get-Content $log | Select-Object -Skip $before | Set-Content (Join-Path $PSScriptRoot 'check-out.txt')
