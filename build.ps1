<#
  Builds Roman Wallpaper with tools that ship with Windows (no SDK or downloads needed):
    1. draws the app icon            -> build\app.ico
    2. compiles the app (.NET 4 csc) -> build\RomanWallpaper.exe
    3. authors the installer (Windows Installer COM API + makecab) -> dist\RomanWallpaper-<version>.msi
  Run:  powershell -ExecutionPolicy Bypass -File .\build.ps1
#>
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
$root  = $PSScriptRoot
$build = Join-Path $root 'build'
$dist  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $build, $dist | Out-Null
Add-Type -AssemblyName System.Drawing

# ------------------------------------------------------------------ 1. icon
function New-IconFrame([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'
    $s = $size / 256.0
    # deep-space disc
    $disc = New-Object Drawing.Drawing2D.GraphicsPath
    $disc.AddEllipse(8 * $s, 8 * $s, 240 * $s, 240 * $s)
    $bg = New-Object Drawing.Drawing2D.PathGradientBrush $disc
    $bg.CenterPoint = New-Object Drawing.PointF (110 * $s), (100 * $s)
    $bg.CenterColor = [Drawing.Color]::FromArgb(255, 58, 44, 120)
    $bg.SurroundColors = @([Drawing.Color]::FromArgb(255, 8, 10, 28))
    $g.FillPath($bg, $disc)
    $g.SetClip($disc)
    # nebula glows
    foreach ($n in @(@(70, 150, 150, [Drawing.Color]::FromArgb(150, 230, 120, 50)), @(150, 70, 140, [Drawing.Color]::FromArgb(140, 70, 140, 255)), @(160, 170, 110, [Drawing.Color]::FromArgb(110, 200, 80, 200)))) {
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $r = $n[2] * $s
        $p.AddEllipse(($n[0] * $s) - $r / 2, ($n[1] * $s) - $r / 2, $r, $r)
        $b = New-Object Drawing.Drawing2D.PathGradientBrush $p
        $b.CenterColor = $n[3]; $b.SurroundColors = @([Drawing.Color]::FromArgb(0, $n[3]))
        $g.FillPath($b, $p)
    }
    # background stars
    if ($size -ge 32) {
        $rnd = New-Object Random 7
        for ($i = 0; $i -lt 40; $i++) {
            $x = $rnd.Next(20, 236) * $s; $y = $rnd.Next(20, 236) * $s; $d = [math]::Max(1, ($rnd.NextDouble() * 3) * $s)
            $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(200, 255, 255, 255))), $x, $y, $d, $d)
        }
    }
    $g.ResetClip()
    # bright star with diffraction spikes
    $cx = 128 * $s; $cy = 128 * $s
    foreach ($a in 0, 90) {
        $len = 118 * $s; $w = [math]::Max(1.5, 9 * $s)
        $spike = New-Object Drawing.Drawing2D.GraphicsPath
        $pts = if ($a -eq 0) { @((New-Object Drawing.PointF ($cx - $len), $cy), (New-Object Drawing.PointF $cx, ($cy - $w)), (New-Object Drawing.PointF ($cx + $len), $cy), (New-Object Drawing.PointF $cx, ($cy + $w))) }
               else { @((New-Object Drawing.PointF $cx, ($cy - $len)), (New-Object Drawing.PointF ($cx + $w), $cy), (New-Object Drawing.PointF $cx, ($cy + $len)), (New-Object Drawing.PointF ($cx - $w), $cy)) }
        $spike.AddPolygon($pts)
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(235, 255, 246, 225))), $spike)
    }
    $core = New-Object Drawing.Drawing2D.GraphicsPath
    $cr = 34 * $s
    $core.AddEllipse($cx - $cr, $cy - $cr, 2 * $cr, 2 * $cr)
    $cb = New-Object Drawing.Drawing2D.PathGradientBrush $core
    $cb.CenterColor = [Drawing.Color]::White; $cb.SurroundColors = @([Drawing.Color]::FromArgb(0, 255, 220, 160))
    $g.FillPath($cb, $core)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$sizes  = 16, 24, 32, 48, 64, 256
$frames = $sizes | ForEach-Object { , (New-IconFrame $_) }
$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $data = $frames[$i]
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$data.Length); $w.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) { $w.Write($f) }
$w.Flush()
$icoPath = Join-Path $build 'app.ico'
[IO.File]::WriteAllBytes($icoPath, $ico.ToArray())
Write-Host "Icon:      $icoPath"

# ------------------------------------------------------------------ 2. compile
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $build 'RomanWallpaper.exe'
$asmVersion = "$Version.0"
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName
# stamp the version into the source copy that gets compiled
$stamped = Join-Path $build 'src'
New-Item -ItemType Directory -Force $stamped | Out-Null
$compileSrc = foreach ($f in $src) {
    $t = Join-Path $stamped (Split-Path $f -Leaf)
    (Get-Content $f -Raw -Encoding UTF8) -replace 'Version\("1\.0\.0\.0"\)', "Version(`"$asmVersion`")" | Set-Content $t -Encoding UTF8
    $t
}
$manifest = Join-Path $build 'app.manifest'
@'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="RomanWallpaper.app"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"><security><requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
    <requestedExecutionLevel level="asInvoker" uiAccess="false"/></requestedPrivileges></security></trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></application></compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
  </windowsSettings></application>
</assembly>
'@ | Set-Content $manifest -Encoding UTF8
& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/out:$exe" "/win32icon:$icoPath" "/win32manifest:$manifest" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll @compileSrc
if ($LASTEXITCODE -ne 0) { throw "Compile failed" }
Write-Host "App:       $exe"

# ------------------------------------------------------------------ 2b. Windows 11 desktop menu: handler DLL + signed sparse package
$vsPath = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) { throw 'Visual C++ build tools not found' }
$sdkBin = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*" -Directory | Sort-Object Name | Select-Object -Last 1
$makeappx = Join-Path $sdkBin.FullName 'x64\makeappx.exe'; $signtool = Join-Path $sdkBin.FullName 'x64\signtool.exe'
$shellOut = Join-Path $build 'shell'
New-Item -ItemType Directory -Force $shellOut | Out-Null
$dll = Join-Path $shellOut 'RomanWallpaperShell.dll'
$shellSrc = Join-Path $root 'shell'
cmd /c "`"$vsPath\VC\Auxiliary\Build\vcvars64.bat`" >nul && cd /d `"$shellOut`" && cl /nologo /O2 /W4 /EHsc /MT /DUNICODE /D_UNICODE /LD `"$shellSrc\RomanShell.cpp`" /link /DEF:`"$shellSrc\RomanShell.def`" /OUT:RomanWallpaperShell.dll ole32.lib shell32.lib shlwapi.lib user32.lib advapi32.lib" | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dll)) { throw 'Shell DLL compile failed' }

# signing certificate: self-signed, kept in the builder's personal store and reused across builds
$subject = 'CN=Roman Wallpaper (self-signed)'
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddMonths(1) } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $subject -KeyUsage DigitalSignature -FriendlyName 'Roman Wallpaper package signing' `
        -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(10) `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}
$cer = Join-Path $shellOut 'RomanWallpaper.cer'
[IO.File]::WriteAllBytes($cer, $cert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))

$pkgDir = Join-Path $shellOut 'pkg'
Remove-Item $pkgDir -Recurse -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force (Join-Path $pkgDir 'Assets') | Out-Null
(Get-Content (Join-Path $shellSrc 'AppxManifest.xml') -Raw).Replace('$PUBLISHER$', $subject).Replace('$VERSION$', $asmVersion) |
    Set-Content (Join-Path $pkgDir 'AppxManifest.xml') -Encoding UTF8
$logo = (New-Object Drawing.Icon($icoPath, 256, 256)).ToBitmap()
$logo.Save((Join-Path $pkgDir 'Assets\logo.png'), [Drawing.Imaging.ImageFormat]::Png); $logo.Dispose()
$msix = Join-Path $shellOut 'RomanWallpaperShell.msix'
Remove-Item $msix -ErrorAction SilentlyContinue
& $makeappx pack /o /nv /d $pkgDir /p $msix | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }
& $signtool sign /q /fd SHA256 /sha1 $cert.Thumbprint $msix
if ($LASTEXITCODE -ne 0) { throw 'signtool failed' }
Write-Host "Menu pkg:  $msix"

# ------------------------------------------------------------------ 3. MSI
$msi = Join-Path $dist "RomanWallpaper-$Version.msi"
Remove-Item $msi -ErrorAction SilentlyContinue
$UpgradeCode = '{6B0E5F2C-3B7A-4E41-9C8E-7F1D2A9B5C31}'   # fixed forever: lets new versions replace old ones
$ProductCode = '{' + [guid]::NewGuid().ToString().ToUpper() + '}'
$PackageCode = '{' + [guid]::NewGuid().ToString().ToUpper() + '}'

$installer = New-Object -ComObject WindowsInstaller.Installer
function Unwrap($v) { if ($v -is [Management.Automation.PSObject]) { $v.PSObject.BaseObject } else { $v } }
function Invoke-Com($obj, [string]$name, [object[]]$params) {
    $p = [object[]]@($params | ForEach-Object { Unwrap $_ })
    try { $obj.GetType().InvokeMember($name, [Reflection.BindingFlags]::InvokeMethod, $null, $obj, $p) }
    catch { throw "Call $name(" + (($p | ForEach-Object { "$_ [$($_.GetType().Name)]" }) -join ", ") + "): $($_.Exception.InnerException.Message)" }
}
function Get-ComProp($obj, [string]$name, [object[]]$params) { $obj.GetType().InvokeMember($name, [Reflection.BindingFlags]::GetProperty, $null, $obj, $params) }
function Set-ComProp($obj, [string]$name, [object[]]$params) {
    try { [void]$obj.GetType().InvokeMember($name, [Reflection.BindingFlags]::SetProperty, $null, $obj, $params) }
    catch { throw "Set $name(" + (($params | ForEach-Object { "$_ [$($_.GetType().Name)]" }) -join ", ") + "): $($_.Exception.InnerException.Message)" }
}

$db = Invoke-Com $installer 'OpenDatabase' @($msi, 3)   # msiOpenDatabaseModeCreate
function Invoke-Sql([string]$sql, $record = $null) {
    $view = Invoke-Com $db 'OpenView' @($sql)
    if ($record) { [void](Invoke-Com $view 'Execute' @($record)) } else { [void](Invoke-Com $view 'Execute' @()) }
    [void](Invoke-Com $view 'Close' @())
}
$columnCache = @{}
function Get-Columns([string]$table) {
    if (-not $columnCache.ContainsKey($table)) {
        $view = Invoke-Com $db 'OpenView' @("SELECT * FROM ``$table``")
        $info = Get-ComProp $view 'ColumnInfo' @(0)
        $n = Get-ComProp $info 'FieldCount' @()
        $columnCache[$table] = ((1..$n) | ForEach-Object { '`' + (Get-ComProp $info 'StringData' @([int]$_)) + '`' }) -join ','
        [void](Invoke-Com $view 'Close' @())
    }
    $columnCache[$table]
}
function Add-Row([string]$table, [object[]]$values) {
    $marks = ($values | ForEach-Object { '?' }) -join ','
    $rec = Invoke-Com $installer 'CreateRecord' @([int]$values.Count)
    for ($i = 0; $i -lt $values.Count; $i++) {
        $v = $values[$i]
        if ($null -eq $v) { continue }
        if ($v -is [int]) { Set-ComProp $rec 'IntegerData' @([int]($i + 1), [int]$v) }
        elseif ($v -is [IO.FileInfo]) { [void](Invoke-Com $rec 'SetStream' @([int]($i + 1), [string]$v.FullName)) }
        else { Set-ComProp $rec 'StringData' @([int]($i + 1), [string]$v) }
    }
    Invoke-Sql "INSERT INTO ``$table`` ($(Get-Columns $table)) VALUES ($marks)" $rec
}

$schema = @(
    'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)'
    'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)'
    'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)'
    'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)'
    'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)'
    'CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)'
    'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)'
    'CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` LONGCHAR LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)'
    'CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)'
    'CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)'
    'CREATE TABLE `CustomAction` (`Action` CHAR(72) NOT NULL, `Type` SHORT NOT NULL, `Source` CHAR(72), `Target` CHAR(255) PRIMARY KEY `Action`)'
    'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
    'CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
    'CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)'
)
foreach ($s in $schema) { Invoke-Sql $s }

# --- properties (per-user install: no ALLUSERS, no elevation)
$props = [ordered]@{
    ProductCode = $ProductCode; UpgradeCode = $UpgradeCode; ProductName = 'Roman Wallpaper'; ProductVersion = $Version
    Manufacturer = 'Roman Wallpaper (unofficial, uses public NASA imagery)'; ProductLanguage = '1033'
    ARPPRODUCTICON = 'AppIcon.ico'; ARPNOMODIFY = '1'; ARPNOREPAIR = '1'
    ARPCOMMENTS = "Per-monitor desktop wallpapers from NASA's Nancy Grace Roman Space Telescope"
    ARPHELPLINK = 'https://science.nasa.gov/mission/roman-space-telescope/first-images/'
    SecureCustomProperties = 'OLDERFOUND;NEWERFOUND'
}
foreach ($k in $props.Keys) { Add-Row 'Property' @($k, $props[$k]) }

# --- directories: %LOCALAPPDATA%\Programs\Roman Wallpaper, Start menu
Add-Row 'Directory' @('TARGETDIR', $null, 'SourceDir')
Add-Row 'Directory' @('LocalAppDataFolder', 'TARGETDIR', '.')
Add-Row 'Directory' @('LocalPrograms', 'LocalAppDataFolder', 'Programs')
Add-Row 'Directory' @('INSTALLDIR', 'LocalPrograms', 'ROMANW~1|Roman Wallpaper')
Add-Row 'Directory' @('ProgramMenuFolder', 'TARGETDIR', '.')

# --- components
$exeInfo = Get-Item $exe
Add-Row 'Component' @('App', '{0F8A3C55-2D41-4B6E-8F0A-5C9E7B1D2A01}', 'INSTALLDIR', 0, $null, 'AppExe')
Add-Row 'Component' @('UserSettings', '{0F8A3C55-2D41-4B6E-8F0A-5C9E7B1D2A02}', 'INSTALLDIR', 4, $null, 'RegInstalled')
Add-Row 'Feature' @('Main', $null, 'Roman Wallpaper', 'The app, desktop menu entry and schedule', 1, 1, 'INSTALLDIR', 0)
Add-Row 'FeatureComponents' @('Main', 'App')
Add-Row 'FeatureComponents' @('Main', 'UserSettings')
Add-Row 'File' @('AppExe', 'App', 'ROMANW~1.EXE|RomanWallpaper.exe', [int]$exeInfo.Length, "$Version.0", '0', 512, 1)
$payload = [ordered]@{ AppExe = $exe; ShellDll = $dll; ShellPkg = $msix; ShellCer = $cer }
Add-Row 'File' @('ShellDll', 'App', 'ROMANW~1.DLL|RomanWallpaperShell.dll', [int](Get-Item $dll).Length, $null, $null, 512, 2)
Add-Row 'File' @('ShellPkg', 'App', 'ROMANW~1.MSI|RomanWallpaperShell.msix', [int](Get-Item $msix).Length, $null, $null, 512, 3)
Add-Row 'File' @('ShellCer', 'App', 'ROMANW~1.CER|RomanWallpaper.cer', [int](Get-Item $cer).Length, $null, $null, 512, 4)
Add-Row 'Media' @(1, 4, $null, '#app.cab', $null, $null)

# --- registry (HKCU): desktop right-click entry, full-quality wallpaper import, install marker
# Classic (Windows 10 / "Show more options") cascade; replaced by the packaged Windows 11 menu once that registers.
$cmdKey = 'Software\Classes\DesktopBackground\Shell\RomanWallpaper'
Add-Row 'Registry' @('RegInstalled', 1, 'Software\RomanWallpaper', 'Version', $Version, 'UserSettings')
Add-Row 'Registry' @('RegMenuVerb', 1, $cmdKey, 'MUIVerb', 'Roman Wallpaper', 'UserSettings')
Add-Row 'Registry' @('RegMenuIcon', 1, $cmdKey, 'Icon', '"[#AppExe]",0', 'UserSettings')
Add-Row 'Registry' @('RegMenuSub', 1, $cmdKey, 'ExtendedSubCommandsKey', 'DesktopBackground\Shell\RomanWallpaper', 'UserSettings')
$sub = @(@('1next', 'Next pictures', '/next'), @('2about', 'About this picture', '/about'), @('3panel', 'Open control panel', ''))
foreach ($s in $sub) {
    Add-Row 'Registry' @("RegSub$($s[0])", 1, "$cmdKey\shell\$($s[0])", 'MUIVerb', $s[1], 'UserSettings')
    Add-Row 'Registry' @("RegSub$($s[0])Cmd", 1, "$cmdKey\shell\$($s[0])\command", $null, ('"[#AppExe]" ' + $s[2]).Trim(), 'UserSettings')
}
Add-Row 'Registry' @('RegJpegQuality', 1, 'Control Panel\Desktop', 'JPEGImportQuality', '#100', 'UserSettings')

# --- Start menu shortcut (opens the control panel)
Add-Row 'Shortcut' @('StartMenu', 'ProgramMenuFolder', 'ROMANW~1|Roman Wallpaper', 'UserSettings', '[#AppExe]', $null, 'Roman Wallpaper control panel', $null, $null, $null, $null, 'INSTALLDIR')
Add-Row 'Icon' @('AppIcon.ico', (Get-Item $icoPath))

# --- custom actions: 82 = run installed exe (18) + ignore exit code (64); 210 = + async/no-wait (192)
Add-Row 'CustomAction' @('CA_Schedule', 82, 'AppExe', '/install-task')
Add-Row 'CustomAction' @('CA_Unschedule', 82, 'AppExe', '/uninstall')
Add-Row 'CustomAction' @('CA_OpenPanel', 210, 'AppExe', '')

# --- upgrades: replace any older version; refuse to downgrade silently (newer stays)
Add-Row 'Upgrade' @($UpgradeCode, '0.0.1', $Version, $null, 769, $null, 'OLDERFOUND')   # min+max inclusive, migrate features
Add-Row 'Upgrade' @($UpgradeCode, $Version, $null, $null, 2, $null, 'NEWERFOUND')   # detect only

$exec = @(
    @('FindRelatedProducts', $null, 200), @('LaunchConditions', $null, 100), @('CostInitialize', $null, 800), @('FileCost', $null, 900),
    @('CostFinalize', $null, 1000), @('MigrateFeatureStates', $null, 1200), @('InstallValidate', $null, 1400),
    @('CA_Unschedule', 'REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE', 1405),
    @('RemoveExistingProducts', $null, 1410), @('InstallInitialize', $null, 1500), @('ProcessComponents', $null, 1600),
    @('UnpublishFeatures', $null, 1800), @('RemoveRegistryValues', $null, 2600), @('RemoveShortcuts', $null, 3200),
    @('RemoveFiles', $null, 3500), @('InstallFiles', $null, 4000), @('CreateShortcuts', $null, 4500),
    @('WriteRegistryValues', $null, 5000), @('RegisterUser', $null, 6000), @('RegisterProduct', $null, 6100),
    @('PublishFeatures', $null, 6300), @('PublishProduct', $null, 6400), @('InstallFinalize', $null, 6600),
    @('CA_Schedule', 'NOT REMOVE~="ALL"', 6700),
    @('CA_OpenPanel', 'NOT Installed AND NOT REMOVE~="ALL" AND UILevel > 3', 6710)
)
foreach ($r in $exec) { Add-Row 'InstallExecuteSequence' $r }
$ui = @(@('FindRelatedProducts', $null, 200), @('LaunchConditions', $null, 100), @('CostInitialize', $null, 800), @('FileCost', $null, 900),
        @('CostFinalize', $null, 1000), @('MigrateFeatureStates', $null, 1200), @('ExecuteAction', $null, 1300))
foreach ($r in $ui) { Add-Row 'InstallUISequence' $r }

# --- cabinet: the file inside must be named after its File table key
$cabDir = Join-Path $build 'cab'
Remove-Item $cabDir -Recurse -ErrorAction SilentlyContinue
New-Item -ItemType Directory $cabDir | Out-Null
# files go into the cabinet in File-table Sequence order
$ddf = @('.Set CabinetNameTemplate=app.cab', ".Set DiskDirectoryTemplate=$cabDir", '.Set CompressionType=LZX', '.Set CompressionMemory=21',
         '.Set Cabinet=on', '.Set Compress=on', '.Set MaxDiskSize=0', '.Set RptFileName=nul', '.Set InfFileName=nul')
foreach ($k in $payload.Keys) { Copy-Item $payload[$k] (Join-Path $cabDir $k); $ddf += "`"$(Join-Path $cabDir $k)`" $k" }
$ddf | Set-Content (Join-Path $cabDir 'app.ddf') -Encoding ASCII
& "$env:WINDIR\System32\makecab.exe" /F (Join-Path $cabDir 'app.ddf') | Out-Null
if (-not (Test-Path (Join-Path $cabDir 'app.cab'))) { throw 'makecab failed' }
$rec = Invoke-Com $installer 'CreateRecord' @(2)
Set-ComProp $rec 'StringData' @(1, 'app.cab')
[void](Invoke-Com $rec 'SetStream' @(2, (Join-Path $cabDir 'app.cab')))
Invoke-Sql 'INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)' $rec

# --- summary information
$si = Get-ComProp $db 'SummaryInformation' @(20)
Set-ComProp $si 'Property' @(2, 'Installation Database')
Set-ComProp $si 'Property' @(3, 'Roman Wallpaper')
Set-ComProp $si 'Property' @(4, 'Roman Wallpaper')
Set-ComProp $si 'Property' @(5, 'Installer')
Set-ComProp $si 'Property' @(6, "Per-monitor wallpapers from NASA's Roman Space Telescope")
Set-ComProp $si 'Property' @(7, 'x64;1033')
Set-ComProp $si 'Property' @(9, $PackageCode)
Set-ComProp $si 'Property' @(12, [datetime](Get-Date))
Set-ComProp $si 'Property' @(14, 200)
Set-ComProp $si 'Property' @(15, 10)   # compressed (2) + per-user, no elevation (8)
Set-ComProp $si 'Property' @(18, 'Roman Wallpaper build script')
Set-ComProp $si 'Property' @(19, 2)
[void](Invoke-Com $si 'Persist' @())
[void](Invoke-Com $db 'Commit' @())
[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
Write-Host "Installer: $msi ($([math]::Round((Get-Item $msi).Length / 1KB)) KB)"
