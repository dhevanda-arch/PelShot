using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PelShot;

public enum ToolbarAction
{
    None,
    ToolSelect,
    ToolPen,
    ToolLine,
    ToolArrow,
    ToolRectangle,
    ToolHighlighter,
    ToolText,
    ToolBlur,
    ColorPicker,
    ThicknessCycle,
    Undo,
    Redo,
    Copy,
    Save,
    Cancel
}

public sealed class ToolbarButtonItem
{
    public ToolbarAction Action { get; init; }
    public string Tooltip { get; init; } = string.Empty;
    public Rectangle Bounds { get; set; }
    public bool IsSeparatorBefore { get; init; }
    public bool IsPrimary { get; init; }
    public bool IsDanger { get; init; }
    public bool IsSuccess { get; init; }
    public int Width { get; init; } = 34;
}

public sealed class OverlayToolbar
{
    public static readonly Color AccentCoral = Color.FromArgb(255, 84, 84);
    private static readonly Color BarBg = Color.FromArgb(242, 26, 26, 32);
    private static readonly Color BarBorder = Color.FromArgb(190, 70, 70, 84);
    private static readonly Color HoverBg = Color.FromArgb(220, 54, 54, 66);
    private static readonly Color IconColor = Color.FromArgb(238, 238, 245);
    private static readonly Color IconMuted = Color.FromArgb(115, 115, 130);
    private static readonly Color DividerColor = Color.FromArgb(140, 75, 75, 90);

    public static readonly Color[] PresetColors =
    [
        Color.FromArgb(255, 84, 84),   // PelShot Coral Red
        Color.FromArgb(255, 184, 0),   // Amber Yellow
        Color.FromArgb(34, 197, 94),   // Emerald Green
        Color.FromArgb(56, 189, 248),  // Sky Blue
        Color.FromArgb(168, 85, 247),  // Violet
        Color.FromArgb(255, 255, 255), // White
        Color.FromArgb(17, 24, 39)     // Charcoal Black
    ];

    private const int PaddingX = 8;
    private const int PaddingY = 6;
    private const int BtnHeight = 32;
    private const int BtnGap = 3;
    private const int SepWidth = 10;

    private readonly List<ToolbarButtonItem> _items;

    public Rectangle BarBounds { get; private set; }
    public Rectangle PaletteBounds { get; private set; }
    public bool IsPaletteOpen { get; set; }
    public ToolbarAction HoveredAction { get; private set; } = ToolbarAction.None;
    public int HoveredSwatchIndex { get; private set; } = -1; // 0..N-1 presets, N = custom color

    public OverlayToolbar()
    {
        _items =
        [
            new() { Action = ToolbarAction.ToolSelect, Tooltip = "Move / Resize (V)" },
            new() { Action = ToolbarAction.ToolPen, Tooltip = "Pen (P)" },
            new() { Action = ToolbarAction.ToolLine, Tooltip = "Line (L)" },
            new() { Action = ToolbarAction.ToolArrow, Tooltip = "Arrow (A)" },
            new() { Action = ToolbarAction.ToolRectangle, Tooltip = "Rectangle (R)" },
            new() { Action = ToolbarAction.ToolHighlighter, Tooltip = "Highlighter (H)" },
            new() { Action = ToolbarAction.ToolText, Tooltip = "Text (T)" },
            new() { Action = ToolbarAction.ToolBlur, Tooltip = "Blur / Pixelate (B)" },

            new() { Action = ToolbarAction.ColorPicker, Tooltip = "Color", IsSeparatorBefore = true },
            new() { Action = ToolbarAction.ThicknessCycle, Tooltip = "Stroke Size (Scroll)", Width = 44 },

            new() { Action = ToolbarAction.Undo, Tooltip = "Undo (Ctrl+Z)", IsSeparatorBefore = true },
            new() { Action = ToolbarAction.Redo, Tooltip = "Redo (Ctrl+Y)" },

            new() { Action = ToolbarAction.Copy, Tooltip = "Copy (Ctrl+C)", IsSeparatorBefore = true, IsPrimary = true, Width = 64 },
            new() { Action = ToolbarAction.Save, Tooltip = "Save (Ctrl+S)", IsSuccess = true, Width = 62 },
            new() { Action = ToolbarAction.Cancel, Tooltip = "Cancel (Esc)", IsDanger = true }
        ];
    }

    public void LayoutForSelection(Rectangle selection, Size viewport)
    {
        int totalWidth = PaddingX * 2;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].IsSeparatorBefore) totalWidth += SepWidth;
            totalWidth += _items[i].Width;
            if (i < _items.Count - 1) totalWidth += BtnGap;
        }

        int totalHeight = BtnHeight + PaddingY * 2;
        int x = Math.Clamp(selection.Right - totalWidth, 12, Math.Max(12, viewport.Width - totalWidth - 12));
        int y = selection.Bottom + 10;

        if (y + totalHeight > viewport.Height - 12)
        {
            y = selection.Top - totalHeight - 10;
        }
        if (y < 12)
        {
            y = Math.Max(12, selection.Bottom - totalHeight - 10);
        }

        BarBounds = new Rectangle(x, y, totalWidth, totalHeight);

        int cursorX = x + PaddingX;
        int cursorY = y + PaddingY;
        foreach (var item in _items)
        {
            if (item.IsSeparatorBefore) cursorX += SepWidth;
            item.Bounds = new Rectangle(cursorX, cursorY, item.Width, BtnHeight);
            cursorX += item.Width + BtnGap;
        }

        // Layout color popover anchored near ColorPicker button
        var colorBtn = _items.First(i => i.Action == ToolbarAction.ColorPicker);
        int swatchCount = PresetColors.Length + 1; // +1 for custom color dialog
        int popW = swatchCount * 28 + 16;
        int popH = 40;
        int popX = Math.Clamp(colorBtn.Bounds.Left - popW / 2 + colorBtn.Bounds.Width / 2, 12, Math.Max(12, viewport.Width - popW - 12));
        int popY = BarBounds.Bottom + 8;
        if (popY + popH > viewport.Height - 12)
        {
            popY = BarBounds.Top - popH - 8;
        }
        PaletteBounds = new Rectangle(popX, popY, popW, popH);
    }

    public bool UpdateHover(Point mouse)
    {
        var prevAction = HoveredAction;
        var prevSwatch = HoveredSwatchIndex;

        HoveredAction = ToolbarAction.None;
        HoveredSwatchIndex = -1;

        if (IsPaletteOpen && PaletteBounds.Contains(mouse))
        {
            for (int i = 0; i <= PresetColors.Length; i++)
            {
                if (GetSwatchRect(i).Contains(mouse))
                {
                    HoveredSwatchIndex = i;
                    break;
                }
            }
        }
        else if (BarBounds.Contains(mouse))
        {
            foreach (var item in _items)
            {
                if (item.Bounds.Contains(mouse))
                {
                    HoveredAction = item.Action;
                    break;
                }
            }
        }

        return prevAction != HoveredAction || prevSwatch != HoveredSwatchIndex;
    }

    public bool HitTestAny(Point mouse)
    {
        return BarBounds.Contains(mouse) || (IsPaletteOpen && PaletteBounds.Contains(mouse));
    }

    public ToolbarAction HitTestAction(Point mouse)
    {
        if (!BarBounds.Contains(mouse)) return ToolbarAction.None;
        foreach (var item in _items)
        {
            if (item.Bounds.Contains(mouse)) return item.Action;
        }
        return ToolbarAction.None;
    }

    public int HitTestSwatch(Point mouse)
    {
        if (!IsPaletteOpen || !PaletteBounds.Contains(mouse)) return -1;
        for (int i = 0; i <= PresetColors.Length; i++)
        {
            if (GetSwatchRect(i).Contains(mouse)) return i;
        }
        return -1;
    }

    private Rectangle GetSwatchRect(int index)
    {
        int x = PaletteBounds.X + 10 + index * 28;
        int y = PaletteBounds.Y + 9;
        return new Rectangle(x, y, 22, 22);
    }

    public void Draw(Graphics g, ToolMode activeTool, Color activeColor, float strokeWidth, bool canUndo, bool canRedo, Size viewport)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // Soft drop shadow
        var shadowRect = new Rectangle(BarBounds.X, BarBounds.Y + 4, BarBounds.Width, BarBounds.Height);
        using (var shadowPath = DrawingHelpers.CreateRoundedRectPath(shadowRect, 11))
        using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            g.FillPath(shadowBrush, shadowPath);
        }

        // Main bar body
        using (var barPath = DrawingHelpers.CreateRoundedRectPath(BarBounds, 10))
        using (var bgBrush = new SolidBrush(BarBg))
        using (var borderPen = new Pen(BarBorder, 1f))
        {
            g.FillPath(bgBrush, barPath);
            g.DrawPath(borderPen, barPath);
        }

        ToolbarButtonItem? hoveredItem = null;

        foreach (var item in _items)
        {
            if (item.IsSeparatorBefore)
            {
                int sepX = item.Bounds.Left - SepWidth / 2 - 1;
                using var divPen = new Pen(DividerColor, 1f);
                g.DrawLine(divPen, sepX, BarBounds.Top + 10, sepX, BarBounds.Bottom - 10);
            }

            bool isActive = IsToolActive(item.Action, activeTool) ||
                            (item.Action == ToolbarAction.ColorPicker && IsPaletteOpen);
            bool isHovered = HoveredAction == item.Action;
            bool isDisabled = (item.Action == ToolbarAction.Undo && !canUndo) ||
                              (item.Action == ToolbarAction.Redo && !canRedo);

            if (isHovered) hoveredItem = item;

            // Button background
            Color? fill = null;
            if (item.IsPrimary)
            {
                fill = isHovered ? Color.FromArgb(255, 104, 104) : AccentCoral;
            }
            else if (item.IsSuccess)
            {
                fill = isHovered ? Color.FromArgb(38, 175, 102) : Color.FromArgb(26, 148, 82);
            }
            else if (item.IsDanger && isHovered)
            {
                fill = Color.FromArgb(200, 62, 62);
            }
            else if (isActive)
            {
                fill = Color.FromArgb(235, 255, 84, 84);
            }
            else if (isHovered && !isDisabled)
            {
                fill = HoverBg;
            }

            if (fill.HasValue)
            {
                using var btnPath = DrawingHelpers.CreateRoundedRectPath(item.Bounds, 7);
                using var btnBrush = new SolidBrush(fill.Value);
                g.FillPath(btnBrush, btnPath);
            }

            Color fg = isDisabled ? IconMuted : (isActive || item.IsPrimary || item.IsSuccess ? Color.White : IconColor);
            DrawButtonContent(g, item, fg, activeColor, strokeWidth);
        }

        // Color palette popover
        if (IsPaletteOpen)
        {
            DrawColorPopover(g, activeColor);
        }

        // Sleek hover tooltip
        if (hoveredItem != null && !IsPaletteOpen)
        {
            DrawTooltip(g, hoveredItem, viewport);
        }
    }

    private void DrawColorPopover(Graphics g, Color activeColor)
    {
        var shadowRect = new Rectangle(PaletteBounds.X, PaletteBounds.Y + 4, PaletteBounds.Width, PaletteBounds.Height);
        using (var sp = DrawingHelpers.CreateRoundedRectPath(shadowRect, 10))
        using (var sb = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        using (var path = DrawingHelpers.CreateRoundedRectPath(PaletteBounds, 9))
        using (var bg = new SolidBrush(BarBg))
        using (var border = new Pen(BarBorder, 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        for (int i = 0; i < PresetColors.Length; i++)
        {
            var r = GetSwatchRect(i);
            bool selected = activeColor.ToArgb() == PresetColors[i].ToArgb();
            bool hovered = HoveredSwatchIndex == i;

            if (selected || hovered)
            {
                var ring = Rectangle.Inflate(r, 2, 2);
                using var ringPen = new Pen(selected ? Color.White : Color.FromArgb(160, 255, 255, 255), 1.6f);
                g.DrawEllipse(ringPen, ring);
            }

            using var fill = new SolidBrush(PresetColors[i]);
            g.FillEllipse(fill, r);
            using var outline = new Pen(Color.FromArgb(80, 255, 255, 255), 1f);
            g.DrawEllipse(outline, r);
        }

        // Custom color (+) button
        var customRect = GetSwatchRect(PresetColors.Length);
        using (var bg = new SolidBrush(HoveredSwatchIndex == PresetColors.Length ? HoverBg : Color.FromArgb(44, 44, 54)))
        using (var border = new Pen(Color.FromArgb(140, 140, 160), 1f))
        {
            g.FillEllipse(bg, customRect);
            g.DrawEllipse(border, customRect);
        }
        using var plusPen = new Pen(Color.White, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int cx = customRect.X + customRect.Width / 2;
        int cy = customRect.Y + customRect.Height / 2;
        g.DrawLine(plusPen, cx - 4, cy, cx + 4, cy);
        g.DrawLine(plusPen, cx, cy - 4, cx, cy + 4);
    }

    private static void DrawTooltip(Graphics g, ToolbarButtonItem item, Size viewport)
    {
        using var font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        SizeF sz = g.MeasureString(item.Tooltip, font);
        int w = (int)Math.Ceiling(sz.Width) + 14;
        int h = (int)Math.Ceiling(sz.Height) + 6;
        int x = Math.Clamp(item.Bounds.X + item.Bounds.Width / 2 - w / 2, 8, Math.Max(8, viewport.Width - w - 8));
        int y = item.Bounds.Top - h - 10;
        if (y < 8) y = item.Bounds.Bottom + 10;

        var rect = new Rectangle(x, y, w, h);
        using var path = DrawingHelpers.CreateRoundedRectPath(rect, 6);
        using var bg = new SolidBrush(Color.FromArgb(235, 18, 18, 24));
        using var border = new Pen(Color.FromArgb(160, 75, 75, 90), 1f);
        g.FillPath(bg, path);
        g.DrawPath(border, path);
        g.DrawString(item.Tooltip, font, Brushes.White, x + 7, y + 3);
    }

    private static bool IsToolActive(ToolbarAction action, ToolMode activeTool) => action switch
    {
        ToolbarAction.ToolSelect => activeTool == ToolMode.Select,
        ToolbarAction.ToolPen => activeTool == ToolMode.Pen,
        ToolbarAction.ToolLine => activeTool == ToolMode.Line,
        ToolbarAction.ToolArrow => activeTool == ToolMode.Arrow,
        ToolbarAction.ToolRectangle => activeTool == ToolMode.Rectangle,
        ToolbarAction.ToolHighlighter => activeTool == ToolMode.Highlighter,
        ToolbarAction.ToolText => activeTool == ToolMode.Text,
        ToolbarAction.ToolBlur => activeTool == ToolMode.Blur,
        _ => false
    };

    private static void DrawButtonContent(Graphics g, ToolbarButtonItem item, Color fg, Color activeColor, float strokeWidth)
    {
        var r = item.Bounds;
        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;

        using var pen = new Pen(fg, 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        using var brush = new SolidBrush(fg);

        switch (item.Action)
        {
            case ToolbarAction.ToolSelect:
                {
                    Point[] cursor =
                    [
                        new(cx - 5, cy - 7),
                        new(cx - 5, cy + 6),
                        new(cx - 1, cy + 2),
                        new(cx + 3, cy + 7),
                        new(cx + 5, cy + 5),
                        new(cx + 2, cy + 1),
                        new(cx + 6, cy + 1)
                    ];
                    g.FillPolygon(brush, cursor);
                }
                break;

            case ToolbarAction.ToolPen:
                g.DrawLine(pen, cx - 6, cy + 6, cx + 5, cy - 5);
                g.DrawLine(pen, cx + 2, cy - 6, cx + 6, cy - 2);
                g.FillPolygon(brush, new Point[] { new(cx - 7, cy + 7), new(cx - 6, cy + 3), new(cx - 3, cy + 6) });
                break;

            case ToolbarAction.ToolLine:
                g.DrawLine(pen, cx - 7, cy + 6, cx + 7, cy - 6);
                break;

            case ToolbarAction.ToolArrow:
                g.DrawLine(pen, cx - 7, cy + 6, cx + 6, cy - 6);
                g.DrawLine(pen, cx + 6, cy - 6, cx + 0, cy - 6);
                g.DrawLine(pen, cx + 6, cy - 6, cx + 6, cy + 0);
                break;

            case ToolbarAction.ToolRectangle:
                g.DrawRectangle(pen, cx - 7, cy - 5, 14, 10);
                break;

            case ToolbarAction.ToolHighlighter:
                using (var hiPen = new Pen(Color.FromArgb(180, fg), 4.5f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                {
                    g.DrawLine(hiPen, cx - 6, cy + 5, cx + 5, cy - 6);
                }
                g.DrawLine(pen, cx - 7, cy + 7, cx + 7, cy + 7);
                break;

            case ToolbarAction.ToolText:
                using (var font = new Font("Segoe UI", 11.5f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("T", font, brush, r, sf);
                }
                break;

            case ToolbarAction.ToolBlur:
                {
                    int startX = cx - 6;
                    int startY = cy - 6;
                    for (int row = 0; row < 3; row++)
                    {
                        for (int col = 0; col < 3; col++)
                        {
                            int alpha = (row + col) % 2 == 0 ? 235 : 95;
                            using var b = new SolidBrush(Color.FromArgb(alpha, fg));
                            g.FillRectangle(b, startX + col * 4 + 1, startY + row * 4 + 1, 3, 3);
                        }
                    }
                }
                break;

            case ToolbarAction.ColorPicker:
                {
                    var swatch = new Rectangle(cx - 8, cy - 8, 16, 16);
                    using var colorBrush = new SolidBrush(activeColor);
                    using var ring = new Pen(Color.White, 1.5f);
                    g.FillEllipse(colorBrush, swatch);
                    g.DrawEllipse(ring, swatch);
                }
                break;

            case ToolbarAction.ThicknessCycle:
                {
                    int dot = Math.Clamp((int)strokeWidth + 2, 4, 12);
                    g.FillEllipse(brush, r.X + 7, cy - dot / 2, dot, dot);
                    using var font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
                    g.DrawString($"{(int)strokeWidth}", font, brush, new RectangleF(r.X + 21, r.Y, r.Width - 21, r.Height), sf);
                }
                break;

            case ToolbarAction.Undo:
                g.DrawArc(pen, cx - 5, cy - 3, 11, 10, 270, 180);
                g.DrawLine(pen, cx - 1, cy - 3, cx - 6, cy - 3);
                g.DrawLine(pen, cx - 6, cy - 3, cx - 3, cy - 6);
                g.DrawLine(pen, cx - 6, cy - 3, cx - 3, cy + 0);
                break;

            case ToolbarAction.Redo:
                g.DrawArc(pen, cx - 6, cy - 3, 11, 10, 90, 180);
                g.DrawLine(pen, cx + 1, cy - 3, cx + 6, cy - 3);
                g.DrawLine(pen, cx + 6, cy - 3, cx + 3, cy - 6);
                g.DrawLine(pen, cx + 6, cy - 3, cx + 3, cy + 0);
                break;

            case ToolbarAction.Copy:
                using (var font = new Font("Segoe UI", 8.8f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("Copy", font, brush, r, sf);
                }
                break;

            case ToolbarAction.Save:
                using (var font = new Font("Segoe UI", 8.8f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("Save", font, brush, r, sf);
                }
                break;

            case ToolbarAction.Cancel:
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                break;
        }
    }
}
