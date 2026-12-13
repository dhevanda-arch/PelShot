using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PelShot;

public sealed class WebsiteCaptureForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private enum HoverTarget
    {
        None,
        CloseIcon,
        ModeFullPage,
        ModeViewport,
        PresetDesktop,
        PresetLaptop,
        PresetMobile,
        BtnCopy,
        BtnSave,
        BtnCapture
    }

    private readonly Icon _appIcon;
    private readonly Action<string> _onNotify;
    private readonly TextBox _urlBox;

    private CancellationTokenSource? _captureCts;
    private Bitmap? _capturedBitmap;
    private string _capturedHost = "website";

    private bool _fullPage = true;
    private WebsiteViewportPreset _preset = WebsiteViewportPreset.Desktop;
    private bool _isCapturing;
    private string _statusMessage = "Enter a URL to capture full-page or viewport screenshots.";
    private bool _isErrorStatus;

    private float _dpiScale = 1f;
    private Rectangle _closeIconRect;
    private Rectangle _urlContainerRect;
    private Rectangle _modeFullRect;
    private Rectangle _modeVpRect;
    private Rectangle _presetDesktopRect;
    private Rectangle _presetLaptopRect;
    private Rectangle _presetMobileRect;
    private Rectangle _previewRect;
    private Rectangle _copyBtnRect;
    private Rectangle _saveBtnRect;
    private Rectangle _captureBtnRect;

    private HoverTarget _hovered = HoverTarget.None;

    public WebsiteCaptureForm(Icon appIcon, Action<string> onNotify)
    {
        _appIcon = appIcon;
        _onNotify = onNotify;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "PelShot — Capture Website";
        Icon = appIcon;
        BackColor = Color.FromArgb(20, 20, 27);

        _urlBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(28, 28, 37),
            ForeColor = Color.FromArgb(242, 242, 250),
            PlaceholderText = "https://example.com"
        };
        _urlBox.KeyDown += async (_, args) =>
        {
            if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                await StartCaptureAsync();
            }
        };
        Controls.Add(_urlBox);

        TryPrefillUrlFromClipboard();
        RecalculateLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void TryPrefillUrlFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText().Trim();
                if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (Uri.TryCreate(text, UriKind.Absolute, out _))
                    {
                        _urlBox.Text = text;
                    }
                }
            }
        }
        catch
        {
            // Ignore clipboard access contention
        }
    }

    private void RecalculateLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);

        int w = S(540);
        int h = S(496);
        Size = new Size(w, h);

        int pad = S(24);
        int innerW = w - pad * 2;

        _closeIconRect = new Rectangle(w - S(42), S(16), S(28), S(28));

        // URL input container
        _urlContainerRect = new Rectangle(pad, S(68), innerW, S(40));
        _urlBox.Font = new Font("Segoe UI", 10f, FontStyle.Regular);
        int boxHeight = _urlBox.PreferredHeight;
        _urlBox.Bounds = new Rectangle(
            _urlContainerRect.X + S(14),
            _urlContainerRect.Y + (_urlContainerRect.Height - boxHeight) / 2,
            _urlContainerRect.Width - S(28),
            boxHeight);

        // Mode & Viewport row
        int optY = _urlContainerRect.Bottom + S(14);
        int optH = S(32);
        int gap = S(6);

        int modeW = S(86);
        _modeFullRect = new Rectangle(pad, optY, modeW, optH);
        _modeVpRect = new Rectangle(_modeFullRect.Right + gap, optY, S(86), optH);

        int presetW = S(86);
        int presetTotalW = presetW * 3 + gap * 2;
        int presetStartX = w - pad - presetTotalW;
        _presetDesktopRect = new Rectangle(presetStartX, optY, presetW, optH);
        _presetLaptopRect = new Rectangle(_presetDesktopRect.Right + gap, optY, presetW, optH);
        _presetMobileRect = new Rectangle(_presetLaptopRect.Right + gap, optY, presetW, optH);

        // Preview canvas
        int previewTop = optY + optH + S(16);
        int footerTop = h - S(62);
        _previewRect = new Rectangle(pad, previewTop, innerW, footerTop - previewTop - S(16));

        // Footer buttons
        int btnH = S(36);
        int btnY = footerTop + S(12);
        _captureBtnRect = new Rectangle(w - pad - S(120), btnY, S(120), btnH);
        _saveBtnRect = new Rectangle(_captureBtnRect.Left - S(10) - S(94), btnY, S(94), btnH);
        _copyBtnRect = new Rectangle(_saveBtnRect.Left - S(8) - S(86), btnY, S(86), btnH);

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

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _urlBox.Focus();
        _urlBox.SelectAll();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            if (_isCapturing)
            {
                _captureCts?.Cancel();
            }
            else
            {
                Close();
            }
            return;
        }

        if (_capturedBitmap != null && e.Control && e.KeyCode == Keys.C && !_urlBox.Focused)
        {
            CopyCapturedImage();
            return;
        }
        if (_capturedBitmap != null && e.Control && e.KeyCode == Keys.S)
        {
            SaveCapturedImage();
            return;
        }

        base.OnKeyDown(e);
    }

    private HoverTarget HitTest(Point p)
    {
        if (_closeIconRect.Contains(p)) return HoverTarget.CloseIcon;
        if (_captureBtnRect.Contains(p)) return HoverTarget.BtnCapture;

        if (!_isCapturing)
        {
            if (_modeFullRect.Contains(p)) return HoverTarget.ModeFullPage;
            if (_modeVpRect.Contains(p)) return HoverTarget.ModeViewport;
            if (_presetDesktopRect.Contains(p)) return HoverTarget.PresetDesktop;
            if (_presetLaptopRect.Contains(p)) return HoverTarget.PresetLaptop;
            if (_presetMobileRect.Contains(p)) return HoverTarget.PresetMobile;
        }

        if (_capturedBitmap != null && !_isCapturing)
        {
            if (_copyBtnRect.Contains(p)) return HoverTarget.BtnCopy;
            if (_saveBtnRect.Contains(p)) return HoverTarget.BtnSave;
        }

        return HoverTarget.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = HitTest(e.Location);
        if (hit != _hovered)
        {
            _hovered = hit;
            Cursor = hit == HoverTarget.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override async void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        var hit = HitTest(e.Location);
        switch (hit)
        {
            case HoverTarget.CloseIcon:
                _captureCts?.Cancel();
                Close();
                return;
            case HoverTarget.ModeFullPage:
                _fullPage = true;
                Invalidate();
                return;
            case HoverTarget.ModeViewport:
                _fullPage = false;
                Invalidate();
                return;
            case HoverTarget.PresetDesktop:
                _preset = WebsiteViewportPreset.Desktop;
                Invalidate();
                return;
            case HoverTarget.PresetLaptop:
                _preset = WebsiteViewportPreset.Laptop;
                Invalidate();
                return;
            case HoverTarget.PresetMobile:
                _preset = WebsiteViewportPreset.Mobile;
                Invalidate();
                return;
            case HoverTarget.BtnCopy:
                CopyCapturedImage();
                return;
            case HoverTarget.BtnSave:
                SaveCapturedImage();
                return;
            case HoverTarget.BtnCapture:
                if (_isCapturing)
                {
                    _captureCts?.Cancel();
                }
                else
                {
                    await StartCaptureAsync();
                }
                return;
        }

        if (e.Y < S(58))
        {
            NativeUiHelper.ReleaseCapture();
            NativeUiHelper.SendMessage(Handle, NativeUiHelper.WmNclButtonDown, NativeUiHelper.HtCaption, 0);
        }
    }

    private async Task StartCaptureAsync()
    {
        if (_isCapturing) return;

        string rawUrl = _urlBox.Text.Trim();
        if (string.IsNullOrEmpty(rawUrl))
        {
            _isErrorStatus = true;
            _statusMessage = "Please enter a website URL first.";
            _urlBox.Focus();
            Invalidate();
            return;
        }

        _isCapturing = true;
        _isErrorStatus = false;
        _statusMessage = "Preparing website capture...";
        _urlBox.Enabled = false;
        Invalidate();

        _captureCts?.Dispose();
        _captureCts = new CancellationTokenSource();

        var progress = new Progress<string>(msg =>
        {
            if (!IsDisposed)
            {
                _statusMessage = msg;
                Invalidate();
            }
        });

        var options = new WebsiteCaptureOptions
        {
            Url = rawUrl,
            FullPage = _fullPage,
            Preset = _preset
        };

        var result = await WebsiteCapturer.CaptureAsync(options, progress, _captureCts.Token);
        if (IsDisposed)
        {
            result.Dispose();
            return;
        }

        _isCapturing = false;
        _urlBox.Enabled = true;

        if (result.IsSuccess && result.Image != null)
        {
            _capturedBitmap?.Dispose();
            _capturedBitmap = result.Image;
            _capturedHost = Uri.TryCreate(result.FinalUrl, UriKind.Absolute, out var u) ? u.Host : "website";
            _isErrorStatus = false;
            _statusMessage = $"{_capturedBitmap.Width} × {_capturedBitmap.Height} px  •  {_capturedHost}";
        }
        else
        {
            _isErrorStatus = true;
            _statusMessage = result.ErrorMessage ?? "Website capture failed.";
        }

        Invalidate();
    }

    private void CopyCapturedImage()
    {
        if (_capturedBitmap == null) return;
        Clipboard.SetImage(_capturedBitmap);
        _onNotify("Website screenshot copied to clipboard.");
        Close();
    }

    private void SaveCapturedImage()
    {
        if (_capturedBitmap == null) return;
        TopMost = false;

        string safeHost = string.Concat(_capturedHost.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safeHost)) safeHost = "website";

        using var dialog = new SaveFileDialog
        {
            Title = "Save Website Screenshot",
            Filter = "PNG Image|*.png|JPEG Image|*.jpg",
            FileName = $"PelShot_{safeHost}_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var format = dialog.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                ? ImageFormat.Jpeg
                : ImageFormat.Png;
            _capturedBitmap.Save(dialog.FileName, format);
            _onNotify($"Saved to {Path.GetFileName(dialog.FileName)}");
            Close();
        }
        else
        {
            TopMost = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // Main window card
        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, S(16)))
        using (var bg = new SolidBrush(Color.FromArgb(20, 20, 27)))
        using (var border = new Pen(Color.FromArgb(56, 56, 70), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        using var sfLeft = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var sfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        // Header
        g.DrawIcon(_appIcon, new Rectangle(S(24), S(18), S(22), S(22)));
        using (var titleFont = new Font("Segoe UI", 11f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 252)))
        {
            g.DrawString("Capture Website", titleFont, titleBrush, new RectangleF(S(54), S(14), S(240), S(30)), sfLeft);
        }

        // Close X icon
        if (_hovered == HoverTarget.CloseIcon)
        {
            using var hp = DrawingHelpers.CreateRoundedRectPath(_closeIconRect, S(8));
            using var hb = new SolidBrush(Color.FromArgb(42, 42, 54));
            g.FillPath(hb, hp);
        }
        using (var xPen = new Pen(_hovered == HoverTarget.CloseIcon ? Color.White : Color.FromArgb(152, 152, 172), NativeUiHelper.ScaleF(1.7f, _dpiScale))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            int cx = _closeIconRect.X + _closeIconRect.Width / 2;
            int cy = _closeIconRect.Y + _closeIconRect.Height / 2;
            int arm = S(5);
            g.DrawLine(xPen, cx - arm, cy - arm, cx + arm, cy + arm);
            g.DrawLine(xPen, cx + arm, cy - arm, cx - arm, cy + arm);
        }

        // URL container
        using (var urlPath = DrawingHelpers.CreateRoundedRectPath(_urlContainerRect, S(10)))
        using (var urlBg = new SolidBrush(Color.FromArgb(28, 28, 37)))
        using (var urlBorder = new Pen(_urlBox.Focused ? OverlayToolbar.AccentCoral : Color.FromArgb(60, 60, 76), 1.2f))
        {
            g.FillPath(urlBg, urlPath);
            g.DrawPath(urlBorder, urlPath);
        }

        // Mode & Viewport toggle chips
        DrawOptionChip(g, _modeFullRect, "Full Page", _fullPage, _hovered == HoverTarget.ModeFullPage, sfCenter);
        DrawOptionChip(g, _modeVpRect, "Viewport", !_fullPage, _hovered == HoverTarget.ModeViewport, sfCenter);

        DrawOptionChip(g, _presetDesktopRect, "Desktop", _preset == WebsiteViewportPreset.Desktop, _hovered == HoverTarget.PresetDesktop, sfCenter);
        DrawOptionChip(g, _presetLaptopRect, "Laptop", _preset == WebsiteViewportPreset.Laptop, _hovered == HoverTarget.PresetLaptop, sfCenter);
        DrawOptionChip(g, _presetMobileRect, "Mobile", _preset == WebsiteViewportPreset.Mobile, _hovered == HoverTarget.PresetMobile, sfCenter);

        // Preview / Status Container
        using (var prevPath = DrawingHelpers.CreateRoundedRectPath(_previewRect, S(12)))
        using (var prevBg = new SolidBrush(Color.FromArgb(14, 14, 20)))
        using (var prevBorder = new Pen(Color.FromArgb(46, 46, 60), 1f))
        {
            g.FillPath(prevBg, prevPath);
            g.DrawPath(prevBorder, prevPath);
        }

        if (_capturedBitmap != null && !_isCapturing)
        {
            var innerPrev = Rectangle.Inflate(_previewRect, -S(8), -S(8));
            float scaleX = (float)innerPrev.Width / _capturedBitmap.Width;
            float scaleY = (float)innerPrev.Height / _capturedBitmap.Height;
            float scale = Math.Min(scaleX, scaleY);

            int drawW = Math.Max(1, (int)(_capturedBitmap.Width * scale));
            int drawH = Math.Max(1, (int)(_capturedBitmap.Height * scale));

            // For very tall full-page captures, fit to width and show top-of-page preview cleanly
            if (_capturedBitmap.Height > _capturedBitmap.Width * 1.6f)
            {
                drawW = innerPrev.Width;
                drawH = innerPrev.Height;
                int srcH = Math.Min(_capturedBitmap.Height, (int)(_capturedBitmap.Width * ((float)drawH / drawW)));
                var srcRect = new Rectangle(0, 0, _capturedBitmap.Width, Math.Max(1, srcH));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_capturedBitmap, innerPrev, srcRect, GraphicsUnit.Pixel);
            }
            else
            {
                int dx = innerPrev.X + (innerPrev.Width - drawW) / 2;
                int dy = innerPrev.Y + (innerPrev.Height - drawH) / 2;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_capturedBitmap, new Rectangle(dx, dy, drawW, drawH));
            }
        }
        else
        {
            using var msgFont = new Font("Segoe UI", 9.2f, FontStyle.Regular);
            Color msgColor = _isErrorStatus
                ? Color.FromArgb(255, 128, 128)
                : (_isCapturing ? Color.FromArgb(230, 230, 245) : Color.FromArgb(138, 138, 158));
            using var msgBrush = new SolidBrush(msgColor);
            using var sfWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(_statusMessage, msgFont, msgBrush, Rectangle.Inflate(_previewRect, -S(24), -S(16)), sfWrap);
        }

        // Footer divider
        int footerTop = Height - S(62);
        using (var divPen = new Pen(Color.FromArgb(40, 40, 52), 1f))
        {
            g.DrawLine(divPen, S(24), footerTop, Width - S(24), footerTop);
        }

        // Left status summary in footer when image is captured
        if (_capturedBitmap != null && !_isCapturing)
        {
            using var metaFont = new Font("Segoe UI", 8.2f, FontStyle.Regular);
            using var metaBrush = new SolidBrush(Color.FromArgb(148, 148, 168));
            int metaW = Math.Max(S(40), _copyBtnRect.Left - S(32));
            g.DrawString(_statusMessage, metaFont, metaBrush, new RectangleF(S(24), footerTop + S(12), metaW, S(36)), sfLeft);
        }

        // Footer action buttons
        using var btnFont = new Font("Segoe UI", 9f, FontStyle.Bold);

        if (_capturedBitmap != null && !_isCapturing)
        {
            using (var cp = DrawingHelpers.CreateRoundedRectPath(_copyBtnRect, S(9)))
            using (var cb = new SolidBrush(_hovered == HoverTarget.BtnCopy ? Color.FromArgb(46, 46, 60) : Color.FromArgb(32, 32, 42)))
            using (var cPen = new Pen(Color.FromArgb(66, 66, 84), 1f))
            {
                g.FillPath(cb, cp);
                g.DrawPath(cPen, cp);
                g.DrawString("Copy", btnFont, Brushes.White, _copyBtnRect, sfCenter);
            }

            using (var sp = DrawingHelpers.CreateRoundedRectPath(_saveBtnRect, S(9)))
            using (var sb = new SolidBrush(_hovered == HoverTarget.BtnSave ? Color.FromArgb(38, 178, 104) : Color.FromArgb(24, 150, 84)))
            {
                g.FillPath(sb, sp);
                g.DrawString("Save", btnFont, Brushes.White, _saveBtnRect, sfCenter);
            }
        }

        string capLabel = _isCapturing ? "Stop" : (_capturedBitmap != null ? "Recapture" : "Capture");
        Color capColor = _isCapturing
            ? Color.FromArgb(180, 62, 62)
            : (_hovered == HoverTarget.BtnCapture ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral);

        using (var capPath = DrawingHelpers.CreateRoundedRectPath(_captureBtnRect, S(9)))
        using (var capBrush = new SolidBrush(capColor))
        {
            g.FillPath(capBrush, capPath);
            g.DrawString(capLabel, btnFont, Brushes.White, _captureBtnRect, sfCenter);
        }
    }

    private void DrawOptionChip(Graphics g, Rectangle rect, string label, bool selected, bool hovered, StringFormat sf)
    {
        Color bg = selected
            ? OverlayToolbar.AccentCoral
            : (hovered ? Color.FromArgb(42, 42, 54) : Color.FromArgb(28, 28, 37));
        Color border = selected ? OverlayToolbar.AccentCoral : Color.FromArgb(56, 56, 72);
        Color fg = selected ? Color.White : Color.FromArgb(204, 204, 222);

        using var path = DrawingHelpers.CreateRoundedRectPath(rect, S(8));
        using var fillBrush = new SolidBrush(bg);
        using var borderPen = new Pen(border, 1f);
        using var font = new Font("Segoe UI", 8.4f, selected ? FontStyle.Bold : FontStyle.Regular);
        using var textBrush = new SolidBrush(fg);

        g.FillPath(fillBrush, path);
        g.DrawPath(borderPen, path);
        g.DrawString(label, font, textBrush, rect, sf);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _captureCts?.Cancel();
            _captureCts?.Dispose();
            _capturedBitmap?.Dispose();
            _urlBox.Dispose();
        }
        base.Dispose(disposing);
    }
}
