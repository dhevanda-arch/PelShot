# PelShot

A fast, modern screenshot and annotation tool for Windows built with C# (.NET 8 WinForms).

## What's New in v2.2.0
- **Per-Monitor DPI-Aware UI:** Fixed text clipping, overlapping shortcuts, and cramped layouts across 100%–200% Windows display scaling in the Tray Popup, About dialog, Toast, and Capture Toolbar.
- **Refined Minimal Design:** Cleaner Tray Popup and open-layout About dialog with generous spacing and hairline dividers.
- **Readable Text Badges + Inline Editing:** Text annotations now render inside a high-contrast rounded pill shape with automatic text contrast. Click any existing text badge in Text mode (or double-click in Select mode) to edit it, or drag it in Select mode to move it.
- **Check for Updates via GitHub Releases:** Built-in updater accessible from the Tray Popup and About dialog, plus automated GitHub Releases publishing in GitHub Actions.
- **Seamless Installer Upgrades:** Installer now terminates any background `PelShot.exe` tray instance automatically before updating.

## Build & Release with GitHub Actions
1. Extract this ZIP archive and upload all files (including the hidden `.github` folder) to your GitHub repository (`main` branch).
2. Open the **Actions** tab and wait for **Build PelShot Installer** to finish.
3. Download **`PelShot-Setup-2.2.0.exe`** from **Releases** (or **Artifacts**).
   - *Note:* For **Check for Updates** to work directly from the app without authentication, set your GitHub repository visibility to **Public**.
