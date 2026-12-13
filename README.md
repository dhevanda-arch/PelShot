# PelShot

A fast, modern screenshot and annotation tool for Windows built with C# (.NET 8 WinForms).

## Features
- **Global Shortcut (`Ctrl+Shift+S`):** Freeze any screen (including multi-monitor setups) and select a region.
- **Resizable & Movable Selection:** Drag any of the 8 handles to fine-tune your capture area, or move it freely.
- **Full Annotation Toolkit:**
  - **Pen (`P`)** — Freehand drawing
  - **Line (`L`)** — Straight lines
  - **Arrow (`A`)** — Clean pointer arrows
  - **Rectangle (`R`)** — Highlight boxes
  - **Highlighter (`H`)** — Semi-transparent marker strokes
  - **Text (`T`)** — Type labels directly on your screenshot
  - **Blur / Pixelate (`B`)** — Mosaic censor for sensitive information
- **Color Palette & Brush Thickness:** Pick from 7 curated colors or any custom color, and scroll the mouse wheel to adjust stroke size (`1–18 px`).
- **Undo / Redo (`Ctrl+Z` / `Ctrl+Y`)**
- **Quick Export:** Copy directly to clipboard (`Ctrl+C`) or save as PNG/JPG (`Ctrl+S`).
- **Modern Dark UI:** Custom-painted floating toolbar with vector icons, tooltips, and a dark-themed System Tray menu with a **Start with Windows** toggle.

## Build Installer Automatically with GitHub Actions
1. Extract this ZIP archive and upload all files (including the `.github` folder) to your GitHub repository (`main` branch).
2. Open the **Actions** tab in your repository.
3. Wait for the **Build PelShot Installer** workflow to complete (~2–3 minutes).
4. Click the completed run, scroll to **Artifacts**, and download **`PelShot-Installer`** containing **`PelShot-Setup-2.0.0.exe`**.
