# PelShot

A fast, modern screenshot and annotation tool for Windows built with C# (.NET 8 WinForms).

## What's New in v2.5.0
- **Unified Smart Overlay (`Ctrl+Shift+S`):** One shortcut for everything. Hover over any window or active browser tab to highlight it, **click once to snap**, or **drag** to select any custom area.
- **Active Browser Tab Capture (2 Modes):**
  - **Browser Tab (Instant):** Automatically detects the active browser's web content viewport (Edge, Chrome, Brave, Firefox, Opera, Vivaldi) excluding tabs and address bar, then opens directly in the annotation toolbar.
  - **Full Page Scroll:** Automatically scrolls the active browser tab from top to bottom, stitches overlapping frames (handling sticky headers), and opens a scrollable preview window with Copy (`Ctrl+C`) and Save (`Ctrl+S`).
- **Instant `Esc` Close Fix:** Overlay now forces foreground keyboard focus via Win32 `AttachThreadInput` + `SetForegroundWindow`, so pressing `Esc` closes the overlay immediately without clicking first.

## Build & Release with GitHub Actions
1. Extract this ZIP archive and upload all files (including the hidden `.github` folder) to your GitHub repository (`main` branch).
2. Open the **Actions** tab and wait for **Build PelShot Installer** to finish.
3. Download **`PelShot-Setup-2.5.0.exe`** from **Releases** (or **Artifacts**).
