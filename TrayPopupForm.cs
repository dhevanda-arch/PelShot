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
        Shortcut,
        CheckUpdates,
        About,
        Exit
    }

    private readonly Icon _appIcon;
    private readonly Func<bool> _getStartupEnabled;
    private readonly Func<ShortcutMode> _getShortcutMode;
    private readonly Action _onCapture;
    private readonly Action _onToggleStartup;
    private readonly Action _onCycleShortcut;
    private readonly Action _onCheckUpdates;
    private readonly Action _onAbout;
    private readonly Action _onExit;
    private readonly System.Windows.Forms.Timer _outsideClickTimer;

    private DateTime _shownAtUtc;
    private float _dpiScale = 1f;
    private Rectangle _captureRect;
    private Rectangle _startupRect;
    private Rectangle _shortcutRect;
    private Rectangle _updateRect;
    private Rectangle _aboutRect;
    private Rectangle _exitRect;

    private MenuRow _hoveredRow = MenuRow.None;

    public TrayPopupForm(
        Icon appIcon,
        Func<bool> getStartupEnabled,
        Func<ShortcutMode> getShortcutMode,
        Action onCapture,
        Action onToggleStartup,
        Action onCycleShortcut,
        Action onCheckUpdates,
        Action onAbout,
        Action onExit)
    {
        _appIcon = appIcon;
        _getStartupEnabled = getStartupEnabled;
        _getShortcutMode = getShortcutMode;
        _onCapture = onCapture;
        _onToggleStartup = onToggleStartup;
        _onCycleShortcut = onCycleShortcut;
        _onCheckUpdates = onCheckUpdates;
        _onAbout = onAbout;
        _onExit = onExit;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(20, 20, 27);

        // Reliable outside-click dismissal even when Windows taskbar retains focus
        _outsideClickTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _outsideClickTimer.Tick += OnOutsideClickTick;

        RecalculateLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void RecalculateLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);

        int w = S(312);
        int pad = S(14);
        int innerW = w - pad * 2;

        int headerH = S(54);
        int y = headerH + S(12);

        _captureRect = new Rectangle(pad, y, innerW, S(44));
        y = _captureRect.Bottom + S(12);

        _startupRect = new Rectangle(pad, y, innerW, S(40));
        y = _startupRect.Bottom + S(2);

        _shortcutRect = new Rectangle(pad, y, innerW, S(38));
        y = _shortcutRect.Bottom + S(2);

        _updateRect = new Rectangle(pad, y, innerW, S(38));
        y = _updateRect.Bottom + S(2);

        _aboutRect = new Rectangle(pad, y, innerW, S(38));
        y = _aboutRect.Bottom + S(16);

        _exitRect = new Rectangle(pad, y, innerW, S(38));
        int h = _exitRect.Bottom + S(12);

        Size = new Size(w, h);

        if (IsHandleCreated)
        {
            using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), S(14));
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

    public void ShowAtCursor()
    {
        RecalculateLayout();

        Point cursor = Cursor.Position;
        var screen = Screen.FromPoint(cursor).WorkingArea;

        int x = cursor.X - Width + S(28);
        int y = cursor.Y - Height - S(10);

        if (x < screen.Left + S(8)) x = screen.Left + S(8);
        if (x + Width > screen.Right - S(8)) x = screen.Right - Width - S(8);
        if (y < screen.Top + S(8)) y = cursor.Y + S(12);
        if (y + Height > screen.Bottom - S(8)) y = screen.Bottom - Height - S(8);

        Location = new Point(x, y);
        _hoveredRow = MenuRow.None;
        _shownAtUtc = DateTime.UtcNow;

        Show();
        NativeUiHelper.ForceActivateWindow(Handle);
        Activate();
        _outsideClickTimer.Start();
        Invalidate();
    }

    private void OnOutsideClickTick(object? sender, EventArgs e)
    {
        if (!Visible)
        {
            _outsideClickTimer.Stop();
            return;
        }

        double elapsedMs = (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds;
        if (elapsedMs < 200) return;

        // Close immediately if user clicks anywhere outside the popup bounds
        if (NativeUiHelper.IsAnyMouseButtonPressed() && !Bounds.Contains(Cursor.Position))
        {
            HidePopup();
            return;
        }

        // Also close if another window took foreground focus after activation
        if (elapsedMs > 400 && NativeUiHelper.GetForegroundWindow() != Handle)
        {
            HidePopup();
        }
    }

    private void HidePopup()
    {
        _outsideClickTimer.Stop();
        if (Visible)
        {
            Hide();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _outsideClickTimer.Stop();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HidePopup();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            HidePopup();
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
                HidePopup();
                BeginInvoke(_onCapture);
                break;
            case MenuRow.Startup:
                _onToggleStartup();
                Invalidate();
                break;
            case MenuRow.Shortcut:
                _onCycleShortcut();
                Invalidate();
                break;
            case MenuRow.CheckUpdates:
                HidePopup();
                BeginInvoke(_onCheckUpdates);
                break;
            case MenuRow.About:
                HidePopup();
                BeginInvoke(_onAbout);
                break;
            case MenuRow.Exit:
                HidePopup();
                BeginInvoke(_onExit);
                break;
        }
    }

    private MenuRow HitTestRow(Point p)
    {
        if (_captureRect.Contains(p)) return MenuRow.Capture;
        if (_startupRect.Contains(p)) return MenuRow.Startup;
        if (_shortcutRect.Contains(p)) return MenuRow.Shortcut;
        if (_updateRect.Contains(p)) return MenuRow.CheckUpdates;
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
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, S(14)))
        using (var bg = new SolidBrush(Color.FromArgb(20, 20, 27)))
        using (var border = new Pen(Color.FromArgb(56, 56, 70), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        using (var topHighlight = new Pen(Color.FromArgb(45, 255, 255, 255), 1f))
        {
            g.DrawLine(topHighlight, S(18), 1, Width - S(18), 1);
        }

        using var sfLeft = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var sfRight = new StringFormat
        {
            Alignment = StringAlignment.Far,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var sfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        // Brand Header
        int headerH = S(54);
        int iconSize = S(22);
        int iconY = (headerH - iconSize) / 2;
        g.DrawIcon(_appIcon, new Rectangle(S(18), iconY, iconSize, iconSize));

        using (var titleFont = new Font("Segoe UI", 10.5f, FontStyle.Bold))
        using (var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 252)))
        {
            g.DrawString("PelShot", titleFont, titleBrush, new RectangleF(S(48), 0, S(140), headerH), sfLeft);
        }

        using (var verFont = new Font("Segoe UI", 8.5f, FontStyle.Regular))
        using (var verBrush = new SolidBrush(Color.FromArgb(132, 132, 152)))
        {
            g.DrawString($"v{NativeUiHelper.AppVersion}", verFont, verBrush, new RectangleF(Width - S(96), 0, S(78), headerH), sfRight);
        }

        using (var divPen = new Pen(Color.FromArgb(42, 42, 54), 1f))
        {
            g.DrawLine(divPen, S(14), headerH, Width - S(14), headerH);
        }

        // Hero Capture Button
        ShortcutMode mode = _getShortcutMode();
        bool capHover = _hoveredRow == MenuRow.Capture;
        using (var capPath = DrawingHelpers.CreateRoundedRectPath(_captureRect, S(10)))
        using (var capBrush = new LinearGradientBrush(
            _captureRect,
            capHover ? Color.FromArgb(255, 105, 105) : Color.FromArgb(255, 84, 84),
            capHover ? Color.FromArgb(242, 74, 92) : Color.FromArgb(228, 62, 78),
            LinearGradientMode.Horizontal))
        {
            g.FillPath(capBrush, capPath);
        }

        int capIconY = _captureRect.Y + (_captureRect.Height - S(16)) / 2;
        DrawCaptureIcon(g, _captureRect.X + S(14), capIconY, Color.White);

        using (var keyFont = new Font("Segoe UI", 7.6f, FontStyle.Bold))
        {
            string shortcutLabel = AppSettings.GetShortPillLabel(mode);
            SizeF keySz = g.MeasureString(shortcutLabel, keyFont);
            int keyW = (int)Math.Ceiling(keySz.Width) + S(14);
            int keyH = S(22);
            var keyRect = new Rectangle(_captureRect.Right - keyW - S(10), _captureRect.Y + (_captureRect.Height - keyH) / 2, keyW, keyH);

            using (var keyPath = DrawingHelpers.CreateRoundedRectPath(keyRect, S(6)))
            using (var keyBg = new SolidBrush(Color.FromArgb(56, 0, 0, 0)))
            {
                g.FillPath(keyBg, keyPath);
            }
            g.DrawString(shortcutLabel, keyFont, Brushes.White, keyRect, sfCenter);

            using var btnFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            int labelLeft = _captureRect.X + S(38);
            int labelWidth = Math.Max(S(40), keyRect.Left - labelLeft - S(6));
            g.DrawString("Capture Screen", btnFont, Brushes.White, new RectangleF(labelLeft, _captureRect.Y, labelWidth, _captureRect.Height), sfLeft);
        }

        using var rowFont = new Font("Segoe UI", 9.2f, FontStyle.Regular);
        using var rowBrush = new SolidBrush(Color.FromArgb(234, 234, 244));
        Color mutedIcon = Color.FromArgb(176, 176, 196);

        // Row: Start with Windows
        DrawRowHover(g, _startupRect, _hoveredRow == MenuRow.Startup, false);
        DrawStartupIcon(g, _startupRect.X + S(12), _startupRect.Y + (_startupRect.Height - S(16)) / 2, mutedIcon);
        g.DrawString("Start with Windows", rowFont, rowBrush, new RectangleF(_startupRect.X + S(38), _startupRect.Y, _startupRect.Width - S(90), _startupRect.Height), sfLeft);
        DrawToggleSwitch(g, _startupRect.Right - S(46), _startupRect.Y + (_startupRect.Height - S(20)) / 2, _getStartupEnabled());

        // Row: Shortcut selector (cycles Ctrl+Shift+S -> PrtSc -> Both)
        DrawRowHover(g, _shortcutRect, _hoveredRow == MenuRow.Shortcut, false);
        DrawKeyboardIcon(g, _shortcutRect.X + S(12), _shortcutRect.Y + (_shortcutRect.Height - S(16)) / 2, mutedIcon);
        g.DrawString("Shortcut", rowFont, rowBrush, new RectangleF(_shortcutRect.X + S(38), _shortcutRect.Y, S(100), _shortcutRect.Height), sfLeft);
        using (var pillFont = new Font("Segoe UI", 7.8f, FontStyle.Bold))
        {
            string modeText = AppSettings.GetShortPillLabel(mode);
            SizeF msz = g.MeasureString(modeText, pillFont);
            int pw = (int)Math.Ceiling(msz.Width) + S(16);
            int ph = S(22);
            var pillRect = new Rectangle(_shortcutRect.Right - pw - S(8), _shortcutRect.Y + (_shortcutRect.Height - ph) / 2, pw, ph);
            using var pp = DrawingHelpers.CreateRoundedRectPath(pillRect, S(6));
            using var pb = new SolidBrush(_hoveredRow == MenuRow.Shortcut ? OverlayToolbar.AccentCoral : Color.FromArgb(36, 36, 48));
            using var pPen = new Pen(Color.FromArgb(64, 64, 82), 1f);
            g.FillPath(pb, pp);
            if (_hoveredRow != MenuRow.Shortcut) g.DrawPath(pPen, pp);
            g.DrawString(modeText, pillFont, Brushes.White, pillRect, sfCenter);
        }

        // Row: Check for Updates
        DrawRowHover(g, _updateRect, _hoveredRow == MenuRow.CheckUpdates, false);
        DrawUpdateIcon(g, _updateRect.X + S(12), _updateRect.Y + (_updateRect.Height - S(16)) / 2, mutedIcon);
        g.DrawString("Check for Updates", rowFont, rowBrush, new RectangleF(_updateRect.X + S(38), _updateRect.Y, _updateRect.Width - S(48), _updateRect.Height), sfLeft);

        // Row: About PelShot
        DrawRowHover(g, _aboutRect, _hoveredRow == MenuRow.About, false);
        DrawInfoIcon(g, _aboutRect.X + S(12), _aboutRect.Y + (_aboutRect.Height - S(16)) / 2, mutedIcon);
        g.DrawString("About PelShot", rowFont, rowBrush, new RectangleF(_aboutRect.X + S(38), _aboutRect.Y, _aboutRect.Width - S(48), _aboutRect.Height), sfLeft);

        int divY = _aboutRect.Bottom + S(8);
        using (var divPen = new Pen(Color.FromArgb(42, 42, 54), 1f))
        {
            g.DrawLine(divPen, S(14), divY, Width - S(14), divY);
        }

        // Row: Exit
        bool exitHover = _hoveredRow == MenuRow.Exit;
        DrawRowHover(g, _exitRect, exitHover, true);
        Color exitFg = exitHover ? Color.FromArgb(255, 118, 118) : Color.FromArgb(210, 162, 166);
        DrawExitIcon(g, _exitRect.X + S(12), _exitRect.Y + (_exitRect.Height - S(16)) / 2, exitFg);
        using var exitBrush = new SolidBrush(exitFg);
        g.DrawString("Exit PelShot", rowFont, exitBrush, new RectangleF(_exitRect.X + S(38), _exitRect.Y, _exitRect.Width - S(48), _exitRect.Height), sfLeft);
    }

    private void DrawRowHover(Graphics g, Rectangle rect, bool hovered, bool danger)
    {
        if (!hovered) return;
        using var path = DrawingHelpers.CreateRoundedRectPath(rect, S(8));
        using var brush = new SolidBrush(danger ? Color.FromArgb(36, 255, 84, 84) : Color.FromArgb(36, 36, 48));
        g.FillPath(brush, path);
    }

    private void DrawToggleSwitch(Graphics g, int x, int y, bool isOn)
    {
        int trackW = S(36);
        int trackH = S(20);
        var track = new Rectangle(x, y, trackW, trackH);
        using var trackPath = DrawingHelpers.CreateRoundedRectPath(track, trackH / 2);
        using var trackBrush = new SolidBrush(isOn ? OverlayToolbar.AccentCoral : Color.FromArgb(56, 56, 70));
        g.FillPath(trackBrush, trackPath);

        int knobSize = S(16);
        int pad = (trackH - knobSize) / 2;
        int knobX = isOn ? x + trackW - knobSize - pad : x + pad;
        var knob = new Rectangle(knobX, y + pad, knobSize, knobSize);
        using var knobBrush = new SolidBrush(Color.White);
        g.FillEllipse(knobBrush, knob);
    }

    private void DrawCaptureIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.7f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int s4 = S(4), s5 = S(5), s11 = S(11), s15 = S(15);
        g.DrawLine(pen, x, y + s4, x, y);
        g.DrawLine(pen, x, y, x + s4, y);
        g.DrawLine(pen, x + s11, y, x + s15, y);
        g.DrawLine(pen, x + s15, y, x + s15, y + s4);
        g.DrawLine(pen, x, y + s11, x, y + s15);
        g.DrawLine(pen, x, y + s15, x + s4, y + s15);
        g.DrawLine(pen, x + s11, y + s15, x + s15, y + s15);
        g.DrawLine(pen, x + s15, y + s15, x + s15, y + s11);
        g.DrawEllipse(pen, x + s5, y + s5, s5, s5);
    }

    private void DrawStartupIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.6f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, x + S(1), y + S(2), S(13), S(13), -55, 290);
        g.DrawLine(pen, x + S(8), y, x + S(8), y + S(7));
    }

    private void DrawKeyboardIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.5f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawRectangle(pen, x + S(1), y + S(3), S(14), S(10));
        g.DrawLine(pen, x + S(4), y + S(6), x + S(5), y + S(6));
        g.DrawLine(pen, x + S(8), y + S(6), x + S(9), y + S(6));
        g.DrawLine(pen, x + S(12), y + S(6), x + S(12), y + S(6));
        g.DrawLine(pen, x + S(5), y + S(10), x + S(11), y + S(10));
    }

    private void DrawUpdateIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.6f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawArc(pen, x + S(1), y + S(1), S(14), S(14), 35, 290);
        g.DrawLine(pen, x + S(12), y + S(1), x + S(15), y + S(4));
        g.DrawLine(pen, x + S(15), y + S(4), x + S(11), y + S(5));
    }

    private void DrawInfoIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.6f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        g.DrawEllipse(pen, x + S(1), y + S(1), S(14), S(14));
        g.FillEllipse(brush, x + S(7), y + S(4), NativeUiHelper.ScaleF(2.2f, _dpiScale), NativeUiHelper.ScaleF(2.2f, _dpiScale));
        g.DrawLine(pen, x + S(8), y + S(8), x + S(8), y + S(12));
    }

    private void DrawExitIcon(Graphics g, int x, int y, Color color)
    {
        using var pen = new Pen(color, NativeUiHelper.ScaleF(1.6f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, x + S(6), y + S(2), x + S(2), y + S(2));
        g.DrawLine(pen, x + S(2), y + S(2), x + S(2), y + S(14));
        g.DrawLine(pen, x + S(2), y + S(14), x + S(6), y + S(14));
        g.DrawLine(pen, x + S(6), y + S(8), x + S(14), y + S(8));
        g.DrawLine(pen, x + S(11), y + S(5), x + S(14), y + S(8));
        g.DrawLine(pen, x + S(11), y + S(11), x + S(14), y + S(8));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _outsideClickTimer.Stop();
            _outsideClickTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
