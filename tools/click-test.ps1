# Left-clicks the first picture in the control panel's list with the real mouse (it should go on the
# main monitor), then right-clicks it and screenshots the menu. Puts the cursor back afterwards.
# Output: tools\click-out.txt, tools\click-menu.png.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace U -Name M -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
[DllImport("user32.dll")] public static extern void mouse_event(int f, int dx, int dy, int d, IntPtr e);
public struct RECT { public int L, T, R, B; }
public struct POINT { public int X, Y; }
'@
[U.M]::SetProcessDPIAware() | Out-Null
$out = Join-Path $PSScriptRoot 'click-out.txt'
$dir = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
function Get-Current { (Get-Content (Join-Path $dir 'settings.json') -Raw | ConvertFrom-Json).Current | Select-Object Monitor, Title | Format-Table -AutoSize | Out-String }
"Before:" | Set-Content $out; Get-Current | Add-Content $out
$p = Get-Process RomanWallpaper | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
[U.M]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Start-Sleep 1
$win = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$lv = $win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -like '*SysListView32*' } | Select-Object -First 1
$r = New-Object U.M+RECT; [U.M]::GetWindowRect([IntPtr]$lv.Current.NativeWindowHandle, [ref]$r) | Out-Null
$x = $r.L + 200; $y = $r.T + 120   # inside the first thumbnail
$old = New-Object U.M+POINT; [U.M]::GetCursorPos([ref]$old) | Out-Null
[U.M]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 200
[U.M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [U.M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)   # left down/up
[U.M]::SetCursorPos($old.X, $old.Y) | Out-Null
Start-Sleep 12
"After left-click:" | Add-Content $out; Get-Current | Add-Content $out
Get-Content (Join-Path $dir 'log.txt') -Tail 1 | Add-Content $out
[U.M]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 200
[U.M]::mouse_event(8, 0, 0, 0, [IntPtr]::Zero); [U.M]::mouse_event(16, 0, 0, 0, [IntPtr]::Zero)   # right down/up
Start-Sleep 1
$b = New-Object Drawing.Bitmap 900, 450
$g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($r.L, $r.T, 0, 0, $b.Size); $b.Save((Join-Path $PSScriptRoot 'click-menu.png'))
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
[U.M]::SetCursorPos($old.X, $old.Y) | Out-Null
"done" | Add-Content $out
