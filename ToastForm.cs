using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public sealed class ToastForm : Form
{
    private const int CsDropShadow = 0x00020000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopMost = 0x00000008;

    private readonly string _title;
    private readonly string _message;
    private readonly System.Windows.Forms.Timer _closeTimer;
    private float _dpiScale = 1f;

    public ToastForm(string title, string message, int durationMs = 2000)
    {
        _title = title;
        _message = message;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(24, 24, 31);

        ApplyDpiLayout();

        _closeTimer = new System.Windows.Forms.Timer { Interval = durationMs };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            Close();
        };
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    private void ApplyDpiLayout()
    {
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);
        Size = new Size(S(310), S(68));
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(workArea.Right - Width - S(18), workArea.Bottom - Height - S(18));
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= CsDropShadow;
            cp.ExStyle |= WsExNoActivate | WsExToolWindow | WsExTopMost;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDpiLayout();
        NativeUiHelper.ApplyModernWindowStyle(Handle);
        using var path = DrawingHelpers.CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), S(12));
        Region = new Region(path);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _closeTimer.Start();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var bg = new SolidBrush(Color.FromArgb(24, 24, 31)))
        using (var border = new Pen(Color.FromArgb(62, 62, 76), 1f))
        using (var path = DrawingHelpers.CreateRoundedRectPath(rect, S(12)))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        int circleSize = S(28);
        var iconCircle = new Rectangle(S(16), (Height - circleSize) / 2, circleSize, circleSize);
        using (var circleBg = new SolidBrush(Color.FromArgb(35, 34, 197, 94)))
        using (var circleBorder = new Pen(Color.FromArgb(140, 34, 197, 94), 1.2f))
        {
            g.FillEllipse(circleBg, iconCircle);
            g.DrawEllipse(circleBorder, iconCircle);
        }

        using (var checkPen = new Pen(Color.FromArgb(74, 222, 128), NativeUiHelper.ScaleF(2f, _dpiScale))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            Point[] checkPts = new Point[]
            {
                new Point(iconCircle.X + S(8), iconCircle.Y + S(14)),
                new Point(iconCircle.X + S(12), iconCircle.Y + S(18)),
                new Point(iconCircle.X + S(20), iconCircle.Y + S(10))
            };
            g.DrawLines(checkPen, checkPts);
        }

        int textLeft = iconCircle.Right + S(12);
        int textWidth = Width - textLeft - S(14);
        using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        using var msgFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        using var titleBrush = new SolidBrush(Color.FromArgb(245, 245, 250));
        using var msgBrush = new SolidBrush(Color.FromArgb(170, 170, 188));
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };

        g.DrawString(_title, titleFont, titleBrush, new RectangleF(textLeft, S(12), textWidth, S(22)), sf);
        g.DrawString(_message, msgFont, msgBrush, new RectangleF(textLeft, S(34), textWidth, S(20)), sf);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closeTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
