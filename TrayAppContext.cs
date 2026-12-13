using Microsoft.Win32;

namespace PelShot;

public sealed class TrayAppContext : ApplicationContext
{
    private const string StartupRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "PelShot";

    private readonly NotifyIcon _trayIcon;
    private readonly HotKeyManager _hotKey;
    private readonly ToolStripMenuItem _startupItem;
    private bool _isCapturing;

    public TrayAppContext()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
            ShowImageMargin = true,
            Padding = new Padding(0, 4, 0, 4)
        };

        var captureItem = new ToolStripMenuItem("Capture Screenshot  (Ctrl+Shift+S)", null, (_, _) => StartCapture())
        {
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };

        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup())
        {
            Checked = IsStartupEnabled()
        };

        var aboutItem = new ToolStripMenuItem("About PelShot", null, (_, _) => ShowAbout());
        var exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitApp());

        menu.Items.Add(captureItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupItem);
        menu.Items.Add(aboutItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        Icon appIcon = !string.IsNullOrEmpty(Environment.ProcessPath)
            ? Icon.ExtractAssociatedIcon(Environment.ProcessPath) ?? SystemIcons.Application
            : SystemIcons.Application;

        _trayIcon = new NotifyIcon
        {
            Icon = appIcon,
            Text = "PelShot — Press Ctrl+Shift+S to capture",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => StartCapture();

        _hotKey = new HotKeyManager();
        _hotKey.HotKeyPressed += StartCapture;

        // To use PrintScreen instead, change to: _hotKey.Register(0, Keys.PrintScreen)
        if (!_hotKey.Register(HotKeyManager.ModControl | HotKeyManager.ModShift, Keys.S))
        {
            MessageBox.Show(
                "Could not register global shortcut Ctrl+Shift+S (it may already be in use by another app).\nYou can still capture by double-clicking the PelShot tray icon.",
                "PelShot",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void StartCapture()
    {
        if (_isCapturing) return;
        _isCapturing = true;

        try
        {
            Rectangle bounds = SystemInformation.VirtualScreen;
            using var screenBmp = new Bitmap(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(screenBmp))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }

            using var overlay = new CaptureOverlayForm(screenBmp, bounds);
            overlay.ShowDialog();

            if (!string.IsNullOrEmpty(overlay.StatusMessage))
            {
                _trayIcon.ShowBalloonTip(1800, "PelShot", overlay.StatusMessage, ToolTipIcon.None);
            }
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryPath, false);
        return key?.GetValue(AppName) is string value && !string.IsNullOrEmpty(value);
    }

    private void ToggleStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryPath, true);
            if (key == null) return;

            if (IsStartupEnabled())
            {
                key.DeleteValue(AppName, false);
                _startupItem.Checked = false;
            }
            else if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
                _startupItem.Checked = true;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to update startup setting: {ex.Message}", "PelShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void ShowAbout()
    {
        MessageBox.Show(
            "PelShot v2.0.0\n\nFast, lightweight screenshot & annotation tool for Windows.\n\n" +
            "Shortcuts:\n" +
            "  • Ctrl+Shift+S — Capture screen\n" +
            "  • V / P / L / A / R / H / T / B — Switch tools\n" +
            "  • Mouse Wheel — Adjust brush thickness\n" +
            "  • Ctrl+Z / Ctrl+Y — Undo / Redo\n" +
            "  • Ctrl+C — Copy to clipboard\n" +
            "  • Ctrl+S — Save as PNG / JPG\n" +
            "  • Esc — Cancel",
            "About PelShot",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ExitApp()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _hotKey.Dispose();
        Application.Exit();
    }
}
