using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class UpdateDialogForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private enum DialogState
    {
        Checking,
        UpToDate,
        Available,
        Downloading,
        Error
    }

    private readonly Icon _appIcon;
    private readonly Action _exitApp;
    private readonly CancellationTokenSource _cts = new();

    private DialogState _state = DialogState.Checking;
    private UpdateCheckResult? _result;
    private int _downloadPercent;
    private string _statusDetail = "Contacting GitHub Releases...";

    private float _dpiScale = 1f;
    private Rectangle _closeIconRect;
    private Rectangle _primaryBtnRect;
    private Rectangle _secondaryBtnRect;

    private bool _hoverCloseIcon;
    private bool _hoverPrimary;
    private bool _hoverSecondary;

    public UpdateDialogForm(Icon appIcon, Action exitApp)
    {
        _appIcon = appIcon;
        _exitApp = exitApp;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "PelShot Updater";
        Icon = appIcon;
        BackColor = Color.FromArgb(20, 20, 27);

        RecalculateLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void RecalculateLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);
        Size = new Size(S(460), S(254));
        _closeIconRect = new Rectangle(Width - S(42), S(14), S(28), S(28));
        _primaryBtnRect = new Rectangle(Width - S(156), Height - S(56), S(132), S(36));
        _secondaryBtnRect = new Rectangle(Width - S(264), Height - S(56), S(98), S(36));

        if (IsHandleCreated)
        {
            using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), S(16));
            Region = new Region(path);
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RecalculateLayout();
        NativeUiHelper.ApplyModernWindowStyle(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        RecalculateLayout();
        Invalidate();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await RunCheckAsync();
    }

    private async Task RunCheckAsync()
    {
        _state = DialogState.Checking;
        _statusDetail = $"Checking github.com/{NativeUiHelper.GitHubOwner}/{NativeUiHelper.GitHubRepo}...";
        Invalidate();

        _result = await UpdateChecker.CheckForUpdatesAsync(_cts.Token);
        if (IsDisposed) return;

        if (!_result.IsSuccess)
        {
            _state = DialogState.Error;
            _statusDetail = _result.ErrorMessage ?? "Could not check for updates.";
        }
        else if (_result.IsUpdateAvailable)
        {
            _state = DialogState.Available;
            _statusDetail = string.IsNullOrWhiteSpace(_result.ReleaseNotes)
                ? $"A new release (v{_result.LatestVersion}) is ready to install."
                : _result.ReleaseNotes;
        }
        else
        {
            _state = DialogState.UpToDate;
            _statusDetail = $"You are running the latest version (v{NativeUiHelper.AppVersion}).";
        }

        Invalidate();
    }

    private async Task StartDownloadAndInstallAsync()
    {
        if (_result == null) return;

        if (string.IsNullOrEmpty(_result.InstallerDownloadUrl))
        {
            UpdateChecker.OpenUrl(_result.ReleasePageUrl);
            Close();
            return;
        }

        _state = DialogState.Downloading;
        _downloadPercent = 0;
        _statusDetail = $"Downloading {_result.InstallerFileName ?? "installer"}...";
        Invalidate();

        try
        {
            var progress = new Progress<int>(pct =>
            {
                if (!IsDisposed)
                {
                    _downloadPercent = pct;
                    Invalidate();
                }
            });

            string installerPath = await UpdateChecker.DownloadInstallerAsync(
                _result.InstallerDownloadUrl,
                _result.InstallerFileName ?? $"PelShot-Setup-{_result.LatestVersion}.exe",
                progress,
                _cts.Token);

            if (IsDisposed) return;

            _statusDetail = "Launching installer...";
            Invalidate();
            UpdateChecker.LaunchInstallerAndExit(installerPath, _exitApp);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _state = DialogState.Error;
            _statusDetail = $"Download failed: {ex.Message}";
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && _state != DialogState.Downloading)
        {
            Close();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool hi = _closeIconRect.Contains(e.Location) && _state != DialogState.Downloading;
        bool hp = _primaryBtnRect.Contains(e.Location) && _state != DialogState.Checking && _state != DialogState.Downloading;
        bool hs = HasSecondaryButton() && _secondaryBtnRect.Contains(e.Location);

        if (hi != _hoverCloseIcon || hp != _hoverPrimary || hs != _hoverSecondary)
        {
            _hoverCloseIcon = hi;
            _hoverPrimary = hp;
            _hoverSecondary = hs;
            Cursor = (hi || hp || hs) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override async void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_closeIconRect.Contains(e.Location) && _state != DialogState.Downloading)
        {
            Close();
            return;
        }

        if (HasSecondaryButton() && _secondaryBtnRect.Contains(e.Location))
        {
            Close();
            return;
        }

        if (_primaryBtnRect.Contains(e.Location))
        {
            switch (_state)
            {
                case DialogState.UpToDate:
                    Close();
                    return;
                case DialogState.Available:
                    await StartDownloadAndInstallAsync();
                    return;
                case DialogState.Error:
                    if (_result != null)
                    {
                        UpdateChecker.OpenUrl(_result.ReleasePageUrl);
                    }
                    Close();
                    return;
            }
        }

        if (e.Y < S(70))
        {
            NativeUiHelper.ReleaseCapture();
            NativeUiHelper.SendMessage(Handle, NativeUiHelper.WmNclButtonDown, NativeUiHelper.HtCaption, 0);
        }
    }

    private bool HasSecondaryButton() => _state is DialogState.Available or DialogState.Error;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, S(16)))
        using (var bg = new SolidBrush(Color.FromArgb(20, 20, 27)))
        using (var border = new Pen(Color.FromArgb(56, 56, 70), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        // Header
        g.DrawIcon(_appIcon, new Rectangle(S(24), S(20), S(24), S(24)));

        using var sfLeft = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var sfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        string heading = _state switch
        {
            DialogState.Checking => "Checking for Updates",
            DialogState.UpToDate => "PelShot is Up to Date",
            DialogState.Available => $"Update Available (v{_result?.LatestVersion})",
            DialogState.Downloading => $"Downloading Update ({_downloadPercent}%)",
            _ => "Update Check"
        };

        using (var titleFont = new Font("Segoe UI", 11.5f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 252)))
        {
            g.DrawString(heading, titleFont, titleBrush, new RectangleF(S(58), S(18), Width - S(110), S(28)), sfLeft);
        }

        // Close X icon
        if (_state != DialogState.Downloading)
        {
            if (_hoverCloseIcon)
            {
                using var hp = DrawingHelpers.CreateRoundedRectPath(_closeIconRect, S(8));
                using var hb = new SolidBrush(Color.FromArgb(42, 42, 54));
                g.FillPath(hb, hp);
            }
            using var xPen = new Pen(_hoverCloseIcon ? Color.White : Color.FromArgb(152, 152, 172), NativeUiHelper.ScaleF(1.7f, _dpiScale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            int cx = _closeIconRect.X + _closeIconRect.Width / 2;
            int cy = _closeIconRect.Y + _closeIconRect.Height / 2;
            int arm = S(5);
            g.DrawLine(xPen, cx - arm, cy - arm, cx + arm, cy + arm);
            g.DrawLine(xPen, cx + arm, cy - arm, cx - arm, cy + arm);
        }

        using (var divPen = new Pen(Color.FromArgb(40, 40, 52), 1f))
        {
            g.DrawLine(divPen, S(24), S(60), Width - S(24), S(60));
        }

        // Body message
        using (var bodyFont = new Font("Segoe UI", 9.2f, FontStyle.Regular))
        using (var bodyBrush = new SolidBrush(Color.FromArgb(196, 196, 214)))
        using (var sfWrap = new StringFormat { Trimming = StringTrimming.EllipsisWord })
        {
            g.DrawString(_statusDetail, bodyFont, bodyBrush, new RectangleF(S(24), S(76), Width - S(48), S(76)), sfWrap);
        }

        // Download progress bar
        if (_state == DialogState.Downloading)
        {
            var track = new Rectangle(S(24), S(156), Width - S(48), S(10));
            using var trackPath = DrawingHelpers.CreateRoundedRectPath(track, S(5));
            using var trackBg = new SolidBrush(Color.FromArgb(40, 40, 52));
            g.FillPath(trackBg, trackPath);

            int fillW = Math.Max(S(10), (int)(track.Width * (_downloadPercent / 100.0)));
            var fill = new Rectangle(track.X, track.Y, fillW, track.Height);
            using var fillPath = DrawingHelpers.CreateRoundedRectPath(fill, S(5));
            using var fillBrush = new SolidBrush(OverlayToolbar.AccentCoral);
            g.FillPath(fillBrush, fillPath);
        }

        // Action buttons
        using var btnFont = new Font("Segoe UI", 9f, FontStyle.Bold);

        if (HasSecondaryButton())
        {
            using var secPath = DrawingHelpers.CreateRoundedRectPath(_secondaryBtnRect, S(9));
            using var secBg = new SolidBrush(_hoverSecondary ? Color.FromArgb(44, 44, 58) : Color.FromArgb(30, 30, 40));
            using var secBorder = new Pen(Color.FromArgb(62, 62, 78), 1f);
            using var secText = new SolidBrush(Color.FromArgb(228, 228, 240));
            g.FillPath(secBg, secPath);
            g.DrawPath(secBorder, secPath);
            g.DrawString("Close", btnFont, secText, _secondaryBtnRect, sfCenter);
        }

        if (_state != DialogState.Checking && _state != DialogState.Downloading)
        {
            string primaryLabel = _state switch
            {
                DialogState.Available => "Update Now",
                DialogState.Error => "Open GitHub",
                _ => "Close"
            };
            using var priPath = DrawingHelpers.CreateRoundedRectPath(_primaryBtnRect, S(9));
            using var priBrush = new SolidBrush(_hoverPrimary ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral);
            g.FillPath(priBrush, priPath);
            g.DrawString(primaryLabel, btnFont, Brushes.White, _primaryBtnRect, sfCenter);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts.Cancel();
            _cts.Dispose();
        }
        base.Dispose(disposing);
    }
}
