using Microsoft.Win32;

namespace PelShot;

public sealed class TrayAppContext : ApplicationContext
{
    private const string StartupRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "PelShot";

    private readonly Icon _appIcon;
    private readonly NotifyIcon _trayIcon;
    private readonly HotKeyManager _hotKey;
    private readonly TrayPopupForm _popupMenu;
    private AboutForm? _aboutForm;
    private UpdateDialogForm? _updateForm;
    private WebsiteCaptureForm? _websiteCaptureForm;
    private bool _isCapturing;

    public TrayAppContext()
    {
        _appIcon = NativeUiHelper.LoadAppIcon();

        _popupMenu = new TrayPopupForm(
            _appIcon,
            IsStartupEnabled,
            StartCapture,
            ShowWebsiteCapture,
            ToggleStartup,
            ShowCheckUpdates,
            ShowAbout,
            ExitApp);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "PelShot — Ctrl+Shift+S (Screen) | Ctrl+Shift+W (Web)",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => StartCapture();
        _trayIcon.MouseUp += OnTrayMouseUp;

        _hotKey = new HotKeyManager();
        _hotKey.HotKeyPressed += OnHotKeyPressed;

        if (!_hotKey.Register(HotKeyManager.HotKeyCaptureScreen, HotKeyManager.ModControl | HotKeyManager.ModShift, Keys.S))
        {
            MessageBox.Show(
                "Could not register global shortcut Ctrl+Shift+S (it may already be in use by another app).\nYou can still capture by double-clicking the PelShot tray icon.",
                "PelShot",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        // Best-effort secondary shortcut for Website Capture
        _ = _hotKey.Register(HotKeyManager.HotKeyCaptureWebsite, HotKeyManager.ModControl | HotKeyManager.ModShift, Keys.W);
    }

    private void OnHotKeyPressed(int id)
    {
        if (id == HotKeyManager.HotKeyCaptureScreen)
        {
            StartCapture();
        }
        else if (id == HotKeyManager.HotKeyCaptureWebsite)
        {
            ShowWebsiteCapture();
        }
    }

    private void OnTrayMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            _popupMenu.ShowAtCursor();
        }
    }

    private void StartCapture()
    {
        if (_isCapturing) return;
        _isCapturing = true;

        try
        {
            if (_popupMenu.Visible)
            {
                _popupMenu.Hide();
            }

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
                ShowToast(overlay.StatusMessage);
            }
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private void ShowWebsiteCapture()
    {
        if (_popupMenu.Visible)
        {
            _popupMenu.Hide();
        }

        if (_websiteCaptureForm != null && !_websiteCaptureForm.IsDisposed)
        {
            _websiteCaptureForm.Activate();
            return;
        }

        _websiteCaptureForm = new WebsiteCaptureForm(_appIcon, ShowToast);
        _websiteCaptureForm.Show();
    }

    private static void ShowToast(string message)
    {
        var toast = new ToastForm("PelShot", message);
        toast.Show();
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
            }
            else if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Unable to update startup setting: {ex.Message}", "PelShot", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowCheckUpdates()
    {
        if (_updateForm != null && !_updateForm.IsDisposed)
        {
            _updateForm.Activate();
            return;
        }

        _updateForm = new UpdateDialogForm(_appIcon, ExitApp);
        _updateForm.Show();
    }

    private void ShowAbout()
    {
        if (_aboutForm != null && !_aboutForm.IsDisposed)
        {
            _aboutForm.Activate();
            return;
        }

        _aboutForm = new AboutForm(_appIcon, ShowCheckUpdates);
        _aboutForm.Show();
    }

    private void ExitApp()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _popupMenu.Dispose();
        _aboutForm?.Dispose();
        _updateForm?.Dispose();
        _websiteCaptureForm?.Dispose();
        _hotKey.Dispose();
        Application.Exit();
    }
}
