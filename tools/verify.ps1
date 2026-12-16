# Reports the installed state of Roman Wallpaper into tools\verify-out.txt
$out = Join-Path $PSScriptRoot 'verify-out.txt'
& {
    $exe = Join-Path $env:LOCALAPPDATA 'Programs\Roman Wallpaper\RomanWallpaper.exe'
    "EXE: $(Test-Path $exe)  $((Get-Item $exe -ErrorAction SilentlyContinue).VersionInfo.FileVersion)"
    "JPEGImportQuality: $((Get-ItemProperty 'HKCU:\Control Panel\Desktop' -Name JPEGImportQuality -ErrorAction SilentlyContinue).JPEGImportQuality)"
    $k = 'HKCU:\Software\Classes\DesktopBackground\Shell\RomanWallpaperNext'
    "Menu: $((Get-ItemProperty $k -ErrorAction SilentlyContinue).'(default)') | cmd: $((Get-ItemProperty "$k\command" -ErrorAction SilentlyContinue).'(default)')"
    "StartMenu: $(Test-Path (Join-Path ([Environment]::GetFolderPath('Programs')) 'Roman Wallpaper.lnk'))"
    $t = Get-ScheduledTask -TaskName 'Roman Wallpaper' -ErrorAction SilentlyContinue
    "Task: $($t.State) -> $($t.Actions.Execute) $($t.Actions.Arguments) | triggers: $(($t.Triggers | ForEach-Object { $_.CimClass.CimClassName + ' ' + $_.Repetition.Interval }) -join '; ')"
    "Installed product: $((Get-Package -Name 'Roman Wallpaper' -ProviderName msi -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + ' ' + $_.Version }) -join ', ')"
    "--- app log"
    Get-Content (Join-Path $env:LOCALAPPDATA 'RomanWallpaper\log.txt') -Tail 12 -ErrorAction SilentlyContinue
    "--- catalog colours"
    $cat = Get-Content (Join-Path $env:LOCALAPPDATA 'RomanWallpaper\catalog.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
    $cat | Where-Object Approved | ForEach-Object { "{0,-8} {1}" -f $_.Colour, $_.Title }
} *> $out
