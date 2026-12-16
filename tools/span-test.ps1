# Ticks "Span one picture across all monitors" in the open control panel, waits, saves the rendered
# monitor images side by side (scaled to the same physical size) to tools\span-check.png, then unticks it.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace U -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);'
$dir = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
$out = Join-Path $PSScriptRoot 'span-out.txt'
$p = Get-Process RomanWallpaper | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
$win = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$box = $win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) |
    Where-Object { $_.Current.ClassName -like '*BUTTON*' -and $_.Current.Name -like 'Span*' } | Select-Object -First 1
$h = [IntPtr]$box.Current.NativeWindowHandle
[U.M]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
Start-Sleep 40
Get-Content (Join-Path $dir 'log.txt') -Tail 4 | Set-Content $out
$cur = (Get-Content (Join-Path $dir 'settings.json') -Raw | ConvertFrom-Json).Current | Sort-Object Monitor
$cur | Select-Object Monitor, Title, Rendered | Format-Table -AutoSize | Out-String -Width 250 | Add-Content $out
# monitor 1 (3840 wide, 150%) next to monitor 2 (1920 wide, 100%), both at 1 px per layout unit / 2
$a = [Drawing.Image]::FromFile($cur[0].Rendered); $b = [Drawing.Image]::FromFile($cur[1].Rendered)
$sheet = New-Object Drawing.Bitmap 2300, 760
$g = [Drawing.Graphics]::FromImage($sheet); $g.Clear([Drawing.Color]::DimGray)
$g.DrawImage($a, 0, 0, 1280, 720); $g.DrawImage($b, 1290, 0, 960, 540)
$sheet.Save((Join-Path $PSScriptRoot 'span-check.png')); $a.Dispose(); $b.Dispose()
[U.M]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
"unticked" | Add-Content $out
