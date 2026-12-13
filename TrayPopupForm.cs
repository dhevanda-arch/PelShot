using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class TrayPopupForm : Form
{
    private const int CsDropShadow = 0x00020000;

    private enum MenuRow
    {
        None,
        Capture,
        Startup,
        About,
        Exit
    }

    private readonly Icon _appIcon;
    private readonly Func<bool> _getStartupEnabled;
    private readonly Action _onCapture;
    private readonly Action _onToggleStartup;
    private readonly Action _onAbout;
    private readonly Action _onExit;

    private readonly Rectangle _captureRect;
    private readonly Rectangle _startupRect;
    private readonly Rectangle _aboutRect;
    private readonly Rectangle _exitRect;

    private MenuRow _hoveredRow = MenuRow.None;

    public TrayPopupForm(
        Icon appIcon,
        Func<bool> getStartupEnabled,
        Action onCapture,
        Action onToggleStartup,
        Action onAbout,
        Action onExit)
    {
        _appIcon = appIcon;
        _getStartupEnabled = getStartupEnabled;
        _onCapture = onCapture;
        _onToggleStartup = onToggleStartup;
        _onAbout = onAbout;
        _onExit = onExit;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(22, 22, 29);
        Size = new Size(264, 248);

        _captureRect = new Rectangle(12, 62, Width - 24, 42);
        _startupRect = new Rectangle(12, 114, Width - 24, 38);
        _aboutRect = new Rectangle(12, 154, Width - 24, 36);
        _exitRect = new Rectangle(12, 202, Width - 24, 36);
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
        using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), 14);
        Region = new Region(path);
    }

    public void ShowAtCursor()
    {
        Point cursor = Cursor.Position;
        var screen = Screen.FromPoint(cursor).WorkingArea;

        int x = cursor.X - Width + 28;
        int y = cursor.Y - Height - 10;

        if (x < screen.Left + 8) x = screen.Left + 8;
        if (x + Width > screen.Right - 8) x = screen.Right - Width - 8;
        if (y < screen.Top + 8) y = cursor.Y + 12;
        if (y + Height > screen.Bottom - 8) y = screen.Bottom - Height - 8;

        Location = new Point(x, y);
        _hoveredRow = MenuRow.None;

        Show();
        NativeUiHelper.SetForegroundWindow(Handle);
        Activate();
        Invalidate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Hide();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            Hide();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = HitTestRow(e.Location);
        if (hit != _hoveredRow)
        {
            _hoveredRow = hit;
            Cursor = hit == MenuRow.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hoveredRow != MenuRow.None)
        {
            _hoveredRow = MenuRow.None;
            Cursor = Cursors.Default;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        var hit = HitTestRow(e.Location);
        switch (hit)
        {
            case MenuRow.Capture:
                Hide();
                BeginInvoke(_onCapture);
                break;
            case MenuRow.Startup:
                _onToggleStartup();
                Invalidate();
                break;
            case MenuRow.About:
                Hide();
                BeginInvoke(_onAbout);
                break;
            case MenuRow.Exit:
                Hide();
                BeginInvoke(_onExit);
                break;
        }
    }

    private MenuRow HitTestRow(Point p)
    {
        if (_captureRect.Contains(p)) return MenuRow.Capture;
        if (_startupRect.Contains(p)) return MenuRow.Startup;
        if (_aboutRect.Contains(p)) return MenuRow.About;
        if (_exitRect.Contains(p)) return MenuRow.Exit;
        return MenuRow.None;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, 14))
        using (var bg = new SolidBrush(Color.FromArgb(22, 22, 29)))
        using (var border = new Pen(Color.FromArgb(60, 60, 74), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        using (var topHighlight = new Pen(Color.FromArgb(55, 255, 255, 255), 1f))
        {
            g.DrawLine(topHighlight, 16, 1, Width - 16, 1);
        }

        // Brand Header
        var iconBg = new Rectangle(16, 14, 30, 30);
        using (var iconPill = DrawingHelpers.CreateRoundedRectPath(iconBg, 8))
        using (var pillFill = new SolidBrush(Color.FromArgb(34, 255, 84, 84)))
        {
            g.FillPath(pillFill, iconPill);
        }
        g.DrawIcon(_appIcon, new Rectangle(21, 19, 20, 20));

        using (var titleFont = new Font("Segoe UI", 10.5f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 252)))
        {
            g.DrawString("PelShot", titleFont, titleBrush, 54, 15);
        }

        using (var subFont = new Font("Segoe UI", 7.8f, FontStyle.Regular))
        using (var subBrush = new SolidBrush(Color.FromArgb(142, 142, 160)))
        {
            g.DrawString("Ready in background", subFont, subBrush, 54, 33);
        }

        var verRect = new Rectangle(Width - 56, 19, 42, 20);
        using (var verPath = DrawingHelpers.CreateRoundedRectPath(verRect, 10))
        using (var verBg = new SolidBrush(Color.FromArgb(36, 36, 46)))
        using (var verFont = new Font("Segoe UI", 7.5f, FontStyle.Bold))
        using (var verBrush = new SolidBrush(Color.FromArgb(190, 190, 208)))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(verBg, verPath);
            g.DrawString("v2.1", verFont, verBrush, verRect, sf);
        }

        using (var divPen = new Pen(Color.FromArgb(46, 46, 58), 1f))
        {
            g.DrawLine(divPen, 14, 52, Width - 14, 52);
        }

        // Hero Capture Button
        bool capHover = _hoveredRow == MenuRow.Capture;
        using (var capPath = DrawingHelpers.CreateRoundedRectPath(_captureRect, 10))
        using (var capBrush = new LinearGradientBrush(
            _captureRect,
            capHover ? Color.FromArgb(255, 105, 105) : Color.FromArgb(255, 84, 84),
            capHover ? Color.FromArgb(242, 74, 92) : Color.FromArgb(228, 62, 78),
            LinearGradientMode.Horizontal))
        {
            g.FillPath(capBrush, capPath);
        }

        DrawCaptureIcon(g, _captureRect.X + 13, _captureRect.Y + 13, Color.White);
        using (var btnFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
        {
            g.DrawString("Capture Screen", btnFont, Brushes.White, _captureRect.X + 36, _captureRect.Y + 12);
        }

        var keyRect = new Rectangle(_captureRect.Right - 82, _captureRect.Y + 10, 72, 22);
        using (var keyPath = DrawingHelpers.CreateRoundedRectPath(keyRect, 6))
        using (var keyBg = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
        using (var keyFont = new Font("Segoe UI", 7.5f, FontStyle.Bold))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.FillPath(keyBg, keyPath);
            g.DrawString("Ctrl+Shift+S", keyFont, Brushes.White, keyRect, sf);
        }

        // Row: Start with Windows
        DrawRowHover(g, _startupRect, _hoveredRow == MenuRow.Startup, false);
        DrawStartupIcon(g, _startupRect.X + 12, _startupRect.Y + 11, Color.FromArgb(185, 185, 204));
        using (var rowFont = new Font("Segoe UI", 9.2f, FontStyle.Regular))
        using (var rowBrush = new SolidBrush(Color.FromArgb(236, 236, 244)))
        {
            g.DrawString("Start with Windows", rowFont, rowBrush, _startupRect.X + 36, _startupRect.Y + 10);
        }
        DrawToggleSwitch(g, _startupRect.Right - 44, _startupRect.Y + 9, _getStartupEnabled());

        // Row: About PelShot
        DrawRowHover(g, _aboutRect, _hoveredRow == MenuRow.About, false);
        DrawInfoIcon(g, _aboutRect.X + 12, _aboutRect.Y + 10, Color.FromArgb(185, 185, 204));
        using (var rowFont = new Font("Segoe UI", 9.2f, FontStyle.Regular))
        using (var rowBrush = new SolidBrush(Color.FromArgb(236, 236, 244)))
        {
            g.DrawString("About PelShot", rowFont, rowBrush, _aboutRect.X + 36, _aboutRect.Y + 9);
        }

        using (var divPen = new Pen(Color.FromArgb(46, 46, 58), 1f))
        {
            g.DrawLine(divPen, 14, 196, Width - 14, 196);
        }

        // Row: Exit
        bool exitHover = _hoveredRow == MenuRow.Exit;
        DrawRowHover(g, _exitRect, exitHover, true);
        Color exitFg = exitHover ? Color.FromArgb(255, 120, 120) : Color.FromArgb(215, 165, 168);
        DrawExitIcon(g, _exitRect.X + 12, _exitRect.Y + 10, exitFg);
        using (var rowFont = new Font("Segoe UI", 9.2f, FontStyle.Regular))
        using (var exitBrush = new SolidBrush(exitFg))
        {
            g.DrawString("Exit PelShot", rowFont, exitBrush, _exitRect.X + 36, _exitRect.Y + 9);
        }
    }

    private static void DrawRowHover(Graphics g, Rectangle rect, bool hovered, bool danger)
    {
        if (!hovered) return;
        using var path = DrawingHelpers.CreateRoundedRectPath(rect, 8);
        using var brush = new SolidBrush(danger ? Color.FromArgb(38, 255, 84, 84) : Color.FromArgb(38, 38, 49));
        g.FillPath(brush, path);
    }

    private static void DrawToggleSwitch(Graphics g, int x, int y, bool isOn)
    {
        var track = new Rectangle(x, y, 34, 19);
        using var trackPath = DrawingHelpers.CreateRoundedRectPath(track, 9);
        using var trackBrush = new SolidBrush(isOn ? OverlayToolbar.AccentCoral : Color.FromArgb(58, 58, 72));
        g.FillPath(trackBrush, trackPath);

        int knobX = isOn ? x + 17 : x + 2;
        var knob = new Rectangle(knobX, y + 2, 15, 15);
        using var knobBrush = new SolidBrush(Color.White);
        g.FillEllipse(knobBrush, knob);
    }

    private static void DrawCaptureIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, x, y + 4, x, y);
        g.DrawLine(pen, x, y, x + 4, y);
        g.DrawLine(pen, x + 11, y, x + 15, y);
        g.DrawLine(pen, x + 15, y, x + 15, y + 4);
        g.DrawLine(pen, x, y + 11, x, y + 15);
        g.DrawLine(pen, x, y + 15, x + 4, y + 15);
        g.DrawLine(pen, x + 11, y + 15, x + 15, y + 15);
        g.DrawLine(pen, x + 15, y + 15, x + 15, y + 11);
        g.DrawEllipse(pen, x + 5, y + 5, 5, 5);
    }

    private static void DrawStartupIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, x + 1, y + 2, 13, 13, -55, 290);
        g.DrawLine(pen, x + 7.5f, y, x + 7.5f, y + 7);
    }

    private static void DrawInfoIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        g.DrawEllipse(pen, x + 1, y + 1, 14, 14);
        g.FillEllipse(brush, x + 7, y + 4, 2.2f, 2.2f);
        g.DrawLine(pen, x + 8, y + 8, x + 8, y + 12);
    }

    private static void DrawExitIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, x + 6, y + 2, x + 2, y + 2);
        g.DrawLine(pen, x + 2, y + 2, x + 2, y + 14);
        g.DrawLine(pen, x + 2, y + 14, x + 6, y + 14);
        g.DrawLine(pen, x + 6, y + 8, x + 14, y + 8);
        g.DrawLine(pen, x + 11, y + 5, x + 14, y + 8);
        g.DrawLine(pen, x + 11, y + 11, x + 14, y + 8);
    }
}
