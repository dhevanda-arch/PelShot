using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class AboutForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private static readonly (string Key, string Label)[] Shortcuts = new (string, string)[]
    {
        ("Ctrl + Shift + S", "Capture screen"),
        ("V / P / L / A", "Select, Pen, Line, Arrow"),
        ("R / H / T / B", "Rect, Highlight, Text, Blur"),
        ("Mouse Wheel", "Adjust stroke thickness"),
        ("Ctrl + Z / Y", "Undo / Redo annotation"),
        ("Ctrl + C / S", "Copy / Save PNG or JPG"),
        ("Esc", "Cancel capture")
    };

    private readonly Icon _appIcon;
    private readonly Rectangle _closeIconRect;
    private readonly Rectangle _closeBtnRect;

    private bool _hoverCloseIcon;
    private bool _hoverCloseBtn;

    public AboutForm(Icon appIcon)
    {
        _appIcon = appIcon;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Text = "About PelShot";
        Icon = appIcon;
        BackColor = Color.FromArgb(20, 20, 27);
        Size = new Size(440, 466);

        _closeIconRect = new Rectangle(Width - 42, 14, 28, 28);
        _closeBtnRect = new Rectangle(Width - 114, Height - 52, 92, 34);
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
        NativeUiHelper.ApplyModernWindowStyle(Handle);
        using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), 16);
        Region = new Region(path);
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
        bool hb = _closeBtnRect.Contains(e.Location);
        if (hi != _hoverCloseIcon || hb != _hoverCloseBtn)
        {
            _hoverCloseIcon = hi;
            _hoverCloseBtn = hb;
            Cursor = (hi || hb) ? Cursors.Hand : Cursors.Default;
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

        if (e.Y < 130)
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
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, 16))
        using (var bg = new SolidBrush(Color.FromArgb(20, 20, 27)))
        using (var border = new Pen(Color.FromArgb(58, 58, 72), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        // Subtle coral ambient glow behind hero logo
        var glowRect = new Rectangle(Width / 2 - 90, -24, 180, 150);
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(glowRect);
            using var pgb = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(46, 255, 84, 84),
                SurroundColors = new Color[] { Color.FromArgb(0, 255, 84, 84) }
            };
            g.FillEllipse(pgb, glowRect);
        }

        if (_hoverCloseIcon)
        {
            using var hoverPath = DrawingHelpers.CreateRoundedRectPath(_closeIconRect, 8);
            using var hoverBrush = new SolidBrush(Color.FromArgb(46, 46, 58));
            g.FillPath(hoverBrush, hoverPath);
        }
        using (var xPen = new Pen(_hoverCloseIcon ? Color.White : Color.FromArgb(160, 160, 178), 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            int cx = _closeIconRect.X + _closeIconRect.Width / 2;
            int cy = _closeIconRect.Y + _closeIconRect.Height / 2;
            g.DrawLine(xPen, cx - 5, cy - 5, cx + 5, cy + 5);
            g.DrawLine(xPen, cx + 5, cy - 5, cx - 5, cy + 5);
        }

        var badgeRect = new Rectangle(Width / 2 - 28, 26, 56, 56);
        using (var badgePath = DrawingHelpers.CreateRoundedRectPath(badgeRect, 15))
        using (var badgeBg = new SolidBrush(Color.FromArgb(32, 32, 42)))
        using (var badgeBorder = new Pen(Color.FromArgb(95, 255, 84, 84), 1.2f))
        {
            g.FillPath(badgeBg, badgePath);
            g.DrawPath(badgeBorder, badgePath);
        }
        g.DrawIcon(_appIcon, new Rectangle(badgeRect.X + 12, badgeRect.Y + 12, 32, 32));

        using (var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            using var titleFont = new Font("Segoe UI", 16f, FontStyle.Bold);
            using var titleBrush = new SolidBrush(Color.FromArgb(246, 246, 252));
            g.DrawString("PelShot", titleFont, titleBrush, new RectangleF(0, 90, Width, 28), sfCenter);

            var verPill = new Rectangle(Width / 2 - 46, 122, 92, 22);
            using var verPath = DrawingHelpers.CreateRoundedRectPath(verPill, 11);
            using var verBg = new SolidBrush(Color.FromArgb(34, 255, 84, 84));
            using var verBorder = new Pen(Color.FromArgb(110, 255, 84, 84), 1f);
            using var verFont = new Font("Segoe UI", 8f, FontStyle.Bold);
            using var verText = new SolidBrush(Color.FromArgb(255, 130, 130));
            g.FillPath(verBg, verPath);
            g.DrawPath(verBorder, verPath);
            g.DrawString("Version 2.1.0", verFont, verText, verPill, sfCenter);

            using var tagFont = new Font("Segoe UI", 9f, FontStyle.Regular);
            using var tagBrush = new SolidBrush(Color.FromArgb(156, 156, 176));
            g.DrawString("Fast, lightweight screenshot & annotation tool for Windows", tagFont, tagBrush, new RectangleF(20, 150, Width - 40, 22), sfCenter);
        }

        // Shortcuts elevated card
        var cardRect = new Rectangle(22, 184, Width - 44, 214);
        using (var cardPath = DrawingHelpers.CreateRoundedRectPath(cardRect, 12))
        using (var cardBg = new SolidBrush(Color.FromArgb(28, 28, 37)))
        using (var cardBorder = new Pen(Color.FromArgb(48, 48, 62), 1f))
        {
            g.FillPath(cardBg, cardPath);
            g.DrawPath(cardBorder, cardPath);
        }

        using (var secFont = new Font("Segoe UI", 8f, FontStyle.Bold))
        using (var secBrush = new SolidBrush(Color.FromArgb(136, 136, 156)))
        {
            g.DrawString("KEYBOARD SHORTCUTS", secFont, secBrush, cardRect.X + 14, cardRect.Y + 12);
        }

        int rowY = cardRect.Y + 34;
        using var keyFont = new Font("Segoe UI", 8f, FontStyle.Bold);
        using var descFont = new Font("Segoe UI", 8.8f, FontStyle.Regular);
        using var descBrush = new SolidBrush(Color.FromArgb(224, 224, 236));
        using var keyBrush = new SolidBrush(Color.FromArgb(242, 242, 250));
        using var sfMid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < Shortcuts.Length; i++)
        {
            var (keyText, descText) = Shortcuts[i];

            var keyPill = new Rectangle(cardRect.X + 14, rowY, 124, 20);
            using (var kp = DrawingHelpers.CreateRoundedRectPath(keyPill, 6))
            using (var kbg = new SolidBrush(Color.FromArgb(42, 42, 54)))
            using (var kb = new Pen(Color.FromArgb(64, 64, 80), 1f))
            {
                g.FillPath(kbg, kp);
                g.DrawPath(kb, kp);
            }
            g.DrawString(keyText, keyFont, keyBrush, keyPill, sfMid);
            g.DrawString(descText, descFont, descBrush, cardRect.X + 150, rowY + 2);

            rowY += 25;
        }

        using (var footFont = new Font("Segoe UI", 8.2f, FontStyle.Regular))
        using (var footBrush = new SolidBrush(Color.FromArgb(124, 124, 144)))
        {
            g.DrawString("Windows  •  .NET 8  •  Native WinForms", footFont, footBrush, 24, Height - 42);
        }

        using (var btnPath = DrawingHelpers.CreateRoundedRectPath(_closeBtnRect, 9))
        using (var btnBrush = new SolidBrush(_hoverCloseBtn ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral))
        using (var btnFont = new Font("Segoe UI", 9.2f, FontStyle.Bold))
        {
            g.FillPath(btnBrush, btnPath);
            g.DrawString("Close", btnFont, Brushes.White, _closeBtnRect, sfMid);
        }
    }
}
