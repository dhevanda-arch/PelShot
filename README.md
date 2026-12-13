# PelShot

A fast, modern screenshot and annotation tool for Windows built with C# (.NET 8 WinForms).

## What's New in v2.4.0
- **Website Screen Capture (`Ctrl+Shift+W` or Tray Menu):** Capture any website URL in **Full Page** (full scrolling height) or **Viewport** mode across **Desktop (`1440×900`)**, **Laptop (`1280×800`)**, and **Mobile (`390×844`)** presets.
- **Zero Extra Dependencies:** Uses your local Windows Microsoft Edge (or Chrome/Brave) in isolated headless mode via native .NET 8 DevTools Protocol (`ClientWebSocket`) with instant preview, **Copy to Clipboard**, and **Save PNG/JPG**.
- **Smart Clipboard Auto-Fill:** Automatically fills the URL bar if your clipboard already contains a web link.

## Build & Release with GitHub Actions
1. Extract this ZIP archive and upload all files (including the hidden `.github` folder) to your GitHub repository (`main` branch).
2. Open the **Actions** tab and wait for **Build PelShot Installer** to finish.
3. Download **`PelShot-Setup-2.4.0.exe`** from **Releases** (or **Artifacts**).
