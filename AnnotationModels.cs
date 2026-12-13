using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public enum ToolMode
{
    Select,
    Pen,
    Line,
    Arrow,
    Rectangle,
    Highlighter,
    Text,
    Blur
}

public sealed class AnnotationItem
{
    public ToolMode Mode { get; init; }
    public Color Color { get; set; } = Color.FromArgb(255, 84, 84);
    public float StrokeWidth { get; set; } = 3f;
    public Point Start { get; set; }
    public Point End { get; set; }
    public List<Point> Points { get; } = new List<Point>();
    public string Text { get; set; } = string.Empty;
    public float FontSize { get; set; } = 14f;
    public Rectangle CachedBounds { get; set; }
}

public static class DrawingHelpers
{
    public static Rectangle NormalizeRect(Point p1, Point p2)
    {
        return new Rectangle(
            Math.Min(p1.X, p2.X),
            Math.Min(p1.Y, p2.Y),
            Math.Abs(p1.X - p2.X),
            Math.Abs(p1.Y - p2.Y));
    }

    public static GraphicsPath CreateRoundedRectPath(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return path;
        }

        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (d <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        var arc = new Rectangle(rect.Location, new Size(d, d));
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - d;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - d;
        path.AddArc(arc, 0, 90);
        arc.X = rect.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color GetContrastTextColor(Color bg)
    {
        double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return luminance > 0.62 ? Color.FromArgb(18, 18, 24) : Color.White;
    }

    public static Rectangle MeasureTextBadge(Graphics g, AnnotationItem item)
    {
        using var font = new Font("Segoe UI", item.FontSize, FontStyle.Bold);
        SizeF textSize = g.MeasureString(item.Text, font);
        int padX = Math.Max(12, (int)(item.FontSize * 0.75f));
        int padY = Math.Max(6, (int)(item.FontSize * 0.38f));
        int w = (int)Math.Ceiling(textSize.Width) + padX * 2;
        int h = (int)Math.Ceiling(textSize.Height) + padY * 2;
        return new Rectangle(item.Start.X, item.Start.Y, w, h);
    }

    public static void DrawAnnotation(Graphics g, AnnotationItem item, Bitmap sourceScreen)
    {
        switch (item.Mode)
        {
            case ToolMode.Pen when item.Points.Count > 1:
                using (var pen = new Pen(item.Color, item.StrokeWidth))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, item.Points.ToArray());
                }
                break;

            case ToolMode.Highlighter when item.Points.Count > 1:
                using (var pen = new Pen(Color.FromArgb(100, item.Color), Math.Max(14f, item.StrokeWidth * 4.5f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, item.Points.ToArray());
                }
                break;

            case ToolMode.Line:
                using (var pen = new Pen(item.Color, item.StrokeWidth))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, item.Start, item.End);
                }
                break;

            case ToolMode.Arrow:
                using (var pen = new Pen(item.Color, item.StrokeWidth))
                {
                    float headScale = Math.Max(4f, item.StrokeWidth * 1.45f);
                    pen.StartCap = LineCap.Round;
                    pen.CustomEndCap = new AdjustableArrowCap(headScale, headScale * 1.15f, true);
                    g.DrawLine(pen, item.Start, item.End);
                }
                break;

            case ToolMode.Rectangle:
                {
                    var rect = NormalizeRect(item.Start, item.End);
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        using var pen = new Pen(item.Color, item.StrokeWidth)
                        {
                            LineJoin = LineJoin.Round
                        };
                        g.DrawRectangle(pen, rect);
                    }
                }
                break;

            case ToolMode.Text when !string.IsNullOrWhiteSpace(item.Text):
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    Rectangle badgeRect = MeasureTextBadge(g, item);
                    item.CachedBounds = badgeRect;

                    int radius = Math.Clamp(badgeRect.Height / 4, 6, 12);

                    // Soft drop shadow so the badge lifts cleanly off any background
                    var shadowRect = new Rectangle(badgeRect.X, badgeRect.Y + 2, badgeRect.Width, badgeRect.Height);
                    using (var shadowPath = CreateRoundedRectPath(shadowRect, radius))
                    using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
                    {
                        g.FillPath(shadowBrush, shadowPath);
                    }

                    // Solid rounded shape behind text with high-contrast border
                    Color fgColor = GetContrastTextColor(item.Color);
                    Color borderColor = fgColor == Color.White
                        ? Color.FromArgb(70, 255, 255, 255)
                        : Color.FromArgb(80, 18, 18, 24);

                    using (var badgePath = CreateRoundedRectPath(badgeRect, radius))
                    using (var fillBrush = new SolidBrush(Color.FromArgb(242, item.Color)))
                    using (var borderPen = new Pen(borderColor, 1.2f))
                    {
                        g.FillPath(fillBrush, badgePath);
                        g.DrawPath(borderPen, badgePath);
                    }

                    using var font = new Font("Segoe UI", item.FontSize, FontStyle.Bold);
                    using var textBrush = new SolidBrush(fgColor);
                    using var sf = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    };
                    g.DrawString(item.Text, font, textBrush, badgeRect, sf);
                }
                break;

            case ToolMode.Blur:
                {
                    var rect = NormalizeRect(item.Start, item.End);
                    var screenBounds = new Rectangle(0, 0, sourceScreen.Width, sourceScreen.Height);
                    rect.Intersect(screenBounds);
                    if (rect.Width < 2 || rect.Height < 2) break;

                    int blockSize = Math.Clamp((int)(item.StrokeWidth * 3.2f), 8, 28);
                    int smallW = Math.Max(1, rect.Width / blockSize);
                    int smallH = Math.Max(1, rect.Height / blockSize);

                    using var tiny = new Bitmap(smallW, smallH);
                    using (var tg = Graphics.FromImage(tiny))
                    {
                        tg.InterpolationMode = InterpolationMode.Bilinear;
                        tg.DrawImage(sourceScreen, new Rectangle(0, 0, smallW, smallH), rect, GraphicsUnit.Pixel);
                    }

                    var prevInterp = g.InterpolationMode;
                    var prevOffset = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(tiny, rect);
                    g.InterpolationMode = prevInterp;
                    g.PixelOffsetMode = prevOffset;
                }
                break;
        }
    }
}
