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

    private enum TopBarHover
    {
        None,
        BrowserTab,
        FullPageScroll
    }

    private static readonly int[] ThicknessPresets = new int[] { 2, 3, 5, 8, 12 };

    private readonly Bitmap _screenBitmap;
    private readonly List<SnapTarget> _snapTargets;
    private readonly SnapTarget? _activeBrowser;
    private readonly OverlayToolbar _toolbar = new();
    private readonly List<AnnotationItem> _annotations = new();
    private readonly Stack<AnnotationItem> _redoStack = new();

    private float _dpiScale = 1f;
    private bool _isSelecting;
    private bool _isMouseDownPending;
    private bool _selectionReady;
    private Point _selectStart;
    private Point _mousePos;
    private Rectangle _selection;

    // Smart Snap state
    private Rectangle _hoveredSnapRect = Rectangle.Empty;
    private string _hoveredSnapLabel = string.Empty;
    private Rectangle _topBarRect;
    private Rectangle _topBtnBrowserTabRect;
    private Rectangle _topBtnFullScrollRect;
    private TopBarHover _topBarHover = TopBarHover.None;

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
    public SnapTarget? RequestedScrollTarget { get; private set; }
    public Rectangle RequestedScrollRegion { get; private set; }

    public CaptureOverlayForm(Bitmap screenBitmap, Rectangle virtualBounds, List<SnapTarget> snapTargets, SnapTarget? activeBrowser)
    {
        _screenBitmap = (Bitmap)screenBitmap.Clone();
        _snapTargets = snapTargets;
        _activeBrowser = activeBrowser;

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

    private int S(int px) => NativeUiHelper.Scale(px, _dpiScale);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _dpiScale = Math.Max(1f, DeviceDpi / 96f);
        LayoutTopSmartBar();
        UpdateHoveredSnapTarget(_mousePos);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Guarantee immediate keyboard focus so Esc works on first press without clicking
        NativeUiHelper.ForceActivateWindow(Handle);
        Activate();
        Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _activeTextBox == null)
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
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void LayoutTopSmartBar()
    {
        var primary = Screen.PrimaryScreen?.Bounds ?? ClientRectangle;
        int primaryLeft = primary.Left - Bounds.Left;
        int primaryTop = primary.Top - Bounds.Top;

        int barH = S(44);
        int barW = _activeBrowser != null ? S(520) : S(370);
        int x = primaryLeft + (primary.Width - barW) / 2;
        int y = primaryTop + S(24);
        _topBarRect = new Rectangle(x, y, barW, barH);

        if (_activeBrowser != null)
        {
            int btnH = S(30);
            int btnY = y + (barH - btnH) / 2;
            _topBtnBrowserTabRect = new Rectangle(x + S(10), btnY, S(116), btnH);
            _topBtnFullScrollRect = new Rectangle(_topBtnBrowserTabRect.Right + S(6), btnY, S(132), btnH);
        }
        else
        {
            _topBtnBrowserTabRect = Rectangle.Empty;
            _topBtnFullScrollRect = Rectangle.Empty;
        }
    }

    private void UpdateHoveredSnapTarget(Point mouse)
    {
        if (_selectionReady || _isSelecting || _topBarRect.Contains(mouse))
        {
            _hoveredSnapRect = Rectangle.Empty;
            _hoveredSnapLabel = string.Empty;
            return;
        }

        foreach (var target in _snapTargets)
        {
            if (target.IsBrowser && target.ContentBounds.Contains(mouse))
            {
                _hoveredSnapRect = target.ContentBounds;
                _hoveredSnapLabel = $"{target.AppLabel} — Web Content (Click to snap)";
                return;
            }
            if (target.WindowBounds.Contains(mouse))
            {
                _hoveredSnapRect = target.WindowBounds;
                _hoveredSnapLabel = $"{target.AppLabel} (Click to snap)";
                return;
            }
        }

        _hoveredSnapRect = Rectangle.Empty;
        _hoveredSnapLabel = string.Empty;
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

        // 0. Top Smart Bar quick actions (before selection is made)
        if (!_selectionReady && !_isSelecting && _activeBrowser != null && _topBarRect.Contains(e.Location))
        {
            if (_topBtnBrowserTabRect.Contains(e.Location))
            {
                SnapToRectangle(_activeBrowser.ContentBounds);
                return;
            }
            if (_topBtnFullScrollRect.Contains(e.Location))
            {
                RequestedScrollTarget = _activeBrowser;
                Close();
                return;
            }
            return;
        }

        // 1. Color popover clicks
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

        // 2. Font Size popover clicks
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

        // 3. Toolbar clicks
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

        if (_activeTextBox != null)
        {
            CommitTextAnnotation();
        }

        // 4. Initial click (either snap on release or drag to select custom area)
        if (!_selectionReady)
        {
            _isMouseDownPending = true;
            _selectStart = e.Location;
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

    private void SnapToRectangle(Rectangle rect)
    {
        Rectangle clamped = Rectangle.Intersect(rect, ClientRectangle);
        if (clamped.Width > 12 && clamped.Height > 12)
        {
            _selection = clamped;
            _selectionReady = true;
            _isSelecting = false;
            _isMouseDownPending = false;
            _hoveredSnapRect = Rectangle.Empty;
            _toolbar.LayoutForSelection(_selection, ClientSize, _dpiScale);
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _mousePos = e.Location;

        if (_isMouseDownPending && !_isSelecting)
        {
            if (Math.Abs(e.X - _selectStart.X) >= 6 || Math.Abs(e.Y - _selectStart.Y) >= 6)
            {
                _isSelecting = true;
                _hoveredSnapRect = Rectangle.Empty;
                _selection = DrawingHelpers.NormalizeRect(_selectStart, e.Location);
                Invalidate();
            }
            return;
        }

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
            TopBarHover newHover = TopBarHover.None;
            if (_activeBrowser != null)
            {
                if (_topBtnBrowserTabRect.Contains(e.Location)) newHover = TopBarHover.BrowserTab;
                else if (_topBtnFullScrollRect.Contains(e.Location)) newHover = TopBarHover.FullPageScroll;
            }
            _topBarHover = newHover;
            Cursor = newHover != TopBarHover.None ? Cursors.Hand : Cursors.Cross;

            UpdateHoveredSnapTarget(e.Location);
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
        if (_isMouseDownPending)
        {
            _isMouseDownPending = false;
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

            // Single-click without dragging -> Snap to hovered window / browser tab!
            if (_hoveredSnapRect.Width > 12 && _hoveredSnapRect.Height > 12)
            {
                SnapToRectangle(_hoveredSnapRect);
                return;
            }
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
            case ToolbarAction.ScrollCapture:
                if (_selectionReady && _selection.Width > 80 && _selection.Height > 100)
                {
                    RequestedScrollRegion = new Rectangle(Bounds.X + _selection.X, Bounds.Y + _selection.Y, _selection.Width, _selection.Height);
                    Close();
                }
                return;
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

        Rectangle activeCutout = (_selectionReady || _isSelecting) ? _selection : _hoveredSnapRect;

        using var dimBrush = new SolidBrush(Color.FromArgb(136, 10, 12, 18));
        using var region = new Region(ClientRectangle);
        if (activeCutout.Width > 0 && activeCutout.Height > 0)
        {
            region.Exclude(activeCutout);
        }
        g.FillRegion(dimBrush, region);

        if (!_selectionReady && !_isSelecting)
        {
            if (_hoveredSnapRect.Width > 0 && _hoveredSnapRect.Height > 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var snapPen = new Pen(OverlayToolbar.AccentCoral, 2.5f);
                g.DrawRectangle(snapPen, _hoveredSnapRect);
                DrawSnapBadge(g, _hoveredSnapRect, _hoveredSnapLabel);
            }
            else
            {
                DrawCrosshairGuides(g);
            }

            DrawTopSmartBar(g);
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

    private void DrawSnapBadge(Graphics g, Rectangle snapRect, string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using var font = new Font("Segoe UI", 8.4f, FontStyle.Bold);
        SizeF sz = g.MeasureString(label, font);
        int w = Math.Min(snapRect.Width - S(16), (int)Math.Ceiling(sz.Width) + S(18));
        if (w < S(60)) return;
        int h = (int)Math.Ceiling(sz.Height) + S(8);

        int x = snapRect.Left + S(10);
        int y = snapRect.Top + S(10);
        var badge = new Rectangle(x, y, w, h);

        using var path = DrawingHelpers.CreateRoundedRectPath(badge, S(7));
        using var bg = new SolidBrush(Color.FromArgb(228, 22, 22, 29));
        using var border = new Pen(Color.FromArgb(180, 255, 84, 84), 1f);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };

        g.FillPath(bg, path);
        g.DrawPath(border, path);
        g.DrawString(label, font, Brushes.White, badge, sf);
    }

    private void DrawTopSmartBar(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var shadow = new Rectangle(_topBarRect.X, _topBarRect.Y + S(4), _topBarRect.Width, _topBarRect.Height);
        using (var sp = DrawingHelpers.CreateRoundedRectPath(shadow, _topBarRect.Height / 2))
        using (var sb = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            g.FillPath(sb, sp);
        }

        using (var barPath = DrawingHelpers.CreateRoundedRectPath(_topBarRect, _topBarRect.Height / 2))
        using (var bg = new SolidBrush(Color.FromArgb(240, 22, 22, 29)))
        using (var border = new Pen(Color.FromArgb(165, 68, 68, 84), 1f))
        {
            g.FillPath(bg, barPath);
            g.DrawPath(border, barPath);
        }

        using var sfCenter = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        if (_activeBrowser != null)
        {
            using var btnFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);

            // Button 1: Browser Tab (Viewport)
            using (var p1 = DrawingHelpers.CreateRoundedRectPath(_topBtnBrowserTabRect, _topBtnBrowserTabRect.Height / 2))
            using (var b1 = new SolidBrush(_topBarHover == TopBarHover.BrowserTab ? Color.FromArgb(255, 105, 105) : OverlayToolbar.AccentCoral))
            {
                g.FillPath(b1, p1);
                g.DrawString("Browser Tab", btnFont, Brushes.White, _topBtnBrowserTabRect, sfCenter);
            }

            // Button 2: Full Page Scroll
            using (var p2 = DrawingHelpers.CreateRoundedRectPath(_topBtnFullScrollRect, _topBtnFullScrollRect.Height / 2))
            using (var b2 = new SolidBrush(_topBarHover == TopBarHover.FullPageScroll ? Color.FromArgb(50, 50, 64) : Color.FromArgb(36, 36, 48)))
            using (var pen2 = new Pen(Color.FromArgb(80, 80, 100), 1f))
            {
                g.FillPath(b2, p2);
                g.DrawPath(pen2, p2);
                g.DrawString("Full Page Scroll", btnFont, Brushes.White, _topBtnFullScrollRect, sfCenter);
            }

            int hintLeft = _topBtnFullScrollRect.Right + S(12);
            int hintW = _topBarRect.Right - hintLeft - S(12);
            using var hintFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var hintBrush = new SolidBrush(Color.FromArgb(172, 172, 192));
            g.DrawString("Click to snap  •  Drag  •  Esc", hintFont, hintBrush, new RectangleF(hintLeft, _topBarRect.Y, hintW, _topBarRect.Height), sfCenter);
        }
        else
        {
            using var hintFont = new Font("Segoe UI", 9.2f, FontStyle.Regular);
            using var hintBrush = new SolidBrush(Color.FromArgb(228, 228, 240));
            g.DrawString("Click window to snap   •   Drag to select   •   Esc", hintFont, hintBrush, _topBarRect, sfCenter);
        }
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

        int w = (int)Math.Ceiling(sz.Width) + S(16);
        int h = (int)Math.Ceiling(sz.Height) + S(8);
        int x = _selection.Left;
        int y = _selection.Top - h - S(10);
        if (y < 8) y = _selection.Top + S(10);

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
