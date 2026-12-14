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
    private ScrollCaptureResultForm? _scrollResultForm;
    private bool _isCapturing;

    public TrayAppContext()
    {
        _appIcon = NativeUiHelper.LoadAppIcon();

        _popupMenu = new TrayPopupForm(
            _appIcon,
            IsStartupEnabled,
            StartCapture,
            ToggleStartup,
            ShowCheckUpdates,
            ShowAbout,
            ExitApp);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "PelShot — Press Ctrl+Shift+S to capture",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => StartCapture();
        _trayIcon.MouseUp += OnTrayMouseUp;

        _hotKey = new HotKeyManager();
        _hotKey.HotKeyPressed += StartCapture;

        if (!_hotKey.Register(HotKeyManager.ModControl | HotKeyManager.ModShift, Keys.S))
        {
            MessageBox.Show(
                "Could not register global shortcut Ctrl+Shift+S (it may already be in use by another app).\nYou can still capture by double-clicking the PelShot tray icon.",
                "PelShot",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void OnTrayMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            _popupMenu.ShowAtCursor();
        }
    }

    private async void StartCapture()
    {
        if (_isCapturing) return;
        _isCapturing = true;

        try
        {
            if (_popupMenu.Visible)
            {
                _popupMenu.Hide();
            }

            // Detect visible windows & active browser BEFORE showing overlay
            Rectangle bounds = SystemInformation.VirtualScreen;
            IntPtr fgHwnd = NativeUiHelper.GetForegroundWindow();
            List<SnapTarget> targets = WindowDetector.CaptureVisibleTargets(bounds);
            SnapTarget? activeBrowser = WindowDetector.FindActiveBrowser(targets, fgHwnd);

            using var screenBmp = new Bitmap(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(screenBmp))
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }

            SnapTarget? requestedScrollTarget = null;
            string? overlayStatus = null;

            using (var overlay = new CaptureOverlayForm(screenBmp, bounds, targets, activeBrowser))
            {
                overlay.ShowDialog();
                requestedScrollTarget = overlay.RequestedScrollTarget;
                overlayStatus = overlay.StatusMessage;
            }

            if (requestedScrollTarget != null)
            {
                await RunFullPageScrollCaptureAsync(requestedScrollTarget);
            }
            else if (!string.IsNullOrEmpty(overlayStatus))
            {
                ShowToast(overlayStatus);
            }
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private async Task RunFullPageScrollCaptureAsync(SnapTarget browserTarget)
    {
        using var cts = new CancellationTokenSource();
        using var progressForm = new ScrollProgressForm(cts);
        progressForm.Show();

        var progress = new Progress<string>(msg => progressForm.UpdateStatus(msg));
        using var result = await ScrollingCapturer.CaptureActiveTabAsync(browserTarget, progress, cts.Token);

        progressForm.Close();

        if (result.IsSuccess && result.Image != null)
        {
            _scrollResultForm?.Dispose();
            _scrollResultForm = new ScrollCaptureResultForm(_appIcon, result.Image, browserTarget.Title, ShowToast);
            _scrollResultForm.Show();
        }
        else if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            ShowToast(result.ErrorMessage);
        }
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
        _scrollResultForm?.Dispose();
        _hotKey.Dispose();
        Application.Exit();
    }
}
