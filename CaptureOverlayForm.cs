using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PelShot;

public sealed class CaptureOverlayForm : Form
{
    private enum ResizeHandle
    {
        None, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, MoveSelection
    }

    private static readonly int[] ThicknessPresets = new int[] { 2, 3, 5, 8, 12 };

    private readonly Bitmap _screenBitmap;
    private readonly OverlayToolbar _toolbar = new();
    private readonly List<AnnotationItem> _annotations = new();
    private readonly Stack<AnnotationItem> _redoStack = new();

    private float _dpiScale = 1f;
    private bool _isSelecting;
    private bool _selectionReady;
    private Point _selectStart;
    private Point _mousePos;
    private Rectangle _selection;

    private ResizeHandle _activeHandle = ResizeHandle.None;
    private Point _dragAnchor;
    private Rectangle _initialSelection;

    private ToolMode _activeTool = ToolMode.Arrow;
    private Color _activeColor = OverlayToolbar.AccentCoral;
    private float _strokeWidth = 3f;
    private float _fontSize = 14f;
    private AnnotationItem? _currentAnnotation;

    // Editable & draggable text badge state
    private TextBox? _activeTextBox;
    private Point _textLocation;
    private AnnotationItem? _editingTextItem;
    private AnnotationItem? _hoveredTextItem;
    private AnnotationItem? _draggingTextItem;
    private Point _textDragOffset;

    public string? StatusMessage { get; private set; }

    public CaptureOverlayForm(Bitmap screenBitmap, Rectangle virtualBounds)
    {
        _screenBitmap = (Bitmap)screenBitmap.Clone();

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = virtualBounds;
        TopMost = true;
        DoubleBuffered = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        _mousePos = PointToClient(Cursor.Position);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);
    }

    private AnnotationItem? HitTestTextAnnotation(Point p)
    {
        for (int i = _annotations.Count - 1; i >= 0; i--)
        {
            var item = _annotations[i];
            if (item.Mode == ToolMode.Text && item.CachedBounds.Contains(p))
            {
                return item;
            }
        }
        return null;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || !_selectionReady) return;

        var hitText = HitTestTextAnnotation(e.Location);
        if (hitText != null)
        {
            _activeTool = ToolMode.Text;
            BeginEditTextAnnotation(hitText);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        // 1. Handle Color popover clicks (can live-update active TextBox without closing it)
        if (_selectionReady && _toolbar.IsPaletteOpen)
        {
            int swatchIdx = _toolbar.HitTestSwatch(e.Location);
            if (swatchIdx >= 0)
            {
                if (swatchIdx < OverlayToolbar.PresetColors.Length)
                {
                    _activeColor = OverlayToolbar.PresetColors[swatchIdx];
                    _toolbar.IsPaletteOpen = false;
                }
                else
                {
                    _toolbar.IsPaletteOpen = false;
                    OpenCustomColorDialog();
                }

                ApplyLiveTextBoxStyle();
                Invalidate();
                return;
            }

            if (!_toolbar.BarBounds.Contains(e.Location))
            {
                _toolbar.IsPaletteOpen = false;
                Invalidate();
            }
        }

        // 2. Handle Font Size popover clicks (can live-update active TextBox without closing it)
        if (_selectionReady && _toolbar.IsFontSizePopoverOpen)
        {
            int optIdx = _toolbar.HitTestFontOption(e.Location);
            if (optIdx >= 0)
            {
                int total = OverlayToolbar.FontSizePresets.Length + 2;
                if (optIdx == 0)
                {
                    _fontSize = Math.Clamp(_fontSize - 2f, 10f, 48f);
                }
                else if (optIdx == total - 1)
                {
                    _fontSize = Math.Clamp(_fontSize + 2f, 10f, 48f);
                }
                else
                {
                    _fontSize = OverlayToolbar.FontSizePresets[optIdx - 1];
                    _toolbar.IsFontSizePopoverOpen = false;
                }

                ApplyLiveTextBoxStyle();
                Invalidate();
                return;
            }

            if (!_toolbar.BarBounds.Contains(e.Location))
            {
                _toolbar.IsFontSizePopoverOpen = false;
                Invalidate();
            }
        }

        // 3. Handle Toolbar clicks
        if (_selectionReady && _toolbar.BarBounds.Contains(e.Location))
        {
            var action = _toolbar.HitTestAction(e.Location);
            bool keepTextOpen = _activeTextBox != null &&
                (action == ToolbarAction.ColorPicker || (action == ToolbarAction.ThicknessCycle && _activeTool == ToolMode.Text));

            if (!keepTextOpen && _activeTextBox != null)
            {
                CommitTextAnnotation();
            }

            HandleToolbarAction(action);
            return;
        }

        // Commit any open inline text box before canvas interaction
        if (_activeTextBox != null)
        {
            CommitTextAnnotation();
        }

        // 4. Initial area selection
        if (!_selectionReady)
        {
            _isSelecting = true;
            _selectStart = e.Location;
            _selection = new Rectangle(e.Location, Size.Empty);
            Invalidate();
            return;
        }

        // 5. Resize handle hit test
        var handle = HitTestHandle(e.Location);
        if (handle != ResizeHandle.None && handle != ResizeHandle.MoveSelection)
        {
            _activeHandle = handle;
            _dragAnchor = e.Location;
            _initialSelection = _selection;
            return;
        }

        // 6. Select mode: drag text badges or move selection
        if (_activeTool == ToolMode.Select)
        {
            var hitText = HitTestTextAnnotation(e.Location);
            if (hitText != null)
            {
                _draggingTextItem = hitText;
                _textDragOffset = new Point(e.Location.X - hitText.Start.X, e.Location.Y - hitText.Start.Y);
                return;
            }

            if (_selection.Contains(e.Location))
            {
                _activeHandle = ResizeHandle.MoveSelection;
                _dragAnchor = e.Location;
                _initialSelection = _selection;
                return;
            }
        }

        // 7. Start annotation inside selection
        if (_selection.Contains(e.Location))
        {
            if (_activeTool == ToolMode.Text)
            {
                var hitText = HitTestTextAnnotation(e.Location);
                if (hitText != null)
                {
                    BeginEditTextAnnotation(hitText);
                }
                else
                {
                    BeginNewTextAnnotation(e.Location);
                }
                return;
            }

            _redoStack.Clear();
            _currentAnnotation = new AnnotationItem
            {
                Mode = _activeTool,
                Color = _activeColor,
                StrokeWidth = _strokeWidth,
                Start = e.Location,
                End = e.Location
            };
            _currentAnnotation.Points.Add(e.Location);
            _annotations.Add(_currentAnnotation);
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _mousePos = e.Location;

        if (_isSelecting)
        {
            _selection = DrawingHelpers.NormalizeRect(_selectStart, e.Location);
            Invalidate();
            return;
        }

        if (_draggingTextItem != null)
        {
            int newX = Math.Clamp(e.Location.X - _textDragOffset.X, _selection.Left, Math.Max(_selection.Left, _selection.Right - 24));
            int newY = Math.Clamp(e.Location.Y - _textDragOffset.Y, _selection.Top, Math.Max(_selection.Top, _selection.Bottom - 20));
            _draggingTextItem.Start = new Point(newX, newY);
            _draggingTextItem.End = _draggingTextItem.Start;
            Invalidate();
            return;
        }

        if (_activeHandle != ResizeHandle.None)
        {
            UpdateSelectionFromHandle(e.Location);
            _toolbar.LayoutForSelection(_selection, ClientSize, _dpiScale);
            Invalidate();
            return;
        }

        if (_currentAnnotation != null)
        {
            _currentAnnotation.End = e.Location;
            if (_currentAnnotation.Mode is ToolMode.Pen or ToolMode.Highlighter)
            {
                _currentAnnotation.Points.Add(e.Location);
            }
            Invalidate();
            return;
        }

        if (!_selectionReady)
        {
            Invalidate();
            return;
        }

        bool hoverChanged = _toolbar.UpdateHover(e.Location);

        AnnotationItem? newHoveredText = (_activeTool is ToolMode.Text or ToolMode.Select) && !_toolbar.HitTestAny(e.Location)
            ? HitTestTextAnnotation(e.Location)
            : null;
        if (newHoveredText != _hoveredTextItem)
        {
            _hoveredTextItem = newHoveredText;
            hoverChanged = true;
        }

        UpdateCursorForPoint(e.Location);
        if (hoverChanged) Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_isSelecting)
        {
            _isSelecting = false;
            if (_selection.Width > 12 && _selection.Height > 12)
            {
                _selectionReady = true;
                _toolbar.LayoutForSelection(_selection, ClientSize, _dpiScale);
            }
            else
            {
                _selection = Rectangle.Empty;
            }
            Invalidate();
            return;
        }

        if (_draggingTextItem != null)
        {
            _draggingTextItem = null;
            Invalidate();
            return;
        }

        if (_activeHandle != ResizeHandle.None)
        {
            _activeHandle = ResizeHandle.None;
            Invalidate();
            return;
        }

        if (_currentAnnotation != null)
        {
            bool isTinyDrag = _currentAnnotation.Mode is ToolMode.Line or ToolMode.Arrow or ToolMode.Rectangle or ToolMode.Blur
                && Math.Abs(_currentAnnotation.End.X - _currentAnnotation.Start.X) < 3
                && Math.Abs(_currentAnnotation.End.Y - _currentAnnotation.Start.Y) < 3;

            if (isTinyDrag)
            {
                _annotations.Remove(_currentAnnotation);
            }

            _currentAnnotation = null;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!_selectionReady) return;

        if (_activeTool == ToolMode.Text || _activeTextBox != null)
        {
            AdjustFontSize(e.Delta > 0 ? 2f : -2f);
            return;
        }

        float delta = e.Delta > 0 ? 1f : -1f;
        _strokeWidth = Math.Clamp(_strokeWidth + delta, 1f, 18f);
        Invalidate();
    }

    private void AdjustFontSize(float delta)
    {
        _fontSize = Math.Clamp(_fontSize + delta, 10f, 48f);
        ApplyLiveTextBoxStyle();
        Invalidate();
    }

    private void HandleToolbarAction(ToolbarAction action)
    {
        switch (action)
        {
            case ToolbarAction.ToolSelect: _activeTool = ToolMode.Select; break;
            case ToolbarAction.ToolPen: _activeTool = ToolMode.Pen; break;
            case ToolbarAction.ToolLine: _activeTool = ToolMode.Line; break;
            case ToolbarAction.ToolArrow: _activeTool = ToolMode.Arrow; break;
            case ToolbarAction.ToolRectangle: _activeTool = ToolMode.Rectangle; break;
            case ToolbarAction.ToolHighlighter: _activeTool = ToolMode.Highlighter; break;
            case ToolbarAction.ToolText: _activeTool = ToolMode.Text; break;
            case ToolbarAction.ToolBlur: _activeTool = ToolMode.Blur; break;
            case ToolbarAction.ColorPicker:
                _toolbar.IsPaletteOpen = !_toolbar.IsPaletteOpen;
                _toolbar.IsFontSizePopoverOpen = false;
                break;
            case ToolbarAction.ThicknessCycle:
                if (_activeTool == ToolMode.Text)
                {
                    _toolbar.IsFontSizePopoverOpen = !_toolbar.IsFontSizePopoverOpen;
                    _toolbar.IsPaletteOpen = false;
                }
                else
                {
                    CycleThickness();
                }
                break;
            case ToolbarAction.Undo:
                UndoAnnotation();
                break;
            case ToolbarAction.Redo:
                RedoAnnotation();
                break;
            case ToolbarAction.Copy:
                CopyToClipboard();
                return;
            case ToolbarAction.Save:
                SaveToFile();
                return;
            case ToolbarAction.Cancel:
                Close();
                return;
        }

        if (action != ToolbarAction.ColorPicker)
        {
            _toolbar.IsPaletteOpen = false;
        }
        if (action != ToolbarAction.ThicknessCycle)
        {
            _toolbar.IsFontSizePopoverOpen = false;
        }

        Invalidate();
    }

    private void CycleThickness()
    {
        int next = ThicknessPresets.FirstOrDefault(p => p > _strokeWidth);
        _strokeWidth = next > 0 ? next : ThicknessPresets[0];
    }

    private void OpenCustomColorDialog()
    {
        TopMost = false;
        using var dialog = new ColorDialog
        {
            Color = _activeColor,
            FullOpen = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _activeColor = dialog.Color;
        }
        TopMost = true;
    }

    private void BeginNewTextAnnotation(Point location)
    {
        _editingTextItem = null;
        _textLocation = location;
        OpenInlineTextBox(location, string.Empty, _fontSize, _activeColor);
    }

    private void BeginEditTextAnnotation(AnnotationItem existing)
    {
        _editingTextItem = existing;
        _textLocation = existing.Start;
        _activeColor = existing.Color;
        _fontSize = Math.Clamp(existing.FontSize, 10f, 48f);
        OpenInlineTextBox(existing.Start, existing.Text, _fontSize, existing.Color);
        Invalidate();
    }

    private void OpenInlineTextBox(Point location, string initialText, float fontSize, Color badgeColor)
    {
        Color fgColor = DrawingHelpers.GetContrastTextColor(badgeColor);
        var boxFont = new Font("Segoe UI", fontSize, FontStyle.Bold);
        Size measured = TextRenderer.MeasureText(initialText + "   ", boxFont);
        int maxAllowedW = Math.Max(160, _selection.Right - location.X - 8);

        _activeTextBox = new TextBox
        {
            Location = location,
            Text = initialText,
            Width = Math.Clamp(measured.Width + 28, 160, maxAllowedW),
            Font = boxFont,
            ForeColor = fgColor,
            BackColor = badgeColor,
            BorderStyle = BorderStyle.FixedSingle
        };

        _activeTextBox.TextChanged += (_, _) => UpdateActiveTextBoxBounds();
        _activeTextBox.MouseWheel += (_, args) => AdjustFontSize(args.Delta > 0 ? 2f : -2f);

        _activeTextBox.KeyDown += (_, args) =>
        {
            if (args.Control && (args.KeyCode == Keys.Oemplus || args.KeyCode == Keys.Add))
            {
                args.SuppressKeyPress = true;
                AdjustFontSize(2f);
            }
            else if (args.Control && (args.KeyCode == Keys.OemMinus || args.KeyCode == Keys.Subtract))
            {
                args.SuppressKeyPress = true;
                AdjustFontSize(-2f);
            }
            else if (args.KeyCode == Keys.Enter)
            {
                args.SuppressKeyPress = true;
                CommitTextAnnotation();
            }
            else if (args.KeyCode == Keys.Escape)
            {
                args.SuppressKeyPress = true;
                CancelTextAnnotation();
            }
        };

        Controls.Add(_activeTextBox);
        _activeTextBox.Focus();
        _activeTextBox.SelectAll();
    }

    private void ApplyLiveTextBoxStyle()
    {
        if (_activeTextBox == null) return;

        var oldFont = _activeTextBox.Font;
        _activeTextBox.Font = new Font("Segoe UI", _fontSize, FontStyle.Bold);
        oldFont.Dispose();

        _activeTextBox.BackColor = _activeColor;
        _activeTextBox.ForeColor = DrawingHelpers.GetContrastTextColor(_activeColor);
        UpdateActiveTextBoxBounds();
        _activeTextBox.Focus();
    }

    private void UpdateActiveTextBoxBounds()
    {
        if (_activeTextBox == null) return;
        Size measured = TextRenderer.MeasureText(_activeTextBox.Text + "   ", _activeTextBox.Font);
        int maxW = Math.Max(160, _selection.Right - _activeTextBox.Left - 8);
        _activeTextBox.Width = Math.Clamp(measured.Width + 28, 160, maxW);
    }

    private void CommitTextAnnotation()
    {
        if (_activeTextBox == null) return;
        string text = _activeTextBox.Text.Trim();
        float fontSize = _fontSize;

        Controls.Remove(_activeTextBox);
        _activeTextBox.Dispose();
        _activeTextBox = null;

        if (_editingTextItem != null)
        {
            if (string.IsNullOrEmpty(text))
            {
                _annotations.Remove(_editingTextItem);
            }
            else
            {
                _editingTextItem.Text = text;
                _editingTextItem.Color = _activeColor;
                _editingTextItem.FontSize = fontSize;
            }
            _editingTextItem = null;
        }
        else if (!string.IsNullOrEmpty(text))
        {
            _redoStack.Clear();
            _annotations.Add(new AnnotationItem
            {
                Mode = ToolMode.Text,
                Color = _activeColor,
                StrokeWidth = _strokeWidth,
                Start = _textLocation,
                End = _textLocation,
                Text = text,
                FontSize = fontSize
            });
        }
        Invalidate();
    }

    private void CancelTextAnnotation()
    {
        if (_activeTextBox == null) return;
        Controls.Remove(_activeTextBox);
        _activeTextBox.Dispose();
        _activeTextBox = null;
        _editingTextItem = null;
        Invalidate();
    }

    private void UndoAnnotation()
    {
        if (_annotations.Count == 0) return;
        var last = _annotations[_annotations.Count - 1];
        _annotations.RemoveAt(_annotations.Count - 1);
        _redoStack.Push(last);
        Invalidate();
    }

    private void RedoAnnotation()
    {
        if (_redoStack.Count == 0) return;
        _annotations.Add(_redoStack.Pop());
        Invalidate();
    }

    private ResizeHandle HitTestHandle(Point p)
    {
        const int hit = 8;
        int left = _selection.Left;
        int right = _selection.Right;
        int top = _selection.Top;
        int bottom = _selection.Bottom;
        int midX = left + _selection.Width / 2;
        int midY = top + _selection.Height / 2;

        if (Near(p, left, top, hit)) return ResizeHandle.TopLeft;
        if (Near(p, right, top, hit)) return ResizeHandle.TopRight;
        if (Near(p, right, bottom, hit)) return ResizeHandle.BottomRight;
        if (Near(p, left, bottom, hit)) return ResizeHandle.BottomLeft;
        if (Near(p, midX, top, hit)) return ResizeHandle.Top;
        if (Near(p, right, midY, hit)) return ResizeHandle.Right;
        if (Near(p, midX, bottom, hit)) return ResizeHandle.Bottom;
        if (Near(p, left, midY, hit)) return ResizeHandle.Left;

        return _selection.Contains(p) ? ResizeHandle.MoveSelection : ResizeHandle.None;
    }

    private static bool Near(Point p, int x, int y, int radius) =>
        Math.Abs(p.X - x) <= radius && Math.Abs(p.Y - y) <= radius;

    private void UpdateCursorForPoint(Point p)
    {
        if (_toolbar.HitTestAny(p))
        {
            Cursor = Cursors.Hand;
            return;
        }

        if (_hoveredTextItem != null)
        {
            Cursor = _activeTool == ToolMode.Text ? Cursors.IBeam : Cursors.SizeAll;
            return;
        }

        var handle = HitTestHandle(p);
        Cursor = handle switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => Cursors.SizeNWSE,
            ResizeHandle.TopRight or ResizeHandle.BottomLeft => Cursors.SizeNESW,
            ResizeHandle.Top or ResizeHandle.Bottom => Cursors.SizeNS,
            ResizeHandle.Left or ResizeHandle.Right => Cursors.SizeWE,
            ResizeHandle.MoveSelection when _activeTool == ToolMode.Select => Cursors.SizeAll,
            ResizeHandle.MoveSelection when _activeTool == ToolMode.Text => Cursors.IBeam,
            _ => Cursors.Cross
        };
    }

    private void UpdateSelectionFromHandle(Point mouse)
    {
        int dx = mouse.X - _dragAnchor.X;
        int dy = mouse.Y - _dragAnchor.Y;
        const int minSize = 20;

        int left = _initialSelection.Left;
        int top = _initialSelection.Top;
        int right = _initialSelection.Right;
        int bottom = _initialSelection.Bottom;

        switch (_activeHandle)
        {
            case ResizeHandle.MoveSelection:
                int newX = Math.Clamp(left + dx, 0, Math.Max(0, ClientSize.Width - _initialSelection.Width));
                int newY = Math.Clamp(top + dy, 0, Math.Max(0, ClientSize.Height - _initialSelection.Height));
                _selection = new Rectangle(newX, newY, _initialSelection.Width, _initialSelection.Height);
                return;
            case ResizeHandle.TopLeft:
                left = Math.Min(right - minSize, left + dx);
                top = Math.Min(bottom - minSize, top + dy);
                break;
            case ResizeHandle.Top:
                top = Math.Min(bottom - minSize, top + dy);
                break;
            case ResizeHandle.TopRight:
                right = Math.Max(left + minSize, right + dx);
                top = Math.Min(bottom - minSize, top + dy);
                break;
            case ResizeHandle.Right:
                right = Math.Max(left + minSize, right + dx);
                break;
            case ResizeHandle.BottomRight:
                right = Math.Max(left + minSize, right + dx);
                bottom = Math.Max(top + minSize, bottom + dy);
                break;
            case ResizeHandle.Bottom:
                bottom = Math.Max(top + minSize, bottom + dy);
                break;
            case ResizeHandle.BottomLeft:
                left = Math.Min(right - minSize, left + dx);
                bottom = Math.Max(top + minSize, bottom + dy);
                break;
            case ResizeHandle.Left:
                left = Math.Min(right - minSize, left + dx);
                break;
        }

        left = Math.Clamp(left, 0, ClientSize.Width - minSize);
        top = Math.Clamp(top, 0, ClientSize.Height - minSize);
        right = Math.Clamp(right, left + minSize, ClientSize.Width);
        bottom = Math.Clamp(bottom, top + minSize, ClientSize.Height);

        _selection = Rectangle.FromLTRB(left, top, right, bottom);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.DrawImage(_screenBitmap, Point.Empty);

        using var dimBrush = new SolidBrush(Color.FromArgb(136, 10, 12, 18));
        using var region = new Region(ClientRectangle);
        if (_selection.Width > 0 && _selection.Height > 0)
        {
            region.Exclude(_selection);
        }
        g.FillRegion(dimBrush, region);

        if (!_selectionReady && !_isSelecting)
        {
            DrawCrosshairGuides(g);
            DrawOnboardingHint(g);
            return;
        }

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            var state = g.Save();
            g.SetClip(_selection);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var item in _annotations)
            {
                if (ReferenceEquals(item, _editingTextItem)) continue;
                DrawingHelpers.DrawAnnotation(g, item, _screenBitmap);
            }

            if (_hoveredTextItem != null && !ReferenceEquals(_hoveredTextItem, _editingTextItem) && _hoveredTextItem.CachedBounds.Width > 0)
            {
                var ringRect = Rectangle.Inflate(_hoveredTextItem.CachedBounds, 3, 3);
                using var ringPath = DrawingHelpers.CreateRoundedRectPath(ringRect, 10);
                using var ringPen = new Pen(Color.FromArgb(215, 255, 255, 255), 1.5f) { DashStyle = DashStyle.Dash };
                g.DrawPath(ringPen, ringPath);
            }

            g.Restore(state);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var outerPen = new Pen(OverlayToolbar.AccentCoral, 2f))
            {
                g.DrawRectangle(outerPen, _selection);
            }
            var innerRect = Rectangle.Inflate(_selection, -1, -1);
            if (innerRect.Width > 0 && innerRect.Height > 0)
            {
                using var innerPen = new Pen(Color.FromArgb(200, 255, 255, 255), 1f);
                g.DrawRectangle(innerPen, innerRect);
            }

            if (_selectionReady)
            {
                DrawResizeHandles(g);
            }

            DrawDimensionBadge(g);

            if (_selectionReady)
            {
                _toolbar.Draw(
                    g,
                    _activeTool,
                    _activeColor,
                    _strokeWidth,
                    _fontSize,
                    _annotations.Count > 0,
                    _redoStack.Count > 0,
                    ClientSize);
            }
        }
    }

    private void DrawCrosshairGuides(Graphics g)
    {
        using var guidePen = new Pen(Color.FromArgb(60, 255, 255, 255), 1f) { DashStyle = DashStyle.Dot };
        g.DrawLine(guidePen, _mousePos.X, 0, _mousePos.X, ClientSize.Height);
        g.DrawLine(guidePen, 0, _mousePos.Y, ClientSize.Width, _mousePos.Y);
    }

    private void DrawOnboardingHint(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        const string hint = "Drag to select capture area   •   Press Esc to cancel";
        using var font = new Font("Segoe UI", 10f, FontStyle.Regular);
        SizeF textSize = g.MeasureString(hint, font);

        int w = (int)Math.Ceiling(textSize.Width) + NativeUiHelper.Scale(38, _dpiScale);
        int h = (int)Math.Ceiling(textSize.Height) + NativeUiHelper.Scale(18, _dpiScale);

        var primary = Screen.PrimaryScreen?.Bounds ?? ClientRectangle;
        int x = (primary.Left - Bounds.Left) + (primary.Width - w) / 2;
        int y = (primary.Top - Bounds.Top) + NativeUiHelper.Scale(38, _dpiScale);

        var shadow = new Rectangle(x, y + 4, w, h);
        using (var sp = DrawingHelpers.CreateRoundedRectPath(shadow, h / 2))
        using (var sb = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        var pill = new Rectangle(x, y, w, h);
        using var path = DrawingHelpers.CreateRoundedRectPath(pill, h / 2);
        using var bg = new SolidBrush(Color.FromArgb(236, 22, 22, 29));
        using var border = new Pen(Color.FromArgb(175, 255, 84, 84), 1.2f);
        g.FillPath(bg, path);
        g.DrawPath(border, path);

        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(hint, font, Brushes.White, pill, sf);
    }

    private void DrawResizeHandles(Graphics g)
    {
        int left = _selection.Left;
        int right = _selection.Right;
        int top = _selection.Top;
        int bottom = _selection.Bottom;
        int midX = left + _selection.Width / 2;
        int midY = top + _selection.Height / 2;

        Point[] pts = new Point[]
        {
            new Point(left, top), new Point(midX, top), new Point(right, top),
            new Point(right, midY), new Point(right, bottom), new Point(midX, bottom),
            new Point(left, bottom), new Point(left, midY)
        };

        using var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0));
        using var fill = new SolidBrush(Color.White);
        using var border = new Pen(OverlayToolbar.AccentCoral, 2f);
        foreach (var pt in pts)
        {
            g.FillEllipse(shadow, pt.X - 4, pt.Y - 3, 9, 9);
            var r = new Rectangle(pt.X - 4, pt.Y - 4, 8, 8);
            g.FillEllipse(fill, r);
            g.DrawEllipse(border, r);
        }
    }

    private void DrawDimensionBadge(Graphics g)
    {
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        string label = $"{_selection.Width} × {_selection.Height} px";
        using var font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
        SizeF sz = g.MeasureString(label, font);

        int w = (int)Math.Ceiling(sz.Width) + NativeUiHelper.Scale(16, _dpiScale);
        int h = (int)Math.Ceiling(sz.Height) + NativeUiHelper.Scale(8, _dpiScale);
        int x = _selection.Left;
        int y = _selection.Top - h - NativeUiHelper.Scale(10, _dpiScale);
        if (y < 8) y = _selection.Top + NativeUiHelper.Scale(10, _dpiScale);

        var rect = new Rectangle(x, y, w, h);
        using var path = DrawingHelpers.CreateRoundedRectPath(rect, 7);
        using var bg = new SolidBrush(Color.FromArgb(232, 20, 20, 27));
        using var border = new Pen(Color.FromArgb(145, 78, 78, 96), 1f);
        g.FillPath(bg, path);
        g.DrawPath(border, path);

        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(label, font, Brushes.White, rect, sf);
    }

    private Bitmap RenderFinalImage()
    {
        if (_activeTextBox != null)
        {
            CommitTextAnnotation();
        }

        var result = new Bitmap(_selection.Width, _selection.Height);
        using var g = Graphics.FromImage(result);
        g.DrawImage(
            _screenBitmap,
            new Rectangle(0, 0, _selection.Width, _selection.Height),
            _selection,
            GraphicsUnit.Pixel);

        g.TranslateTransform(-_selection.X, -_selection.Y);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var item in _annotations)
        {
            DrawingHelpers.DrawAnnotation(g, item, _screenBitmap);
        }
        return result;
    }

    private void CopyToClipboard()
    {
        if (!_selectionReady) return;
        using var img = RenderFinalImage();
        Clipboard.SetImage(img);
        StatusMessage = "Screenshot copied to clipboard.";
        Close();
    }

    private void SaveToFile()
    {
        if (!_selectionReady) return;
        TopMost = false;

        using var dialog = new SaveFileDialog
        {
            Title = "Save Screenshot",
            Filter = "PNG Image|*.png|JPEG Image|*.jpg",
            FileName = $"PelShot_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            using var img = RenderFinalImage();
            var format = dialog.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                ? ImageFormat.Jpeg
                : ImageFormat.Png;
            img.Save(dialog.FileName, format);
            StatusMessage = $"Saved to {Path.GetFileName(dialog.FileName)}";
            Close();
        }
        else
        {
            TopMost = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_activeTextBox != null) return;

        if (e.KeyCode == Keys.Escape)
        {
            if (_toolbar.IsPaletteOpen || _toolbar.IsFontSizePopoverOpen)
            {
                _toolbar.IsPaletteOpen = false;
                _toolbar.IsFontSizePopoverOpen = false;
                Invalidate();
            }
            else
            {
                Close();
            }
            return;
        }

        if (e.Control && e.KeyCode == Keys.C && _selectionReady) { CopyToClipboard(); return; }
        if (e.Control && e.KeyCode == Keys.S && _selectionReady) { SaveToFile(); return; }
        if (e.Control && e.KeyCode == Keys.Z) { UndoAnnotation(); return; }
        if (e.Control && e.KeyCode == Keys.Y) { RedoAnnotation(); return; }

        if (_selectionReady && _activeTool == ToolMode.Text && e.Control)
        {
            if (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add)
            {
                AdjustFontSize(2f);
                return;
            }
            if (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract)
            {
                AdjustFontSize(-2f);
                return;
            }
        }

        if (_selectionReady && !e.Control && !e.Alt)
        {
            switch (e.KeyCode)
            {
                case Keys.V: _activeTool = ToolMode.Select; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.P: _activeTool = ToolMode.Pen; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.L: _activeTool = ToolMode.Line; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.A: _activeTool = ToolMode.Arrow; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.R: _activeTool = ToolMode.Rectangle; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.H: _activeTool = ToolMode.Highlighter; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
                case Keys.T: _activeTool = ToolMode.Text; Invalidate(); break;
                case Keys.B: _activeTool = ToolMode.Blur; _toolbar.IsFontSizePopoverOpen = false; Invalidate(); break;
            }
        }

        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _activeTextBox?.Dispose();
            _screenBitmap.Dispose();
        }
        base.Dispose(disposing);
    }
}
