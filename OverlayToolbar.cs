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
    ScrollCapture,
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
    public int LogicalWidth { get; init; } = 36;
}

public sealed class OverlayToolbar
{
    public static readonly Color AccentCoral = Color.FromArgb(255, 84, 84);
    private static readonly Color BarBg = Color.FromArgb(244, 22, 22, 29);
    private static readonly Color BarBorder = Color.FromArgb(200, 66, 66, 82);
    private static readonly Color HoverBg = Color.FromArgb(230, 48, 48, 62);
    private static readonly Color IconColor = Color.FromArgb(236, 236, 245);
    private static readonly Color IconMuted = Color.FromArgb(108, 108, 126);
    private static readonly Color DividerColor = Color.FromArgb(135, 72, 72, 88);

    public static readonly Color[] PresetColors = new Color[]
    {
        Color.FromArgb(255, 84, 84),   // PelShot Coral Red
        Color.FromArgb(251, 146, 60),  // Warm Orange
        Color.FromArgb(250, 204, 21),  // Vivid Yellow
        Color.FromArgb(34, 197, 94),   // Emerald Green
        Color.FromArgb(56, 189, 248),  // Sky Blue
        Color.FromArgb(168, 85, 247),  // Violet
        Color.FromArgb(255, 255, 255), // White
        Color.FromArgb(17, 24, 39)     // Charcoal Black
    };

    public static readonly float[] FontSizePresets = new float[] { 12f, 14f, 18f, 24f, 32f, 40f };

    private float _dpiScale = 1f;
    private readonly List<ToolbarButtonItem> _items;

    public Rectangle BarBounds { get; private set; }
    public Rectangle PaletteBounds { get; private set; }
    public Rectangle FontSizePopoverBounds { get; private set; }

    public bool IsPaletteOpen { get; set; }
    public bool IsFontSizePopoverOpen { get; set; }

    public ToolbarAction HoveredAction { get; private set; } = ToolbarAction.None;
    public int HoveredSwatchIndex { get; private set; } = -1;
    public int HoveredFontOptionIndex { get; private set; } = -1; // 0 = '-', 1..N = presets, N+1 = '+'

    public OverlayToolbar()
    {
        _items = new List<ToolbarButtonItem>
        {
            new() { Action = ToolbarAction.ToolSelect, Tooltip = "Move / Resize (V)" },
            new() { Action = ToolbarAction.ToolPen, Tooltip = "Pen (P)" },
            new() { Action = ToolbarAction.ToolLine, Tooltip = "Line (L)" },
            new() { Action = ToolbarAction.ToolArrow, Tooltip = "Arrow (A)" },
            new() { Action = ToolbarAction.ToolRectangle, Tooltip = "Rectangle (R)" },
            new() { Action = ToolbarAction.ToolHighlighter, Tooltip = "Highlighter (H)" },
            new() { Action = ToolbarAction.ToolText, Tooltip = "Text Badge (T) — Click existing to edit" },
            new() { Action = ToolbarAction.ToolBlur, Tooltip = "Blur / Pixelate (B)" },

            new() { Action = ToolbarAction.ColorPicker, Tooltip = "Color Palette", IsSeparatorBefore = true },
            new() { Action = ToolbarAction.ThicknessCycle, Tooltip = "Stroke Size (Click or Scroll)", LogicalWidth = 54 },

            new() { Action = ToolbarAction.Undo, Tooltip = "Undo (Ctrl+Z)", IsSeparatorBefore = true },
            new() { Action = ToolbarAction.Redo, Tooltip = "Redo (Ctrl+Y)" },

            new() { Action = ToolbarAction.ScrollCapture, Tooltip = "Scroll Capture Region", IsSeparatorBefore = true },
            new() { Action = ToolbarAction.Copy, Tooltip = "Copy to Clipboard (Ctrl+C)", IsPrimary = true, LogicalWidth = 78 },
            new() { Action = ToolbarAction.Save, Tooltip = "Save Image (Ctrl+S)", IsSuccess = true, LogicalWidth = 76 },
            new() { Action = ToolbarAction.Cancel, Tooltip = "Cancel (Esc)", IsDanger = true }
        };
    }

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    public void LayoutForSelection(Rectangle selection, Size viewport, float dpiScale)
    {
        _dpiScale = Math.Max(1f, dpiScale);

        int padX = S(9);
        int padY = S(7);
        int btnH = S(34);
        int btnGap = S(3);
        int sepW = S(11);

        int totalWidth = padX * 2;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].IsSeparatorBefore) totalWidth += sepW;
            totalWidth += S(_items[i].LogicalWidth);
            if (i < _items.Count - 1) totalWidth += btnGap;
        }

        int totalHeight = btnH + padY * 2;
        int margin = S(12);
        int x = Math.Clamp(selection.Right - totalWidth, margin, Math.Max(margin, viewport.Width - totalWidth - margin));
        int y = selection.Bottom + margin;

        if (y + totalHeight > viewport.Height - margin)
        {
            y = selection.Top - totalHeight - margin;
        }
        if (y < margin)
        {
            y = Math.Max(margin, selection.Bottom - totalHeight - margin);
        }

        BarBounds = new Rectangle(x, y, totalWidth, totalHeight);

        int cursorX = x + padX;
        int cursorY = y + padY;
        foreach (var item in _items)
        {
            if (item.IsSeparatorBefore) cursorX += sepW;
            int bw = S(item.LogicalWidth);
            item.Bounds = new Rectangle(cursorX, cursorY, bw, btnH);
            cursorX += bw + btnGap;
        }

        // Color palette popover
        var colorBtn = _items.First(i => i.Action == ToolbarAction.ColorPicker);
        int swatchCount = PresetColors.Length + 1;
        int popW = swatchCount * S(28) + S(18);
        int popH = S(42);
        int popX = Math.Clamp(colorBtn.Bounds.Left - popW / 2 + colorBtn.Bounds.Width / 2, margin, Math.Max(margin, viewport.Width - popW - margin));
        int popY = BarBounds.Bottom + S(8);
        if (popY + popH > viewport.Height - margin)
        {
            popY = BarBounds.Top - popH - S(8);
        }
        PaletteBounds = new Rectangle(popX, popY, popW, popH);

        // Font size popover (anchored to ThicknessCycle / Font Size button)
        var sizeBtn = _items.First(i => i.Action == ToolbarAction.ThicknessCycle);
        int fontOptionCount = FontSizePresets.Length + 2; // '-' + presets + '+'
        int chipW = S(30);
        int chipGap = S(4);
        int fontPopW = S(16) + fontOptionCount * chipW + (fontOptionCount - 1) * chipGap;
        int fontPopH = S(42);
        int fontPopX = Math.Clamp(sizeBtn.Bounds.Left - fontPopW / 2 + sizeBtn.Bounds.Width / 2, margin, Math.Max(margin, viewport.Width - fontPopW - margin));
        int fontPopY = BarBounds.Bottom + S(8);
        if (fontPopY + fontPopH > viewport.Height - margin)
        {
            fontPopY = BarBounds.Top - fontPopH - S(8);
        }
        FontSizePopoverBounds = new Rectangle(fontPopX, fontPopY, fontPopW, fontPopH);
    }

    public bool UpdateHover(Point mouse)
    {
        var prevAction = HoveredAction;
        var prevSwatch = HoveredSwatchIndex;
        var prevFontOpt = HoveredFontOptionIndex;

        HoveredAction = ToolbarAction.None;
        HoveredSwatchIndex = -1;
        HoveredFontOptionIndex = -1;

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
        else if (IsFontSizePopoverOpen && FontSizePopoverBounds.Contains(mouse))
        {
            int count = FontSizePresets.Length + 2;
            for (int i = 0; i < count; i++)
            {
                if (GetFontOptionRect(i).Contains(mouse))
                {
                    HoveredFontOptionIndex = i;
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

        return prevAction != HoveredAction || prevSwatch != HoveredSwatchIndex || prevFontOpt != HoveredFontOptionIndex;
    }

    public bool HitTestAny(Point mouse)
    {
        return BarBounds.Contains(mouse)
            || (IsPaletteOpen && PaletteBounds.Contains(mouse))
            || (IsFontSizePopoverOpen && FontSizePopoverBounds.Contains(mouse));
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

    public int HitTestFontOption(Point mouse)
    {
        if (!IsFontSizePopoverOpen || !FontSizePopoverBounds.Contains(mouse)) return -1;
        int count = FontSizePresets.Length + 2;
        for (int i = 0; i < count; i++)
        {
            if (GetFontOptionRect(i).Contains(mouse)) return i;
        }
        return -1;
    }

    private Rectangle GetSwatchRect(int index)
    {
        int x = PaletteBounds.X + S(11) + index * S(28);
        int y = PaletteBounds.Y + S(10);
        return new Rectangle(x, y, S(22), S(22));
    }

    private Rectangle GetFontOptionRect(int index)
    {
        int chipW = S(30);
        int chipH = S(26);
        int chipGap = S(4);
        int x = FontSizePopoverBounds.X + S(8) + index * (chipW + chipGap);
        int y = FontSizePopoverBounds.Y + (FontSizePopoverBounds.Height - chipH) / 2;
        return new Rectangle(x, y, chipW, chipH);
    }

    public void Draw(Graphics g, ToolMode activeTool, Color activeColor, float strokeWidth, float fontSize, bool canUndo, bool canRedo, Size viewport)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var shadowOuter = new Rectangle(BarBounds.X - S(2), BarBounds.Y + S(6), BarBounds.Width + S(4), BarBounds.Height + S(2));
        using (var sp1 = DrawingHelpers.CreateRoundedRectPath(shadowOuter, S(14)))
        using (var sb1 = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
        {
            g.FillPath(sb1, sp1);
        }

        var shadowInner = new Rectangle(BarBounds.X, BarBounds.Y + S(3), BarBounds.Width, BarBounds.Height);
        using (var sp2 = DrawingHelpers.CreateRoundedRectPath(shadowInner, S(13)))
        using (var sb2 = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            g.FillPath(sb2, sp2);
        }

        using (var barPath = DrawingHelpers.CreateRoundedRectPath(BarBounds, S(12)))
        using (var bgBrush = new SolidBrush(BarBg))
        using (var borderPen = new Pen(BarBorder, 1f))
        {
            g.FillPath(bgBrush, barPath);
            g.DrawPath(borderPen, barPath);
        }

        using (var rimPen = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
        {
            g.DrawLine(rimPen, BarBounds.Left + S(14), BarBounds.Top + 1, BarBounds.Right - S(14), BarBounds.Top + 1);
        }

        ToolbarButtonItem? hoveredItem = null;
        int sepW = S(11);

        foreach (var item in _items)
        {
            if (item.IsSeparatorBefore)
            {
                int sepX = item.Bounds.Left - sepW / 2 - 1;
                using var divPen = new Pen(DividerColor, 1f);
                g.DrawLine(divPen, sepX, BarBounds.Top + S(11), sepX, BarBounds.Bottom - S(11));
            }

            bool isActive = IsToolActive(item.Action, activeTool)
                || (item.Action == ToolbarAction.ColorPicker && IsPaletteOpen)
                || (item.Action == ToolbarAction.ThicknessCycle && IsFontSizePopoverOpen);
            bool isHovered = HoveredAction == item.Action;
            bool isDisabled = (item.Action == ToolbarAction.Undo && !canUndo)
                || (item.Action == ToolbarAction.Redo && !canRedo);

            if (isHovered) hoveredItem = item;

            Color? fill = null;
            if (item.IsPrimary)
            {
                fill = isHovered ? Color.FromArgb(255, 105, 105) : AccentCoral;
            }
            else if (item.IsSuccess)
            {
                fill = isHovered ? Color.FromArgb(38, 178, 104) : Color.FromArgb(24, 150, 84);
            }
            else if (item.IsDanger && isHovered)
            {
                fill = Color.FromArgb(215, 64, 64);
            }
            else if (isActive)
            {
                fill = Color.FromArgb(240, 255, 84, 84);
            }
            else if (isHovered && !isDisabled)
            {
                fill = HoverBg;
            }

            if (fill.HasValue)
            {
                using var btnPath = DrawingHelpers.CreateRoundedRectPath(item.Bounds, S(8));
                using var btnBrush = new SolidBrush(fill.Value);
                g.FillPath(btnBrush, btnPath);
            }

            Color fg = isDisabled ? IconMuted : (isActive || item.IsPrimary || item.IsSuccess ? Color.White : IconColor);
            DrawButtonContent(g, item, fg, activeTool, activeColor, strokeWidth, fontSize);
        }

        if (IsPaletteOpen)
        {
            DrawColorPopover(g, activeColor);
        }

        if (IsFontSizePopoverOpen)
        {
            DrawFontSizePopover(g, fontSize);
        }

        if (hoveredItem != null && !IsPaletteOpen && !IsFontSizePopoverOpen)
        {
            string tip = hoveredItem.Action == ToolbarAction.ThicknessCycle && activeTool == ToolMode.Text
                ? "Font Size (Click, Scroll, or Ctrl ±)"
                : hoveredItem.Tooltip;
            DrawTooltip(g, hoveredItem, tip, viewport);
        }
    }

    private void DrawColorPopover(Graphics g, Color activeColor)
    {
        var shadowRect = new Rectangle(PaletteBounds.X, PaletteBounds.Y + S(4), PaletteBounds.Width, PaletteBounds.Height);
        using (var sp = DrawingHelpers.CreateRoundedRectPath(shadowRect, S(11)))
        using (var sb = new SolidBrush(Color.FromArgb(100, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        using (var path = DrawingHelpers.CreateRoundedRectPath(PaletteBounds, S(10)))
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
                var ring = Rectangle.Inflate(r, S(2), S(2));
                using var ringPen = new Pen(selected ? Color.White : Color.FromArgb(165, 255, 255, 255), 1.6f);
                g.DrawEllipse(ringPen, ring);
            }

            using var fill = new SolidBrush(PresetColors[i]);
            g.FillEllipse(fill, r);
            using var outline = new Pen(Color.FromArgb(80, 255, 255, 255), 1f);
            g.DrawEllipse(outline, r);
        }

        var customRect = GetSwatchRect(PresetColors.Length);
        using (var bg = new SolidBrush(HoveredSwatchIndex == PresetColors.Length ? HoverBg : Color.FromArgb(44, 44, 56)))
        using (var border = new Pen(Color.FromArgb(145, 145, 166), 1f))
        {
            g.FillEllipse(bg, customRect);
            g.DrawEllipse(border, customRect);
        }
        using var plusPen = new Pen(Color.White, NativeUiHelper.ScaleF(1.7f, _dpiScale)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int cx = customRect.X + customRect.Width / 2;
        int cy = customRect.Y + customRect.Height / 2;
        int arm = S(4);
        g.DrawLine(plusPen, cx - arm, cy, cx + arm, cy);
        g.DrawLine(plusPen, cx, cy - arm, cx, cy + arm);
    }

    private void DrawFontSizePopover(Graphics g, float currentFontSize)
    {
        var shadowRect = new Rectangle(FontSizePopoverBounds.X, FontSizePopoverBounds.Y + S(4), FontSizePopoverBounds.Width, FontSizePopoverBounds.Height);
        using (var sp = DrawingHelpers.CreateRoundedRectPath(shadowRect, S(11)))
        using (var sb = new SolidBrush(Color.FromArgb(100, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        using (var path = DrawingHelpers.CreateRoundedRectPath(FontSizePopoverBounds, S(10)))
        using (var bg = new SolidBrush(BarBg))
        using (var border = new Pen(BarBorder, 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }

        using var chipFont = new Font("Segoe UI", 8.2f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        int totalCount = FontSizePresets.Length + 2;
        for (int i = 0; i < totalCount; i++)
        {
            var r = GetFontOptionRect(i);
            bool hovered = HoveredFontOptionIndex == i;
            bool isMinus = i == 0;
            bool isPlus = i == totalCount - 1;
            bool isSelected = !isMinus && !isPlus && Math.Abs(FontSizePresets[i - 1] - currentFontSize) < 0.5f;

            Color? chipBg = null;
            if (isSelected)
            {
                chipBg = AccentCoral;
            }
            else if (hovered)
            {
                chipBg = HoverBg;
            }
            else if (isMinus || isPlus)
            {
                chipBg = Color.FromArgb(36, 36, 46);
            }

            if (chipBg.HasValue)
            {
                using var cp = DrawingHelpers.CreateRoundedRectPath(r, S(6));
                using var cb = new SolidBrush(chipBg.Value);
                g.FillPath(cb, cp);
            }

            string label = isMinus ? "−" : (isPlus ? "+" : $"{(int)FontSizePresets[i - 1]}");
            Color textColor = isSelected ? Color.White : IconColor;
            using var tb = new SolidBrush(textColor);
            g.DrawString(label, chipFont, tb, r, sf);
        }
    }

    private void DrawTooltip(Graphics g, ToolbarButtonItem item, string tooltipText, Size viewport)
    {
        using var font = new Font("Segoe UI", 8.3f, FontStyle.Regular);
        SizeF sz = g.MeasureString(tooltipText, font);
        int w = (int)Math.Ceiling(sz.Width) + S(16);
        int h = (int)Math.Ceiling(sz.Height) + S(8);
        int x = Math.Clamp(item.Bounds.X + item.Bounds.Width / 2 - w / 2, S(8), Math.Max(S(8), viewport.Width - w - S(8)));
        int y = item.Bounds.Top - h - S(12);
        if (y < S(8)) y = item.Bounds.Bottom + S(12);

        var rect = new Rectangle(x, y, w, h);
        using var path = DrawingHelpers.CreateRoundedRectPath(rect, S(7));
        using var bg = new SolidBrush(Color.FromArgb(240, 16, 16, 22));
        using var border = new Pen(Color.FromArgb(165, 72, 72, 88), 1f);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.FillPath(bg, path);
        g.DrawPath(border, path);
        g.DrawString(tooltipText, font, Brushes.White, rect, sf);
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

    private void DrawButtonContent(Graphics g, ToolbarButtonItem item, Color fg, ToolMode activeTool, Color activeColor, float strokeWidth, float fontSize)
    {
        var r = item.Bounds;
        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;

        using var pen = new Pen(fg, NativeUiHelper.ScaleF(1.7f, _dpiScale))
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
                    Point[] cursor = new Point[]
                    {
                        new Point(cx - S(5), cy - S(7)),
                        new Point(cx - S(5), cy + S(6)),
                        new Point(cx - S(1), cy + S(2)),
                        new Point(cx + S(3), cy + S(7)),
                        new Point(cx + S(5), cy + S(5)),
                        new Point(cx + S(2), cy + S(1)),
                        new Point(cx + S(6), cy + S(1))
                    };
                    g.FillPolygon(brush, cursor);
                }
                break;

            case ToolbarAction.ToolPen:
                g.DrawLine(pen, cx - S(6), cy + S(6), cx + S(5), cy - S(5));
                g.DrawLine(pen, cx + S(2), cy - S(6), cx + S(6), cy - S(2));
                g.FillPolygon(brush, new Point[] { new Point(cx - S(7), cy + S(7)), new Point(cx - S(6), cy + S(3)), new Point(cx - S(3), cy + S(6)) });
                break;

            case ToolbarAction.ToolLine:
                g.DrawLine(pen, cx - S(7), cy + S(6), cx + S(7), cy - S(6));
                break;

            case ToolbarAction.ToolArrow:
                g.DrawLine(pen, cx - S(7), cy + S(6), cx + S(6), cy - S(6));
                g.DrawLine(pen, cx + S(6), cy - S(6), cx, cy - S(6));
                g.DrawLine(pen, cx + S(6), cy - S(6), cx + S(6), cy);
                break;

            case ToolbarAction.ToolRectangle:
                g.DrawRectangle(pen, cx - S(7), cy - S(5), S(14), S(10));
                break;

            case ToolbarAction.ToolHighlighter:
                using (var hiPen = new Pen(Color.FromArgb(185, fg), NativeUiHelper.ScaleF(4.2f, _dpiScale)) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                {
                    g.DrawLine(hiPen, cx - S(6), cy + S(5), cx + S(5), cy - S(6));
                }
                g.DrawLine(pen, cx - S(7), cy + S(7), cx + S(7), cy + S(7));
                break;

            case ToolbarAction.ToolText:
                using (var font = new Font("Segoe UI", 11f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString("T", font, brush, r, sf);
                }
                break;

            case ToolbarAction.ToolBlur:
                {
                    int startX = cx - S(6);
                    int startY = cy - S(6);
                    int step = S(4);
                    int cell = Math.Max(2, S(3));
                    for (int row = 0; row < 3; row++)
                    {
                        for (int col = 0; col < 3; col++)
                        {
                            int alpha = (row + col) % 2 == 0 ? 235 : 95;
                            using var b = new SolidBrush(Color.FromArgb(alpha, fg));
                            g.FillRectangle(b, startX + col * step + 1, startY + row * step + 1, cell, cell);
                        }
                    }
                }
                break;

            case ToolbarAction.ColorPicker:
                {
                    int sz = S(16);
                    var swatch = new Rectangle(cx - sz / 2, cy - sz / 2, sz, sz);
                    using var colorBrush = new SolidBrush(activeColor);
                    using var ring = new Pen(Color.White, 1.5f);
                    g.FillEllipse(colorBrush, swatch);
                    g.DrawEllipse(ring, swatch);
                }
                break;

            case ToolbarAction.ThicknessCycle:
                if (activeTool == ToolMode.Text)
                {
                    using var font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
                    using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString($"{(int)fontSize}pt", font, brush, new RectangleF(r.X + S(2), r.Y, r.Width - S(12), r.Height), sf);

                    // Subtle dropdown chevron
                    int chX = r.Right - S(10);
                    int chY = cy - S(1);
                    g.DrawLine(pen, chX - S(2), chY, chX, chY + S(2));
                    g.DrawLine(pen, chX, chY + S(2), chX + S(2), chY);
                }
                else
                {
                    int dot = S(Math.Clamp((int)strokeWidth + 2, 4, 11));
                    g.FillEllipse(brush, r.X + S(10), cy - dot / 2, dot, dot);
                    using var font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString($"{(int)strokeWidth}", font, brush, new RectangleF(r.X + S(26), r.Y, r.Width - S(26), r.Height), sf);
                }
                break;

            case ToolbarAction.Undo:
                g.DrawArc(pen, cx - S(5), cy - S(3), S(11), S(10), 270, 180);
                g.DrawLine(pen, cx - S(1), cy - S(3), cx - S(6), cy - S(3));
                g.DrawLine(pen, cx - S(6), cy - S(3), cx - S(3), cy - S(6));
                g.DrawLine(pen, cx - S(6), cy - S(3), cx - S(3), cy);
                break;

            case ToolbarAction.Redo:
                g.DrawArc(pen, cx - S(6), cy - S(3), S(11), S(10), 90, 180);
                g.DrawLine(pen, cx + S(1), cy - S(3), cx + S(6), cy - S(3));
                g.DrawLine(pen, cx + S(6), cy - S(3), cx + S(3), cy - S(6));
                g.DrawLine(pen, cx + S(6), cy - S(3), cx + S(3), cy);
                break;

            case ToolbarAction.ScrollCapture:
                {
                    g.DrawLine(pen, cx, cy - S(7), cx, cy + S(6));
                    g.DrawLine(pen, cx - S(4), cy + S(2), cx, cy + S(6));
                    g.DrawLine(pen, cx + S(4), cy + S(2), cx, cy + S(6));
                    g.DrawLine(pen, cx - S(5), cy - S(7), cx + S(5), cy - S(7));
                }
                break;

            case ToolbarAction.Copy:
                {
                    int ix = r.X + S(11);
                    int iy = cy - S(6);
                    g.DrawRectangle(pen, ix + S(3), iy, S(8), S(9));
                    g.DrawLine(pen, ix, iy + S(3), ix, iy + S(12));
                    g.DrawLine(pen, ix, iy + S(12), ix + S(7), iy + S(12));
                    using var font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString("Copy", font, brush, new RectangleF(r.X + S(28), r.Y, r.Width - S(28), r.Height), sf);
                }
                break;

            case ToolbarAction.Save:
                {
                    int ix = r.X + S(11);
                    int iy = cy - S(6);
                    g.DrawLine(pen, ix + S(4), iy, ix + S(4), iy + S(8));
                    g.DrawLine(pen, ix + S(1), iy + S(5), ix + S(4), iy + S(8));
                    g.DrawLine(pen, ix + S(7), iy + S(5), ix + S(4), iy + S(8));
                    g.DrawLine(pen, ix, iy + S(11), ix + S(9), iy + S(11));
                    using var font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString("Save", font, brush, new RectangleF(r.X + S(28), r.Y, r.Width - S(28), r.Height), sf);
                }
                break;

            case ToolbarAction.Cancel:
                g.DrawLine(pen, cx - S(5), cy - S(5), cx + S(5), cy + S(5));
                g.DrawLine(pen, cx + S(5), cy - S(5), cx - S(5), cy + S(5));
                break;
        }
    }
}
