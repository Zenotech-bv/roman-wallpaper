# Checks the control panel: a left-click toggles a picture in/out of rotation (twice, so it ends as it
# started), then screenshots the panel in Dutch and Japanese and restores "Same as Windows".
# -ClickOnly skips the language part. Moves the real mouse briefly. Output: tools\ui-out.txt, tools\ui-*.png.
param([switch]$ClickOnly)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -Namespace U -Name M -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
[DllImport("user32.dll")] public static extern void mouse_event(int f, int dx, int dy, int d, IntPtr e);
public struct RECT { public int L, T, R, B; }
public struct POINT { public int X, Y; }
'@
[U.M]::SetProcessDPIAware() | Out-Null
$dir = Join-Path $env:LOCALAPPDATA 'RomanWallpaper'
$sf = Join-Path $dir 'settings.json'
$exe = Join-Path $env:LOCALAPPDATA 'Programs\Roman Wallpaper\RomanWallpaper.exe'
$out = Join-Path $PSScriptRoot 'ui-out.txt'
# The panel's top-level window (its tooltip is a window with the same title, so match the control type).
function Get-Panel {
    for ($i = 0; $i -lt 30; $i++) {
        $kids = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)
        foreach ($w in $kids) {
            if ($w.Current.Name -eq 'Roman Wallpaper' -and $w.Current.ControlType -eq [Windows.Automation.ControlType]::Window) {
                return [pscustomobject]@{ MainWindowHandle = [IntPtr]$w.Current.NativeWindowHandle }
            }
        }
        Start-Sleep 1
    }
}
function Save-Shot($name) {
    $p = Get-Panel; Start-Sleep 3
    $r = New-Object U.M+RECT; [U.M]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
    $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b)
    $dc = $g.GetHdc(); [U.M]::PrintWindow($p.MainWindowHandle, $dc, 2) | Out-Null; $g.ReleaseHdc($dc)
    $b.Save((Join-Path $PSScriptRoot "ui-$name.png"))
}
function Set-Language($code) {
    Get-Process RomanWallpaper -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
    $s = Get-Content $sf -Raw | ConvertFrom-Json
    if ($s.PSObject.Properties['Language']) { $s.Language = $code } else { $s | Add-Member Language $code }
    $s | ConvertTo-Json -Depth 6 | Set-Content $sf -Encoding UTF8
    Start-Process $exe
}
function Count-Excluded { @((Get-Content $sf -Raw | ConvertFrom-Json).Excluded).Count }

# ---- click toggles the border
$p = Get-Panel
[U.M]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep 1
$win = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$lv = $win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -like '*SysListView32*' } | Select-Object -First 1
$r = New-Object U.M+RECT; [U.M]::GetWindowRect([IntPtr]$lv.Current.NativeWindowHandle, [ref]$r) | Out-Null
$old = New-Object U.M+POINT; [U.M]::GetCursorPos([ref]$old) | Out-Null
"Excluded before: $(Count-Excluded)" | Set-Content $out
[U.M]::SetCursorPos($r.L + 200, $r.T + 120) | Out-Null; Start-Sleep -Milliseconds 200
[U.M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [U.M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
[U.M]::SetCursorPos($old.X, $old.Y) | Out-Null; Start-Sleep 2
"Excluded after one click: $(Count-Excluded)" | Add-Content $out
Save-Shot 'clicked'
[U.M]::SetCursorPos($r.L + 200, $r.T + 120) | Out-Null; Start-Sleep -Milliseconds 200
[U.M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [U.M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
[U.M]::SetCursorPos($old.X, $old.Y) | Out-Null; Start-Sleep 2
"Excluded after second click: $(Count-Excluded)" | Add-Content $out
Start-Sleep 5   # let any refit finish before closing the panel

if ($ClickOnly) { 'done' | Add-Content $out; return }
# ---- languages
Set-Language 'nl'; Save-Shot 'nl'
Set-Language 'ja'; Save-Shot 'ja'
Set-Language ''
"done" | Add-Content $out
