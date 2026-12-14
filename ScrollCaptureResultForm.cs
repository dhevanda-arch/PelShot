using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PelShot;

public sealed class ScrollCaptureResultForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private enum HoverBtn
    {
        None,
        CloseIcon,
        Copy,
        Save,
        Close
    }

    private readonly Icon _appIcon;
    private readonly Bitmap _capturedImage;
    private readonly string _sourceTitle;
    private readonly Action<string> _onNotify;

    private float _dpiScale = 1f;
    private int _scrollY;
    private int _maxScrollY;

    private Rectangle _closeIconRect;
    private Rectangle _previewRect;
    private Rectangle _copyBtnRect;
    private Rectangle _saveBtnRect;
    private Rectangle _closeBtnRect;

    private HoverBtn _hovered = HoverBtn.None;

    public ScrollCaptureResultForm(Icon appIcon, Bitmap capturedImage, string sourceTitle, Action<string> onNotify)
    {
        _appIcon = appIcon;
        _capturedImage = (Bitmap)capturedImage.Clone();
        _sourceTitle = sourceTitle;
        _onNotify = onNotify;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "PelShot — Full Page Capture";
        Icon = appIcon;
        BackColor = Color.FromArgb(20, 20, 27);

        RecalculateLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void RecalculateLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);

        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int w = Math.Min(S(680), workArea.Width - S(60));
        int h = Math.Min(S(640), workArea.Height - S(60));
        Size = new Size(w, h);

        int pad = S(22);
        int headerH = S(54);
        int footerH = S(60);

        _closeIconRect = new Rectangle(w - S(42), S(14), S(28), S(28));
        _previewRect = new Rectangle(pad, headerH + S(8), w - pad * 2, h - headerH - footerH - S(18));

        int btnY = h - footerH + S(12);
        int btnH = S(36);
        _closeBtnRect = new Rectangle(w - pad - S(84), btnY, S(84), btnH);
        _saveBtnRect = new Rectangle(_closeBtnRect.Left - S(8) - S(96), btnY, S(96), btnH);
        _copyBtnRect = new Rectangle(_saveBtnRect.Left - S(8) - S(96), btnY, S(96), btnH);

        UpdateScrollBounds();

        if (IsHandleCreated)
        {
            using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), S(16));
            Region = new Region(path);
        }
    }

    private void UpdateScrollBounds()
    {
        var inner = Rectangle.Inflate(_previewRect, -S(8), -S(8));
        if (inner.Width <= 0 || inner.Height <= 0) return;

        float scale = (float)inner.Width / _capturedImage.Width;
        int scaledH = (int)Math.Ceiling(_capturedImage.Height * scale);
        _maxScrollY = Math.Max(0, scaledH - inner.Height);
        _scrollY = Math.Clamp(_scrollY, 0, _maxScrollY);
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

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        NativeUiHelper.ForceActivateWindow(Handle);
        Activate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_maxScrollY > 0)
        {
            int step = S(80);
            _scrollY = Math.Clamp(_scrollY + (e.Delta < 0 ? step : -step), 0, _maxScrollY);
            Invalidate();
        }
        base.OnMouseWheel(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        if (e.Control && e.KeyCode == Keys.C) { CopyImage(); return; }
        if (e.Control && e.KeyCode == Keys.S) { SaveImage(); return; }
        base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        HoverBtn hit = HoverBtn.None;
        if (_closeIconRect.Contains(e.Location)) hit = HoverBtn.CloseIcon;
        else if (_copyBtnRect.Contains(e.Location)) hit = HoverBtn.Copy;
        else if (_saveBtnRect.Contains(e.Location)) hit = HoverBtn.Save;
        else if (_closeBtnRect.Contains(e.Location)) hit = HoverBtn.Close;

        if (hit != _hovered)
        {
            _hovered = hit;
            Cursor = hit == HoverBtn.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_closeIconRect.Contains(e.Location) || _closeBtnRect.Contains(e.Location))
        {
            Close();
            return;
        }
        if (_copyBtnRect.Contains(e.Location))
        {
            CopyImage();
            return;
        }
        if (_saveBtnRect.Contains(e.Location))
        {
            SaveImage();
            return;
        }

        if (e.Y < S(54))
        {
            NativeUiHelper.ReleaseCapture();
            NativeUiHelper.SendMessage(Handle, NativeUiHelper.WmNclButtonDown, NativeUiHelper.HtCaption, 0);
        }
    }

    private void CopyImage()
    {
        Clipboard.SetImage(_capturedImage);
        _onNotify("Full-page screenshot copied to clipboard.");
        Close();
    }

    private void SaveImage()
    {
        TopMost = false;
        using var dialog = new SaveFileDialog
        {
            Title = "Save Full Page Screenshot",
            Filter = "PNG Image|*.png|JPEG Image|*.jpg",
            FileName = $"PelShot_FullPage_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var format = dialog.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                ? ImageFormat.Jpeg
                : ImageFormat.Png;
            _capturedImage.Save(dialog.FileName, format);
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
        g.DrawIcon(_appIcon, new Rectangle(S(22), S(16), S(22), S(22)));
        using (var titleFont = new Font("Segoe UI", 10.5f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 252)))
        {
            string heading = string.IsNullOrWhiteSpace(_sourceTitle) ? "Full Page Capture" : $"Full Page — {_sourceTitle}";
            g.DrawString(heading, titleFont, titleBrush, new RectangleF(S(52), S(12), Width - S(110), S(30)), sfLeft);
        }

        if (_hovered == HoverBtn.CloseIcon)
        {
            using var hp = DrawingHelpers.CreateRoundedRectPath(_closeIconRect, S(8));
            using var hb = new SolidBrush(Color.FromArgb(42, 42, 54));
            g.FillPath(hb, hp);
        }
        using (var xPen = new Pen(_hovered == HoverBtn.CloseIcon ? Color.White : Color.FromArgb(152, 152, 172), NativeUiHelper.ScaleF(1.7f, _dpiScale))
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

        // Scrollable preview frame
        using (var pPath = DrawingHelpers.CreateRoundedRectPath(_previewRect, S(10)))
        using (var pBg = new SolidBrush(Color.FromArgb(13, 13, 18)))
        using (var pBorder = new Pen(Color.FromArgb(46, 46, 60), 1f))
        {
            g.FillPath(pBg, pPath);
            g.DrawPath(pBorder, pPath);
        }

        var inner = Rectangle.Inflate(_previewRect, -S(8), -S(8));
        var state = g.Save();
        g.SetClip(inner);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        float scale = (float)inner.Width / _capturedImage.Width;
        int scaledH = (int)Math.Ceiling(_capturedImage.Height * scale);
        var drawRect = new Rectangle(inner.X, inner.Y - _scrollY, inner.Width, scaledH);
        g.DrawImage(_capturedImage, drawRect);
        g.Restore(state);

        // Scrollbar thumb indicator if image is scrollable
        if (_maxScrollY > 0)
        {
            int trackH = inner.Height - S(8);
            int thumbH = Math.Max(S(28), (int)(trackH * ((float)inner.Height / scaledH)));
            int thumbY = inner.Top + S(4) + (int)((trackH - thumbH) * ((float)_scrollY / _maxScrollY));
            var thumbRect = new Rectangle(inner.Right - S(6), thumbY, S(4), thumbH);
            using var thumbPath = DrawingHelpers.CreateRoundedRectPath(thumbRect, S(2));
            using var thumbBrush = new SolidBrush(Color.FromArgb(150, 255, 255, 255));
            g.FillPath(thumbBrush, thumbPath);
        }

        // Footer divider
        int footerTop = Height - S(60);
        using (var divPen = new Pen(Color.FromArgb(40, 40, 52), 1f))
        {
            g.DrawLine(divPen, S(22), footerTop, Width - S(22), footerTop);
        }

        using (var metaFont = new Font("Segoe UI", 8.5f, FontStyle.Regular))
        using (var metaBrush = new SolidBrush(Color.FromArgb(148, 148, 168)))
        {
            string info = $"{_capturedImage.Width} × {_capturedImage.Height} px  •  Scroll to preview";
            int metaW = Math.Max(S(60), _copyBtnRect.Left - S(30));
            g.DrawString(info, metaFont, metaBrush, new RectangleF(S(22), footerTop + S(12), metaW, S(36)), sfLeft);
        }

        using var btnFont = new Font("Segoe UI", 9f, FontStyle.Bold);

        // Copy button
        using (var cp = DrawingHelpers.CreateRoundedRectPath(_copyBtnRect, S(9)))
        using (var cb = new SolidBrush(_hovered == HoverBtn.Copy ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral))
        {
            g.FillPath(cb, cp);
            g.DrawString("Copy", btnFont, Brushes.White, _copyBtnRect, sfCenter);
        }

        // Save button
        using (var sp = DrawingHelpers.CreateRoundedRectPath(_saveBtnRect, S(9)))
        using (var sb = new SolidBrush(_hovered == HoverBtn.Save ? Color.FromArgb(38, 178, 104) : Color.FromArgb(24, 150, 84)))
        {
            g.FillPath(sb, sp);
            g.DrawString("Save", btnFont, Brushes.White, _saveBtnRect, sfCenter);
        }

        // Close button
        using (var clp = DrawingHelpers.CreateRoundedRectPath(_closeBtnRect, S(9)))
        using (var clb = new SolidBrush(_hovered == HoverBtn.Close ? Color.FromArgb(46, 46, 60) : Color.FromArgb(32, 32, 42)))
        using (var clBorder = new Pen(Color.FromArgb(64, 64, 82), 1f))
        {
            g.FillPath(clb, clp);
            g.DrawPath(clBorder, clp);
            g.DrawString("Close", btnFont, Brushes.White, _closeBtnRect, sfCenter);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _capturedImage.Dispose();
        }
        base.Dispose(disposing);
    }
}
