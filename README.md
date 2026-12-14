# PelShot

A fast, modern screenshot and annotation tool for Windows built with C# (.NET 8 WinForms).

## What's New in v2.6.0
- **Auto-Launch & Update Toast:** Silent updates via **Check for Updates** now automatically relaunch PelShot and display a confirmation toast (`PelShot updated to v2.6.0`).
- **Upgraded Scroll Stitcher + Region Scroll Capture:**
  - Dynamic scroll-zone detection automatically masks fixed sidebars and sticky headers/footers, paired with edge/contrast-weighted strip matching to prevent skipped rows or duplicated sidebars on dark themes.
  - **Region Scroll Capture:** Select any specific scrollable area (such as a single column or chat panel) and click the **Scroll Capture** button in the floating toolbar.
- **Configurable Global Shortcut:** Switch between **`Ctrl+Shift+S`**, **`PrintScreen`**, or **Both** directly from the Tray Popup menu (persisted in `%LOCALAPPDATA%\PelShot\settings.json`).
- **Reliable Tray Popup Dismissal:** Clicking anywhere outside the Tray Popup now consistently closes it even when the Windows taskbar retains focus.

## Build & Release with GitHub Actions
1. Extract this ZIP archive and upload all files (including the hidden `.github` folder) to your GitHub repository (`main` branch).
2. Open the **Actions** tab and wait for **Build PelShot Installer** to finish.
3. Download **`PelShot-Setup-2.6.0.exe`** from **Releases** (or **Artifacts**).
