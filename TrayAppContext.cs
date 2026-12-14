using Microsoft.Win32;

namespace PelShot;

public sealed class TrayAppContext : ApplicationContext
{
    private const string StartupRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "PelShot";

    private readonly AppSettings _settings;
    private readonly Icon _appIcon;
    private readonly NotifyIcon _trayIcon;
    private readonly HotKeyManager _hotKey;
    private readonly TrayPopupForm _popupMenu;
    private AboutForm? _aboutForm;
    private UpdateDialogForm? _updateForm;
    private ScrollCaptureResultForm? _scrollResultForm;
    private System.Windows.Forms.Timer? _startupToastTimer;
    private bool _isCapturing;

    public TrayAppContext(bool showUpdatedToast = false)
    {
        _settings = AppSettings.Load();
        _appIcon = NativeUiHelper.LoadAppIcon();

        _popupMenu = new TrayPopupForm(
            _appIcon,
            IsStartupEnabled,
            () => _settings.ShortcutMode,
            StartCapture,
            ToggleStartup,
            CycleShortcutMode,
            ShowCheckUpdates,
            ShowAbout,
            ExitApp);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = BuildTrayTooltip(_settings.ShortcutMode),
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => StartCapture();
        _trayIcon.MouseUp += OnTrayMouseUp;

        _hotKey = new HotKeyManager();
        _hotKey.HotKeyPressed += StartCapture;

        var failed = _hotKey.ApplyMode(_settings.ShortcutMode);
        if (failed.Count > 0)
        {
            ShowShortcutWarning(failed);
        }

        if (showUpdatedToast)
        {
            _startupToastTimer = new System.Windows.Forms.Timer { Interval = 450 };
            _startupToastTimer.Tick += (_, _) =>
            {
                _startupToastTimer?.Stop();
                _startupToastTimer?.Dispose();
                _startupToastTimer = null;
                ShowToast($"PelShot updated to v{NativeUiHelper.AppVersion}", 3200);
            };
            _startupToastTimer.Start();
        }
    }

    private static string BuildTrayTooltip(ShortcutMode mode) => mode switch
    {
        ShortcutMode.PrintScreen => "PelShot — Press PrintScreen to capture",
        ShortcutMode.Both => "PelShot — Ctrl+Shift+S or PrtSc to capture",
        _ => "PelShot — Press Ctrl+Shift+S to capture"
    };

    private void CycleShortcutMode()
    {
        _settings.ShortcutMode = AppSettings.NextMode(_settings.ShortcutMode);
        _settings.Save();

        var failed = _hotKey.ApplyMode(_settings.ShortcutMode);
        _trayIcon.Text = BuildTrayTooltip(_settings.ShortcutMode);

        if (failed.Count > 0)
        {
            ShowToast($"Could not bind {string.Join(", ", failed)} (in use by Windows/another app).", 3200);
        }
        else
        {
            ShowToast($"Shortcut set to {AppSettings.GetDisplayLabel(_settings.ShortcutMode)}.", 2000);
        }
    }

    private static void ShowShortcutWarning(List<string> failed)
    {
        string list = string.Join(", ", failed);
        string extra = failed.Contains("PrintScreen")
            ? "\nTip: Disable 'Use the Print Screen key to open screen capture' in Windows Settings > Accessibility > Keyboard."
            : string.Empty;

        MessageBox.Show(
            $"Could not register global shortcut: {list} (already in use by another app).{extra}\nYou can still capture by double-clicking the PelShot tray icon.",
            "PelShot",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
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
            Rectangle requestedScrollRegion = Rectangle.Empty;
            string? overlayStatus = null;

            using (var overlay = new CaptureOverlayForm(screenBmp, bounds, targets, activeBrowser))
            {
                overlay.ShowDialog();
                requestedScrollTarget = overlay.RequestedScrollTarget;
                requestedScrollRegion = overlay.RequestedScrollRegion;
                overlayStatus = overlay.StatusMessage;
            }

            if (requestedScrollTarget != null)
            {
                await RunScrollCaptureAsync(requestedScrollTarget.ScreenContentBounds, requestedScrollTarget.WindowHandle, requestedScrollTarget.Title);
            }
            else if (requestedScrollRegion.Width > 80 && requestedScrollRegion.Height > 100)
            {
                await RunScrollCaptureAsync(requestedScrollRegion, IntPtr.Zero, "Selected Region");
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

    private async Task RunScrollCaptureAsync(Rectangle screenRegion, IntPtr focusHwnd, string title)
    {
        using var cts = new CancellationTokenSource();
        using var progressForm = new ScrollProgressForm(cts);
        progressForm.Show();

        var progress = new Progress<string>(msg => progressForm.UpdateStatus(msg));
        using var result = await ScrollingCapturer.CaptureRegionAsync(screenRegion, focusHwnd, progress, cts.Token);

        progressForm.Close();

        if (result.IsSuccess && result.Image != null)
        {
            _scrollResultForm?.Dispose();
            _scrollResultForm = new ScrollCaptureResultForm(_appIcon, result.Image, title, msg => ShowToast(msg));
            _scrollResultForm.Show();
        }
        else if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            ShowToast(result.ErrorMessage);
        }
    }

    private static void ShowToast(string message, int durationMs = 2000)
    {
        var toast = new ToastForm("PelShot", message, durationMs);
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
        _startupToastTimer?.Stop();
        _startupToastTimer?.Dispose();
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
