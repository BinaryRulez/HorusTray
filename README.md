<p align="center"><img src="docs/icon.png" width="96" alt="Eye of Horus"></p>

<h1 align="center">HorusTray</h1>

<p align="center">
Keeps <b>every</b> notification area (system tray) icon visible on Windows, including the ones that appear later.<br>
One small exe, no admin rights, almost no resources.
</p>

<p align="center">
<a href="https://github.com/BinaryRulez/HorusTray/actions/workflows/ci.yml"><img src="https://github.com/BinaryRulez/HorusTray/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
<a href="https://github.com/BinaryRulez/HorusTray/releases/latest"><img src="https://img.shields.io/github/v/release/BinaryRulez/HorusTray" alt="Latest release"></a>
<a href="LICENSE"><img src="https://img.shields.io/github/license/BinaryRulez/HorusTray" alt="MIT license"></a>
</p>

---

## Install

**PowerShell** (install or update, no admin rights needed):

```powershell
irm https://raw.githubusercontent.com/BinaryRulez/HorusTray/main/install.ps1 | iex
```

**Or** download `HorusTray.exe` from the [latest release](https://github.com/BinaryRulez/HorusTray/releases/latest) and double-click it.

The Eye of Horus appears near the clock and every icon in the notification area becomes visible. That's it.

> Windows SmartScreen may warn about an unsigned app on the first run: click *More info* › *Run anyway*.

## What it does

| | |
|---|---|
| **All icons visible** | On Windows 11 every icon is pinned to the taskbar as soon as it appears. On Windows 10 the *Always show all icons* option is turned on. |
| **Starts with Windows** | HorusTray starts with your session, so it keeps working after a reboot. |
| **Right-click menu** | *Check for updates*, *Language* (automatic, English, Français), *Website*, and *Quit*. |
| **Quit** | Stops HorusTray at once **and** turns off its start with Windows: it stays off after a reboot until you start it again from the Start menu. Windows goes back to its default behaviour. |
| **Installed apps** | Listed in *Settings › Apps › Installed apps*, where you can uninstall it cleanly. |
| **Updates** | Right-click › *Check for updates*, then click the notification, or later right-click › *Install update x.y.z*. Or run the PowerShell command again. Downloads are checked against their SHA-256. |
| **English / French** | Follows the Windows display language by default; change it from the menu. |

### Resources

HorusTray does no polling. A background thread sleeps until Windows reports a change in the notification area settings (`RegNotifyChangeKeyValue`), makes any new or hidden icon visible, and goes back to sleep. At idle it uses **0 % CPU** and a few MB of memory. It never connects to the network except when you click *Check for updates*.

## The order of the icons (Windows 11)

- A new icon keeps the place where it first appears, even when its program is closed and started again.
- **Left click** on the eye: drag the icons to their place. Closed programs are there too, dimmed.
- **Right click**: *Capture the order of the icons*, *Keep the icons in place*.
- An icon moved by hand on the taskbar is remembered.

## How it works

- **Windows 11** stores one subkey per icon under `HKCU\Control Panel\NotifyIconSettings`. `IsPromoted = 1` shows the icon on the taskbar, anything else hides it in the overflow menu. HorusTray sets `IsPromoted = 1` on every icon, new ones included.
- **Order**: Windows has no function to move an icon. HorusTray drags it with one `SendInput` call, which takes a few hundredths of a second, then puts the pointer and the active window back. It waits for the mouse and keyboard to rest, and for full screen programs to close. Nothing is injected into Explorer.
- **Windows 10** has a single switch, `EnableAutoTray = 0` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer`. HorusTray sets it while running and removes it when you quit or uninstall.

Everything is per user, in `HKCU`:

| What | Where |
|---|---|
| Program | `%LOCALAPPDATA%\Programs\HorusTray\HorusTray.exe` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` › `HorusTray` |
| Installed apps entry | `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\HorusTray` |
| Start menu shortcut | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\HorusTray.lnk` |
| Settings (language) | `HKCU\Software\BinaryRulez\HorusTray` |
| Error log (only if something fails) | `%LOCALAPPDATA%\Programs\HorusTray\HorusTray.log` |

Coming from the original `OeilHorus` PowerShell script? Installing HorusTray stops and removes it automatically.

## Uninstall

*Settings › Apps › Installed apps › HorusTray › Uninstall*. This stops HorusTray, removes everything listed above and gives Windows its default behaviour back.

From a command line: `"%LOCALAPPDATA%\Programs\HorusTray\HorusTray.exe" --uninstall` (add `--quiet` for no dialogs).

## Command line

| Option | Effect |
|---|---|
| *(none)* | From anywhere but the install folder: install or update, then start. From the install folder: run in the notification area. |
| `--install` | Install or update, then start (`--no-launch` to skip the start, `--quiet` for no dialogs). |
| `--uninstall` | Uninstall (`--quiet` for no dialogs). |
| `--selftest` | Internal checks used by CI; exit code 0 when everything passes. |

## Requirements

Windows 10 or 11 (x64 or ARM64) with .NET Framework 4.8, which is built into both.

## Development

The exe is built by GitHub Actions on every push; nothing needs to be compiled on the user's machine.

```
src/HorusTray/
  Program.cs              entry point, command line, self-test
  AppInfo.cs              name, version, paths
  Settings.cs             language setting (HKCU)
  Localization.cs         English and French strings
  Core/TrayPromoter.cs    the icon watcher (Windows 11) and the Windows 10 switch
  Tray/TrayApp.cs         notification area icon and menu
  Tray/HorusIcon.cs       loads the embedded icon
  Setup/Installer.cs      per-user install, autostart, Installed apps entry, uninstall
  Setup/Updater.cs        GitHub Releases update check and download
  Setup/Instance.cs       single instance, stopping the running copy for updates
  Resources/HorusTray.ico the Eye of Horus (generated by tools/make-icon.py)
tests/smoke.ps1           install / update / uninstall tests run by CI
install.ps1               the irm | iex installer
```

Build locally (Windows, Linux or macOS with the .NET 8 SDK):

```
dotnet build src/HorusTray/HorusTray.csproj -c Release -o out
```

### Releasing

1. Bump the version in `version.txt`.
2. Add a section for it at the top of `CHANGELOG.md`.
3. Push to `main`.

CI builds and tests the exe on Windows, then creates the `vX.Y.Z` release with `HorusTray.exe`, its SHA-256 and `install.ps1`. Installed copies find it through *Check for updates*.

## License

[MIT](LICENSE) © 2026 BinaryRulez
