using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class ScrollProgressForm : Form
{
    private const int CsDropShadow = 0x00020000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopMost = 0x00000008;

    private readonly CancellationTokenSource _cts;
    private float _dpiScale = 1f;
    private string _status = "Starting full-page scroll capture...";
    private Rectangle _stopBtnRect;
    private bool _hoverStop;

    public ScrollProgressForm(CancellationTokenSource cts)
    {
        _cts = cts;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(22, 22, 29);

        ApplyLayout();
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void ApplyLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);
        Size = new Size(S(410), S(46));

        var primary = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(primary.Left + (primary.Width - Width) / 2, primary.Top + S(20));
        _stopBtnRect = new Rectangle(Width - S(72), S(9), S(60), S(28));

        if (IsHandleCreated)
        {
            using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), Height / 2);
            Region = new Region(path);
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            cp.ExStyle |= WsExToolWindow | WsExTopMost;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyLayout();
        NativeUiHelper.ApplyModernWindowStyle(Handle);
    }

    public void UpdateStatus(string text)
    {
        if (IsDisposed) return;
        _status = text;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            _cts.Cancel();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = _stopBtnRect.Contains(e.Location);
        if (h != _hoverStop)
        {
            _hoverStop = h;
            Cursor = h ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _stopBtnRect.Contains(e.Location))
        {
            _cts.Cancel();
        }
        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = DrawingHelpers.CreateRoundedRectPath(outer, Height / 2))
        using (var bg = new SolidBrush(Color.FromArgb(22, 22, 29)))
        using (var border = new Pen(Color.FromArgb(165, 255, 84, 84), 1.2f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        // Pulsing-style coral status dot
        int dotSize = S(9);
        using (var dotBrush = new SolidBrush(OverlayToolbar.AccentCoral))
        {
            g.FillEllipse(dotBrush, S(16), (Height - dotSize) / 2, dotSize, dotSize);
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

        using (var font = new Font("Segoe UI", 8.8f, FontStyle.Regular))
        using (var brush = new SolidBrush(Color.FromArgb(238, 238, 248)))
        {
            g.DrawString(_status, font, brush, new RectangleF(S(32), 0, _stopBtnRect.Left - S(40), Height), sfLeft);
        }

        using (var btnPath = DrawingHelpers.CreateRoundedRectPath(_stopBtnRect, S(14)))
        using (var btnBg = new SolidBrush(_hoverStop ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral))
        using (var btnFont = new Font("Segoe UI", 8.2f, FontStyle.Bold))
        {
            g.FillPath(btnBg, btnPath);
            g.DrawString("Stop", btnFont, Brushes.White, _stopBtnRect, sfCenter);
        }
    }
}
