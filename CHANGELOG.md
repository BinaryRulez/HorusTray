# Changelog

All notable changes to HorusTray. Versions follow [Semantic Versioning](https://semver.org/).
CI publishes a GitHub release for each version listed here when `version.txt` is bumped on `main`.

## [1.1.0] - 2026-12-27

- Updates work the same way as in the other BinaryRulez apps. When one is found, click the notification to install it.
- Too late to click? *Install update x.y.z* stays in the right-click menu, next to *Check for updates*.
- If the update has been withdrawn in the meantime, a message says so and the menu entry goes away.

## [1.0.0] - 2026-12-06

First release, replacing the original `OeilHorus` PowerShell script.

- Keeps every notification area icon visible, new ones included (Windows 11 per-icon setting, Windows 10 "Always show all icons").
- Event-driven, no polling: 0 % CPU at idle and a few MB of memory.
- Single exe that installs itself per user on double-click, no admin rights needed.
- Starts with the Windows session; *Quit* stops it and turns off autostart.
- Listed in *Installed apps* with a clean uninstaller; Start menu shortcut.
- Updates from the tray menu or with `irm https://raw.githubusercontent.com/BinaryRulez/HorusTray/main/install.ps1 | iex`, verified with SHA-256.
- English and French interface: Windows language by default, selectable in the menu.
- Removes the original `OeilHorus` script install automatically.
