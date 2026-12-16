# Roman Wallpaper

Per-monitor Windows wallpapers from NASA's Nancy Grace Roman Space Telescope. Images are cropped to each
monitor's exact pixel size (never stretched), avoiding the black edges of the survey mosaics.

## Install
Double-click `dist\RomanWallpaper-<version>.msi`. Per-user install, no admin rights needed. It sets up:
- `%LOCALAPPDATA%\Programs\Roman Wallpaper\RomanWallpaper.exe` and a **Roman Wallpaper** Start-menu entry (the control panel)
- a **Roman Wallpaper** submenu on the desktop right-click menu: *Next pictures*, *About this picture*
  (the picture on the monitor you right-clicked, with NASA's caption and a link to its page) and *Open control panel*.
  On Windows 11 it's a packaged menu handler
  (`shell\`, a signed sparse package); the first install asks once (UAC) to trust the app's self-signed
  certificate. If that's declined, it falls back to *Show more options*; run `RomanWallpaper.exe /register-menu` to retry.
- a scheduled task *Roman Wallpaper* (at sign-in, plus the interval chosen in the control panel; default 6 h)
- `HKCU\Control Panel\Desktop\JPEGImportQuality = 100` so Windows doesn't re-compress wallpapers

Uninstall from Settings → Apps. That removes all of the above. Cached images stay in `%LOCALAPPDATA%\RomanWallpaper`.

## Control panel
- **Next pictures**: new images on every monitor now
- **Check NASA for new pictures**: re-reads NASA's Roman gallery (it also does this every 3 days by itself)
- **Change pictures**: never / at sign-in only / every 1–24 h
- **Colours to show**: each picture is classed by its main colour (blue, purple, red, orange/gold, green, white/grey)
- **Tones to show**: each picture is also classed as *pastel shades* (light, soft colour), *bright colours* (strong, vivid colour) or *deep & muted* (dark or greyish), judged on the crop that goes on screen. A picture is shown only when both its colour and its tone are ticked
- Click a picture to put it on your main monitor straight away; right-click it to choose the monitor
- Changing colours, tones or ticks swaps any wallpaper that no longer matches
- Untick any picture to leave it out of the automatic changes (also on the right-click menu)

## Command line
`RomanWallpaper.exe /next` · `/refresh` (re-crawl, then apply) · `/about` (picture on the monitor under the pointer) · `/register-menu`. The app log is at `%LOCALAPPDATA%\RomanWallpaper\log.txt`.

## Build
`powershell -ExecutionPolicy Bypass -File .\build.ps1 -Version 1.0.5`
Uses only what ships with Windows: the .NET Framework 4 C# compiler, `makecab`, and the Windows Installer
COM API. Raise `-Version` for each release so the MSI upgrades the installed copy in place.

Building needs Visual Studio's C++ build tools and the Windows 10/11 SDK, used for the menu handler DLL, `makeappx` and `signtool`.
The first build creates a self-signed signing certificate in your personal certificate store. Each builder has their own certificate.

Not affiliated with NASA. Images are NASA/STScI public imagery from the Roman Space Telescope first-images gallery.

Sources: `src\Engine.cs` (finding, curating, colour analysis, cropping, applying, schedule) and `src\ControlPanel.cs` (UI, entry point).
