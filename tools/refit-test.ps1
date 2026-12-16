# Checks that unticking the tone of a picture on screen swaps just that monitor's wallpaper,
# then ticks it back. Needs the control panel open. Output goes to tools\refit-out.txt.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$out = Join-Path $PSScriptRoot 'refit-out.txt'
$dir = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
function Get-State {
    $s = Get-Content (Join-Path $dir 'settings.json') -Raw | ConvertFrom-Json
    $c = Get-Content (Join-Path $dir 'catalog.json') -Raw | ConvertFrom-Json
    foreach ($m in $s.Current) { $e = $c | Where-Object Url -eq $m.Url; [pscustomobject]@{ Monitor = $m.Monitor; Title = $m.Title; Tone = $e.Tone; Colour = $e.Colour } }
}
Add-Type -Namespace U -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);'
$labels = @{ Pastel = 'Pastel'; Bright = 'Bright'; Deep = 'Deep' }
$before = @(Get-State)
"Before:" | Set-Content $out; $before | Format-Table -AutoSize | Out-String | Add-Content $out
$tone = $before[0].Tone
$p = Get-Process RomanWallpaper | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
$win = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$all = $win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
$box = $all | Where-Object { $_.Current.ClassName -like '*BUTTON*' -and $_.Current.Name -like ($labels[$tone] + ' *') } | Select-Object -First 1
"Unticking: $($box.Current.Name)" | Add-Content $out
$h = [IntPtr]$box.Current.NativeWindowHandle
[U.M]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null   # BM_CLICK
Start-Sleep 25
"After untick:" | Add-Content $out; Get-State | Format-Table -AutoSize | Out-String | Add-Content $out
[U.M]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
Start-Sleep 8
"After ticking back (should be unchanged):" | Add-Content $out; Get-State | Format-Table -AutoSize | Out-String | Add-Content $out
Get-Content (Join-Path $dir 'log.txt') -Tail 4 | Add-Content $out
