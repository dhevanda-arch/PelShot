using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class AboutForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private static readonly (string Key, string Label)[] Shortcuts = new (string, string)[]
    {
        ("Ctrl + Shift + S", "Smart capture (Screen / Browser)"),
        ("Click / Drag", "Snap window/tab or select area"),
        ("V / P / L / A", "Select, Pen, Line, Arrow"),
        ("R / H / T / B", "Rectangle, Highlight, Text, Blur"),
        ("Click Text", "Edit existing text label"),
        ("Scroll / Ctrl ±", "Adjust stroke & font size"),
        ("Ctrl + Z / Y", "Undo / Redo"),
        ("Ctrl + C / S", "Copy / Save PNG or JPG"),
        ("Esc", "Cancel capture")
    };

    private readonly Icon _appIcon;
    private readonly Action _onCheckUpdates;

    private float _dpiScale = 1f;
    private Rectangle _closeIconRect;
    private Rectangle _updateBtnRect;
    private Rectangle _closeBtnRect;

    private bool _hoverCloseIcon;
    private bool _hoverUpdateBtn;
    private bool _hoverCloseBtn;

    public AboutForm(Icon appIcon, Action onCheckUpdates)
    {
        _appIcon = appIcon;
        _onCheckUpdates = onCheckUpdates;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "About PelShot";
        Icon = appIcon;
        BackColor = Color.FromArgb(20, 20, 27);

        RecalculateLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void RecalculateLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);

        int w = S(490);
        int headerBottom = S(132);
        int listStart = headerBottom + S(42);
        int rowHeight = S(32);
        int listBottom = listStart + Shortcuts.Length * rowHeight;
        int footerTop = listBottom + S(18);
        int h = footerTop + S(62);

        Size = new Size(w, h);
        _closeIconRect = new Rectangle(Width - S(44), S(16), S(28), S(28));
        _updateBtnRect = new Rectangle(S(28), footerTop + S(14), S(152), S(36));
        _closeBtnRect = new Rectangle(Width - S(116), footerTop + S(14), S(88), S(36));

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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter)
        {
            Close();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool hi = _closeIconRect.Contains(e.Location);
        bool hu = _updateBtnRect.Contains(e.Location);
        bool hb = _closeBtnRect.Contains(e.Location);
        if (hi != _hoverCloseIcon || hu != _hoverUpdateBtn || hb != _hoverCloseBtn)
        {
            _hoverCloseIcon = hi;
            _hoverUpdateBtn = hu;
            _hoverCloseBtn = hb;
            Cursor = (hi || hu || hb) ? Cursors.Hand : Cursors.Default;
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

        if (_updateBtnRect.Contains(e.Location))
        {
            BeginInvoke(_onCheckUpdates);
            return;
        }

        if (e.Y < S(132))
        {
            NativeUiHelper.ReleaseCapture();
            NativeUiHelper.SendMessage(Handle, NativeUiHelper.WmNclButtonDown, NativeUiHelper.HtCaption, 0);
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

        // Subtle ambient glow behind brand header
        var glowRect = new Rectangle(Width / 2 - S(110), -S(40), S(220), S(160));
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(glowRect);
            using var pgb = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(36, 255, 84, 84),
                SurroundColors = new Color[] { Color.FromArgb(0, 255, 84, 84) }
            };
            g.FillEllipse(pgb, glowRect);
        }

        // Top-right close icon
        if (_hoverCloseIcon)
        {
            using var hoverPath = DrawingHelpers.CreateRoundedRectPath(_closeIconRect, S(8));
            using var hoverBrush = new SolidBrush(Color.FromArgb(42, 42, 54));
            g.FillPath(hoverBrush, hoverPath);
        }
        using (var xPen = new Pen(_hoverCloseIcon ? Color.White : Color.FromArgb(152, 152, 172), NativeUiHelper.ScaleF(1.7f, _dpiScale))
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

        using var sfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var sfLeft = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };

        // Clean Brand Header (no unnecessary nested icon box, no decorative pills, no filler tagline)
        int logoSize = S(36);
        g.DrawIcon(_appIcon, new Rectangle((Width - logoSize) / 2, S(24), logoSize, logoSize));

        using (var titleFont = new Font("Segoe UI", 15f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(246, 246, 252)))
        {
            g.DrawString("PelShot", titleFont, titleBrush, new RectangleF(S(24), S(68), Width - S(48), S(30)), sfCenter);
        }

        using (var metaFont = new Font("Segoe UI", 9f, FontStyle.Regular))
        using (var metaBrush = new SolidBrush(Color.FromArgb(148, 148, 168)))
        {
            g.DrawString($"Version {NativeUiHelper.AppVersion}  •  Windows .NET 8", metaFont, metaBrush, new RectangleF(S(24), S(98), Width - S(48), S(22)), sfCenter);
        }

        // Open Shortcuts Section (clean hairline dividers & generous whitespace — no boxy carditis)
        int headerBottom = S(132);
        using (var divPen = new Pen(Color.FromArgb(40, 40, 52), 1f))
        {
            g.DrawLine(divPen, S(28), headerBottom, Width - S(28), headerBottom);
        }

        using (var secFont = new Font("Segoe UI", 8f, FontStyle.Bold))
        using (var secBrush = new SolidBrush(Color.FromArgb(132, 132, 154)))
        {
            g.DrawString("KEYBOARD SHORTCUTS", secFont, secBrush, new RectangleF(S(28), headerBottom + S(14), Width - S(56), S(20)), sfLeft);
        }

        int listStart = headerBottom + S(42);
        int rowHeight = S(32);
        int keyColW = S(162);
        int descLeft = S(28) + keyColW + S(14);
        int descW = Width - descLeft - S(28);

        using var keyFont = new Font("Consolas", 9f, FontStyle.Bold);
        using var descFont = new Font("Segoe UI", 9f, FontStyle.Regular);
        using var keyBrush = new SolidBrush(Color.FromArgb(240, 240, 248));
        using var descBrush = new SolidBrush(Color.FromArgb(182, 182, 202));
        using var rowDivPen = new Pen(Color.FromArgb(24, 255, 255, 255), 1f);

        for (int i = 0; i < Shortcuts.Length; i++)
        {
            var (keyText, descText) = Shortcuts[i];
            int y = listStart + i * rowHeight;

            g.DrawString(keyText, keyFont, keyBrush, new RectangleF(S(28), y, keyColW, rowHeight), sfLeft);
            g.DrawString(descText, descFont, descBrush, new RectangleF(descLeft, y, descW, rowHeight), sfLeft);

            if (i < Shortcuts.Length - 1)
            {
                g.DrawLine(rowDivPen, S(28), y + rowHeight, Width - S(28), y + rowHeight);
            }
        }

        // Footer divider & buttons
        int footerTop = listStart + Shortcuts.Length * rowHeight + S(18);
        using (var divPen = new Pen(Color.FromArgb(40, 40, 52), 1f))
        {
            g.DrawLine(divPen, S(28), footerTop, Width - S(28), footerTop);
        }

        // Secondary button: Check for Updates
        using (var upPath = DrawingHelpers.CreateRoundedRectPath(_updateBtnRect, S(9)))
        using (var upBg = new SolidBrush(_hoverUpdateBtn ? Color.FromArgb(44, 44, 58) : Color.FromArgb(30, 30, 40)))
        using (var upBorder = new Pen(_hoverUpdateBtn ? Color.FromArgb(95, 95, 118) : Color.FromArgb(62, 62, 78), 1f))
        using (var btnFont = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (var upText = new SolidBrush(Color.FromArgb(236, 236, 246)))
        {
            g.FillPath(upBg, upPath);
            g.DrawPath(upBorder, upPath);
            g.DrawString("Check for Updates", btnFont, upText, _updateBtnRect, sfCenter);
        }

        // Primary button: Close
        using (var btnPath = DrawingHelpers.CreateRoundedRectPath(_closeBtnRect, S(9)))
        using (var btnBrush = new SolidBrush(_hoverCloseBtn ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral))
        using (var btnFont = new Font("Segoe UI", 9f, FontStyle.Bold))
        {
            g.FillPath(btnBrush, btnPath);
            g.DrawString("Close", btnFont, Brushes.White, _closeBtnRect, sfCenter);
        }
    }
}
