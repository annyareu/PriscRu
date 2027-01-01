using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Drawing.Graphics;
using Prisc.Config;
using Prisc.Localization;

namespace Prisc.Drawing.Tools
{
    internal class ToolText : ToolDrawOrSelect
    {
        // Alignment fudge so the TextBox text lines up with the rendered GraphicText body (re-tuned in
        // WP15). WPF needed -2 because its TextBox kept a 2px internal inset even with Style=null;
        // Avalonia's chrome-less ControlTheme below (Padding 0, template = ScrollViewer+TextPresenter)
        // has no inset, so the correct value here is 0 — measured empirically by diffing rendered vs.
        // edit-mode frames (leftmost text ink matched exactly; Y needed no fudge in either port).
        internal const double TEXTBOX_ALIGN_X = 0;

        private GraphicText _newText;
        private bool _drewRectangle;
        private Point? _clickLeftMidpoint;
        private GraphicText _editText;
        private TextBox _txtBox;
        private string _oldText;
        private Border _draftHint;
        private WindowBase _topLevel;
        private EventHandler _deactivatedHandler;
        private bool _interiorPress;
        private int _selectionAnchor;
        internal override bool HasDelegatedPress => _interiorPress || base.HasDelegatedPress;
        internal bool IsEditingPlainText => _editText?.GetType() == typeof(GraphicText);

        private static bool IsPlainTextTool(DrawingCanvas canvas) => !canvas.IsOverlayMode && canvas.Tool == ToolType.Text;
        private static bool IsOrdinaryPlainText(DrawingCanvas canvas, GraphicText text) =>
            !canvas.IsOverlayMode && text?.GetType() == typeof(GraphicText);

        private static ControlTheme _editTextBoxTheme;

        public ToolText(Func<Cursor> cursorFn = null, SnapMode snapMode = SnapMode.None) : base(cursorFn ?? (() => CursorResources.Text), snapMode)
        { }

        /// <summary>The graphic a press creates.</summary>
        protected virtual GraphicText CreateGraphic(DrawingCanvas canvas, Point pt)
            => new GraphicText(canvas, pt) { Body = String.Empty };

        /// <summary>Places the new graphic at the pointer while the press drags it around.</summary>
        protected virtual void PlaceGraphic(GraphicText graphic, Point pt)
        {
            graphic.Left = pt.X;
            graphic.Top = pt.Y;
            graphic.Normalize();
        }

        // Text/note share the geometric tools' delegation machinery, but are their own family:
        // placing text ON a screenshot/shape remains a normal creation gesture. Count and the
        // overlay preserve their existing behavior.
        protected override bool CanDelegate(DrawingCanvas canvas) => IsPlainTextTool(canvas) ||
            base.CanDelegate(canvas) && canvas.Tool is ToolType.Text or ToolType.StickyNote;

        protected override bool CanDelegateGraphic(DrawingCanvas canvas, GraphicBase graphic) =>
            canvas.RepeatsDrawingTool || graphic.GetType() == typeof(GraphicText);

        // The circular tracker hit areas may extend over the first or last glyph at high DPI.
        // In the text tool the actual text interior wins; the visible edge/corner still has
        // its normal directional tracker cursor and gesture. Pointer mode is unchanged.
        protected override int RefineExistingHandle(DrawingCanvas canvas, GraphicBase graphic, Point point, int handle)
        {
            if (IsPlainTextTool(canvas) && graphic.GetType() == typeof(GraphicText) && handle > 0)
            {
                var text = (GraphicText)graphic;
                var p = text.UnapplyRotation(point);
                if (p.X > text.Left + text.Padding && p.X < text.Right - text.Padding &&
                    p.Y > text.Top + text.Padding && p.Y < text.Bottom - text.Padding)
                    return 0;
            }
            return handle;
        }

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            // Text-tool interior is editing from the *first press*, rather than moving the
            // object until a second click. Ctrl/Shift retains the established pointer selection
            // and movement gesture. Once focused, the actual TextBox owns subsequent presses.
            if (IsPlainTextTool(canvas) && s.LeftPressed && clickCount == 1 && s.Modifiers == KeyModifiers.None &&
                ExistingAt(canvas, s.Position, out var handle) is GraphicText text &&
                text.GetType() == typeof(GraphicText) && handle == 0)
            {
                base.AbortOperation(canvas);
                canvas.UnselectAllExcept(text);
                text.IsSelected = true;
                CreateTextBox(text, canvas, initialCaretPoint: s.Position);
                if (_txtBox == null)
                    return;
                _selectionAnchor = _txtBox.CaretIndex;
                _interiorPress = true;
                canvas.CaptureMouse(s.Pointer);
                return;
            }
            base.OnMouseDown(canvas, s, clickCount);
        }

        protected override void RefreshHover(DrawingCanvas canvas, Point point)
        {
            if (IsPlainTextTool(canvas) && ExistingAt(canvas, point, out var handle) is GraphicText text &&
                text.GetType() == typeof(GraphicText) && handle == 0)
            {
                canvas.SetHoveredGraphic(text);
                SetCursor(canvas);
                return;
            }
            base.RefreshHover(canvas, point);
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            if (_interiorPress)
            {
                if (s.LeftPressed)
                    SelectToPoint(canvas, s.Position, _selectionAnchor);
                return;
            }
            if (IsPlainTextTool(canvas) && !canvas.IsTextEditing && !canvas.IsMouseCaptured &&
                !s.LeftPressed && !s.RightPressed && !s.MiddlePressed &&
                (s.Modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0 &&
                ExistingAt(canvas, s.Position, out var handle) is GraphicText text &&
                text.GetType() == typeof(GraphicText) && handle == 0)
            {
                canvas.ToolPointer.SetHitCursor(canvas, text, handle);
                return;
            }
            base.OnMouseMove(canvas, s);
        }

        // The first press originated on canvas artwork before the TextBox existed. Use the
        // *same shaped layout* as its native mouse handler, translated through zoom/rotation,
        // while the canvas owns this one press. No guessed character widths or synthetic click.
        private void SelectToPoint(DrawingCanvas canvas, Point point, int? anchor = null)
        {
            if (_txtBox == null)
                return;
            canvas.UpdateLayout();
            var presenter = _txtBox.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
            if (presenter == null || canvas.TranslatePoint(point, presenter) is not Point local)
                return;
            presenter.MoveCaretToPoint(local);
            int index = Math.Clamp(presenter.CaretIndex, 0, (_txtBox.Text ?? "").Length);
            _txtBox.CaretIndex = index;
            _txtBox.SelectionStart = anchor ?? index;
            _txtBox.SelectionEnd = index;
            // Preserve the actual visual caret affinity at a soft-wrap/bidi boundary;
            // the same UTF-16 position may be shown on either side of that boundary.
            presenter.MoveCaretToPoint(local);
        }

        protected override bool AcceptsGraphic(GraphicBase graphic) =>
            graphic is GraphicText and not GraphicCount;

        internal override bool EditsExistingStyle(GraphicBase graphic)
            => !graphic.Locked && !graphic.Hidden && AcceptsGraphic(graphic);

        protected override bool TryActivateExisting(DrawingCanvas canvas, GraphicBase graphic)
        {
            if (graphic is not GraphicText text)
                return false;
            canvas.UnselectAllExcept(text);
            text.IsSelected = true;
            // Open in THIS persistent instance; generic activation always uses ToolText even
            // for a note, which would leave the note tool unaware of the editor it must finish.
            CreateTextBox(text, canvas);
            return true;
        }

        protected override void OnMouseDownImpl(DrawingCanvas canvas, Point pt)
        {
            _drewRectangle = false;
            // A blank-space creation leaves the prior selection. Rebind before reading
            // settings, since the selection notification can be deferred to a render frame.
            if (canvas.SubjectType == "Selection" && canvas.KeepDrawingToolSelected && !canvas.IsOverlayMode)
                canvas.ResyncToolSettings();
            _newText = CreateGraphic(canvas, pt);
            _newText.IsSelected = true;
            canvas.GraphicsList.Add(_newText);
            OnMouseMoveImpl(canvas, pt);
        }

        protected override void OnMouseMoveImpl(DrawingCanvas canvas, Point pt)
        {
            if (_newText?.GetType() == typeof(GraphicText))
                PlacePlainDraft(canvas, pt);
            else if (_newText != null)
                PlaceGraphic(_newText, pt);
        }

        // A click places the starter by the midpoint of its left edge. Once the pointer passes the same small
        // drag threshold used by the eraser, the two corners define a wrapping rectangle.
        private void PlacePlainDraft(DrawingCanvas canvas, Point pt)
        {
            var delta = pt - LastMouseDownPt;
            var scale = canvas.CanvasUiElementScale;
            if (!_drewRectangle && Math.Sqrt(Math.Pow(delta.X / scale.DpiScaleX, 2)
                + Math.Pow(delta.Y / scale.DpiScaleY, 2)) > 3)
                _drewRectangle = true;

            if (!_drewRectangle)
            {
                AnchorLeftMidpoint(_newText, LastMouseDownPt);
                return;
            }

            // The chosen rectangle is axis aligned regardless of AutoFill's random click tilt.
            // Normalize from either direction. Honor the existing 24-unit body width floor;
            // a large type size also needs at least one em to allow a narrow vertical block.
            _newText.Angle = 0;
            _newText.WrapWidth = Math.Max(Math.Max(24, _newText.FontSize),
                Math.Abs(delta.X) - _newText.Padding * 2);
            _newText.MinimumBodyHeight = Math.Max(1, Math.Abs(delta.Y) - _newText.Padding * 2);
            _newText.Normalize();
            // The original pressed corner remains fixed even for a clamped, very narrow/short
            // rectangle dragged left or up: grow towards the pointer, not behind its anchor.
            var width = _newText.Right - _newText.Left;
            var height = _newText.Bottom - _newText.Top;
            var left = LastMouseDownPt.X - (delta.X < 0 ? width : 0);
            var top = LastMouseDownPt.Y - (delta.Y < 0 ? height : 0);
            _newText.Move(left - _newText.Left, top - _newText.Top);
        }

        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            if (_interiorPress)
            {
                SelectToPoint(canvas, s.Position, _selectionAnchor);
                _interiorPress = false;
                canvas.ReleaseMouseCapture();
                return;
            }
            // In repeat mode the inherited mouse-move handler interprets a released button as
            // hover, so explicitly apply the final corner even when no final move event arrived.
            if (_newText?.GetType() == typeof(GraphicText) && canvas.IsMouseCaptured)
                PlacePlainDraft(canvas, s.Position);
            base.OnMouseUp(canvas, s);
        }

        protected override void OnMouseUpImpl(DrawingCanvas canvas)
        {
            if (_newText != null)
            {
                var graphic = _newText;
                _newText = null;
                Point? leftMidpoint = graphic.GetType() == typeof(GraphicText) && !_drewRectangle
                    ? LastMouseDownPt : null;
                CreateTextBox(graphic, canvas, true, leftMidpoint);
            }
        }

        private static void AnchorLeftMidpoint(GraphicText text, Point anchor)
        {
            // The local edge follows any existing AutoFill tilt. Both the unrotated plain
            // object and the tilted object keep the actual world position under the click.
            var midpoint = text.ApplyRotation(new Point(text.Left, (text.Top + text.Bottom) / 2));
            text.Move(anchor.X - midpoint.X, anchor.Y - midpoint.Y);
        }

        public void CreateTextBox(GraphicText graphicsText, DrawingCanvas drawingCanvas, bool newGraphic = false,
            Point? clickLeftMidpoint = null, Point? initialCaretPoint = null)
        {
            if (_txtBox != null || _editText != null)
                AbortOperation(drawingCanvas);

            _clickLeftMidpoint = clickLeftMidpoint;
            if (IsOrdinaryPlainText(drawingCanvas, graphicsText))
            {
                drawingCanvas.UnselectAllExcept(graphicsText);
                graphicsText.IsSelected = true;
            }
            graphicsText.Editing = true;
            _editText = graphicsText;

            _txtBox = new TextBox();
            // decision #40: WPF "Style = null" → minimal local ControlTheme (transparent chrome, Padding 0)
            _txtBox.Theme = GetEditTextBoxTheme();
            _txtBox.FontFamily = FontUtil.CreateSafe(graphicsText.FontName);
            _txtBox.FontSize = graphicsText.FontSize;
            _txtBox.FontStretch = graphicsText.FontStretch;
            _txtBox.FontStyle = graphicsText.FontStyle;
            _txtBox.FontWeight = graphicsText.FontWeight;
            _txtBox.Width = Double.NaN;
            _txtBox.Height = Double.NaN;
            _txtBox.Background = Brushes.Transparent;
            _txtBox.Text = graphicsText.Body;
            _txtBox.BorderThickness = new Thickness(0, 0, 0, 0);
            _txtBox.BorderBrush = Brushes.Transparent;
            _txtBox.Tag = graphicsText;
            _txtBox.AcceptsReturn = true;

            // type in the color the committed text will be drawn in (it contrasts with the fill)
            var textBrush = new SolidColorBrush(graphicsText.TextColor);
            _txtBox.Foreground = textBrush;
            _txtBox.CaretBrush = textBrush;

            _oldText = newGraphic ? "" : graphicsText.Body;

            drawingCanvas.Children.Add(_txtBox);
            drawingCanvas.SetTextEditing(true);

            if (graphicsText is GraphicCount count)
            {
                // a step badge centers its number and re-centers itself as it grows, so the editor
                // spans the badge, centers its text, and follows the badge on every keystroke
                _txtBox.TextAlignment = TextAlignment.Center;
                PlaceOverBadge(count);
            }
            else if (graphicsText is GraphicStickyNote note)
            {
                // a sticky note centers and wraps its text, refits the font size and grows as it
                // fills up, so the editor does the same and follows the note on every keystroke
                _txtBox.TextAlignment = TextAlignment.Center;
                _txtBox.TextWrapping = TextWrapping.Wrap;
                _txtBox.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
                PlaceOverNote(note);
            }
            else
            {
                // The starter frame is a view-only minimum. Only an explicit width stored
                // in the annotation (e.g. from a side handle) enables soft wrapping.
                _txtBox.TextWrapping = TextWrapping.NoWrap;
                if (graphicsText.WrapWidth > 0) {
                    _txtBox.Width = graphicsText.WrapWidth;
                    _txtBox.TextWrapping = TextWrapping.Wrap;
                }
                _txtBox.BorderBrush = new SolidColorBrush(drawingCanvas.HandleColor);
                // A free-width draft in the ordinary editor displays a real caret/glyphs,
                // not an oversized border. Explicitly drawn wrapping boxes and overlay keep
                // their existing visible text-field outline.
                _txtBox.BorderThickness = IsOrdinaryPlainText(drawingCanvas, graphicsText) && graphicsText.WrapWidth <= 0
                    ? new Thickness(0) : new Thickness(1);
                _txtBox.Cursor = CursorResources.Text;
                _txtBox.AcceptsTab = true;

                UpdatePlainTextFrame(graphicsText, drawingCanvas, true);
                // The presenter binding may update just after TextChanged was delivered.
                // Reconcile against the arranged size, not merely a possibly stale Measure.
                _txtBox.SizeChanged += (sender, e) =>
                {
                    if (!ReferenceEquals(sender, _txtBox))
                        return;
                    AnchorLiveField(e.NewSize);
                    if (_draftHint is { IsVisible: true })
                        PositionDraftHint(graphicsText, e.NewSize);
                };
            }

            var editBox = _txtBox;
            if (initialCaretPoint is Point initialPoint)
            {
                // This press must place the caret before any subsequent drag or key input.
                drawingCanvas.UpdateLayout();
                editBox.Focus();
                SelectToPoint(drawingCanvas, initialPoint);
            }
            else
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(_txtBox, editBox))
                        return; // a stale posted focus must never select text in the next draft
                    editBox.Focus();
                    editBox.SelectAll(); // retain F2/keyboard and existing double-click behavior
                });

            // decision #39: WPF LostFocus + LostKeyboardFocus → LostFocus once + TopLevel.Deactivated
            _txtBox.LostFocus += (_, _) => FinishEdit(drawingCanvas, newGraphic);
            _topLevel = TopLevel.GetTopLevel(drawingCanvas) as WindowBase;
            if (_topLevel != null)
            {
                _deactivatedHandler = (_, _) => FinishEdit(drawingCanvas, newGraphic);
                _topLevel.Deactivated += _deactivatedHandler;
            }

            // decision #38: WPF PreviewKeyDown → tunnel KeyDown handler
            _txtBox.AddHandler(InputElement.KeyDownEvent, (sender, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    // An open draft consumes the first Escape; selecting Pointer is a
                    // separate idle Escape, handled by the enclosing editor.
                    AbortOperation(drawingCanvas);
                }

                // Enter without modifiers - Shift+Enter should be available for new-lines.
                else if (e.Key == Key.Return && e.KeyModifiers == KeyModifiers.None)
                {
                    e.Handled = true;
                    FinishEdit(drawingCanvas, newGraphic);
                }
            }, RoutingStrategies.Tunnel);

            _txtBox.TextChanged += (sender, e) =>
            {
                if (!ReferenceEquals(sender, _txtBox))
                    return; // a queued change from a cancelled editor must not overwrite the rollback
                graphicsText.Body = _txtBox.Text ?? "";
                if (_draftHint != null)
                    _draftHint.IsVisible = String.IsNullOrEmpty(_txtBox.Text);
                if (graphicsText is GraphicCount badge)
                    PlaceOverBadge(badge);
                else if (graphicsText is GraphicStickyNote stickyNote)
                    PlaceOverNote(stickyNote);
                else
                {
                    UpdatePlainTextFrame(graphicsText, drawingCanvas);
                }
            };

            // Notes:
            // TextBox context menu is set to null
            // The reason I did this is the following:
            // I must hide textbox when user clicks anywhere
            // outside of textbox, outside of this program window,
            // or any other window pops up and steals focus.
            // The only function which works for all these cases for 100%
            // is the lost-focus handling. However, focus loss
            // is raised also when textbox context menu is shown, and this
            // breaks all logic. To keep things consistent, I don't allow
            // showing context menu.
            _txtBox.ContextFlyout = null;
            _txtBox.ContextMenu = null;
        }

        private void UpdatePlainTextFrame(GraphicText text, DrawingCanvas canvas, bool opening = false)
        {
            ApplyLineSpacing(text);
            if (_clickLeftMidpoint.HasValue)
            {
                // In the click-only mode the live border and the final object's left edge
                // coincide. Keep the existing object padding inside that border, so the
                // first glyph stays at the same x when Enter commits it. The outline is a
                // sibling in the template and consumes no layout space.
                var padding = _txtBox.Padding;
                _txtBox.Padding = new Thickness(text.Padding, padding.Top, text.Padding, padding.Bottom);
            }
            bool empty = String.IsNullOrEmpty(text.Body);
            if (text.WrapWidth > 0)
            {
                // A mouse-drawn rectangle uses a durable floor, not a ceiling; keep the
                // manually chosen width and allow the presenter to grow down as needed.
                if (text.MinimumBodyHeight > 0 || text.LineHeightFactor <= 0)
                    _txtBox.MinHeight = Math.Max(text.MinimumBodyHeight,
                        text.LineHeightFactor > 0 ? _txtBox.MinHeight : 0);
                // An intentional wrapping frame retains its original hint-placement
                // setting, unlike the free-width caret-only ordinary input.
                if (empty && (opening || text.MinimumBodyHeight > 0))
                {
                    RemoveDraftHint(canvas);
                    ShowDraftHint(text, canvas);
                }
            }
            else
            {
                // The spacious starter frame exists only for blank auto-width text.
                // Natural presenter dimensions take over as soon as the user types.
                if (IsOrdinaryPlainText(canvas, text))
                {
                    // The insertion caret remains visible and focused with one-line natural
                    // height even after all characters are removed. A small minimum width is
                    // only enough for the native presenter/caret; not a text layout width.
                    _txtBox.MinWidth = empty ? Math.Max(1, text.FontSize / 2) : 0;
                    if (text.LineHeightFactor <= 0 || empty)
                        _txtBox.MinHeight = 0;
                    RemoveDraftHint(canvas);
                }
                else
                {
                    _txtBox.MinWidth = empty ? text.FontSize * 9 : 0;
                    if (text.LineHeightFactor <= 0)
                        _txtBox.MinHeight = 0;
                    if (empty)
                    {
                        _txtBox.MinHeight = Math.Max(_txtBox.MinHeight, text.FontSize * 2.3);
                        RemoveDraftHint(canvas);
                        ShowDraftHint(text, canvas);
                    }
                }
            }

            if (_clickLeftMidpoint is Point anchor)
                AnchorLeftMidpoint(text, anchor);
            PlaceOverPlainText(text);
            if (_draftHint is { IsVisible: true })
                PositionDraftHint(text, _txtBox.DesiredSize);
        }

        // A non-interactive canvas child, not a popup: a focus-taking popup commits the edit.
        // This is never part of GraphicText.Body or the exported drawing.
        private void ShowDraftHint(GraphicText text, DrawingCanvas canvas)
        {
            var placement = SettingsRoot.Current?.Editor.TextDraftHintPlacement ?? TextDraftHintPlacement.Above;
            if (placement == TextDraftHintPlacement.Off)
                return;
            var hintText = new TextBlock {
                Text = Loc.T("TextDraft_Hint"),
                FontSize = Math.Clamp(text.FontSize * 0.65, 10, 15),
                Foreground = Brushes.Black,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false,
            };
            _draftHint = new Border {
                Name = "TextDraftHint",
                Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 2),
                Child = hintText,
                IsHitTestVisible = false,
                Focusable = false,
            };
            // The localized hint has exactly three explicit lines, so measure it naturally
            // rather than wrapping a narrow hard-coded width into more lines. Only Inside mode
            // needs the draft itself to grow to hold the hint; Above and Off keep the compact size.
            canvas.Children.Add(_draftHint); // measure with the same inherited font as the visible hint
            var unconstrained = new Size(Double.PositiveInfinity, Double.PositiveInfinity);
            _draftHint.Measure(unconstrained);
            if (placement == TextDraftHintPlacement.Inside)
            {
                if (double.IsNaN(_txtBox.Width))
                    _txtBox.MinWidth = Math.Max(_txtBox.MinWidth, _draftHint.DesiredSize.Width);
                // An explicitly drawn narrow rectangle must not be enlarged just to fit
                // instructions. Position an out-of-room Inside hint above it instead.
                if (text.MinimumBodyHeight <= 0)
                    _txtBox.MinHeight = Math.Max(_txtBox.MinHeight,
                        text.FontSize * 1.15 + _draftHint.DesiredSize.Height);
            }
        }

        private void PositionDraftHint(GraphicText text, Size size)
        {
            var placement = SettingsRoot.Current?.Editor.TextDraftHintPlacement ?? TextDraftHintPlacement.Above;
            var transform = _txtBox.RenderTransform.Value;
            var center = transform.Transform(new Point(size.Width / 2, size.Height / 2));
            var topCenter = transform.Transform(new Point(size.Width / 2, 0));
            var inside = placement == TextDraftHintPlacement.Inside &&
                (text.MinimumBodyHeight <= 0 || (_draftHint.DesiredSize.Width <= size.Width &&
                 text.FontSize * 1.15 + _draftHint.DesiredSize.Height <= size.Height));
            Canvas.SetLeft(_draftHint, Canvas.GetLeft(_txtBox) + center.X - _draftHint.DesiredSize.Width / 2);
            Canvas.SetTop(_draftHint, Canvas.GetTop(_txtBox) + topCenter.Y +
                (inside ? text.FontSize * 1.15 : -_draftHint.DesiredSize.Height - 3));
        }

        private void RemoveDraftHint(DrawingCanvas canvas)
        {
            if (_draftHint == null)
                return;
            canvas.Children.Remove(_draftHint);
            _draftHint = null;
        }

        private void PlaceOverPlainText(GraphicText text)
        {
            var transform = new TransformGroup();
            transform.Children.Add(new TranslateTransform(text.Padding + TEXTBOX_ALIGN_X, text.Padding));
            transform.Children.Add(new RotateTransform(text.Angle, (text.Right - text.Left) / 2,
                (text.Bottom - text.Top) / 2));
            _txtBox.RenderTransform = transform;
            // decision #15: Avalonia defaults to center; rotate this body around its original top-left
            _txtBox.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
            Canvas.SetLeft(_txtBox, text.Left);
            Canvas.SetTop(_txtBox, text.Top);
            _txtBox.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            AnchorLiveField(_txtBox.DesiredSize);
        }

        private void AnchorLiveField(Size size)
        {
            if (_clickLeftMidpoint is Point anchor)
            {
                // The empty starter and the text's natural box need not have the same size.
                // Keep the live border's actual left-edge midpoint fixed across the empty,
                // typing, multiline and clear states (even if AutoFill rotates the draft).
                var mid = _txtBox.RenderTransform.Value.Transform(new Point(0, size.Height / 2));
                Canvas.SetLeft(_txtBox, anchor.X - mid.X);
                Canvas.SetTop(_txtBox, anchor.Y - mid.Y);
            }
        }

        private void ApplyLineSpacing(GraphicText text)
        {
            // New drafts and legacy text keep their unchanged template defaults. Multiline text
            // with a manual advance uses the same TextLayout line height as the exported graphic.
            if (text.LineHeightFactor <= 0)
                return;
            var spacing = text.EffectiveSpacing;
            _txtBox.LineHeight = spacing.LineHeight > 0 ? spacing.LineHeight : double.NaN;
            _txtBox.Padding = new Thickness(0, spacing.TopExtra, 0, spacing.BottomExtra);
            _txtBox.MinHeight = spacing.BodyHeight;
        }

        private void PlaceOverBadge(GraphicCount count)
        {
            var bounds = count.BadgeRect;
            _txtBox.Width = bounds.Width;
            Canvas.SetLeft(_txtBox, bounds.Left);
            Canvas.SetTop(_txtBox, count.TextRect.Top);
        }

        private void PlaceOverNote(GraphicStickyNote note)
        {
            var bounds = note.TextRect;
            _txtBox.FontSize = note.FittedFontSize;
            _txtBox.Width = bounds.Width;
            Canvas.SetLeft(_txtBox, bounds.Left);
            Canvas.SetTop(_txtBox, bounds.Top);

            // rotate with the note, around its center (the editor's origin is its top-left)
            var center = note.CenterOfRotation;
            _txtBox.RenderTransform = new RotateTransform(note.Angle, center.X - bounds.Left, center.Y - bounds.Top);
        }

        internal bool TryAbortTextEdit(DrawingCanvas canvas)
        {
            if (_editText == null || _txtBox == null)
                return false;
            AbortOperation(canvas);
            return true;
        }

        private void EndInteriorPress(DrawingCanvas canvas)
        {
            if (!_interiorPress)
                return;
            _interiorPress = false;
            // Escape, focus loss and window deactivation may end editing before the
            // physical release. Retire that captured press without dispatching it as a
            // new canvas gesture or re-entering cancellation from capture loss.
            canvas.EndPendingPointerTransformDrag();
        }

        public override void AbortOperation(DrawingCanvas canvas)
        {
            base.AbortOperation(canvas);
            EndInteriorPress(canvas);
            _clickLeftMidpoint = null;
            _drewRectangle = false;
            if (_newText != null)
            {
                canvas.GraphicsList.Remove(_newText);
                _newText = null;
            }

            if (_editText != null)
            {
                if (String.IsNullOrEmpty(_oldText))
                {
                    // if this textbox is brand new, remove it
                    canvas.GraphicsList.Remove(_editText);
                }
                else
                {
                    // otherwise, revert it to it's previous text
                    _editText.Body = _oldText;
                    _editText.Editing = false;
                    // a repeat drawing leaves nothing selected, unless edited using the pointer
                    _editText.IsSelected = !canvas.RepeatsDrawingTool || canvas.Tool == ToolType.Pointer;
                }

                _editText = null;
            }

            if (_txtBox != null)
            {
                // null the field before removal so re-entrant LostFocus (fired by removing the focused
                // control) cannot run FinishEdit/AbortOperation against a half-torn-down state.
                var txtBox = _txtBox;
                _txtBox = null;
                DetachDeactivated();
                RemoveDraftHint(canvas);
                canvas.Children.Remove(txtBox);
                canvas.SetTextEditing(false);
            }

            // This enables back all ApplicationCommands,
            // which are disabled while textbox is active.
            canvas.Focus();
        }

        /// <summary>Finalize this instance's open text box before a tool switch or a rapid
        /// subsequent press. An empty draft follows the normal abort path.</summary>
        public override void CommitPending(DrawingCanvas canvas)
        {
            base.CommitPending(canvas);
            if (_txtBox != null && _editText != null)
                FinishEdit(canvas, false);
        }

        private void FinishEdit(DrawingCanvas drawingCanvas, bool newGraphic)
        {
            if (_txtBox == null || _editText == null)
            {
                AbortOperation(drawingCanvas);
                return;
            }
            EndInteriorPress(drawingCanvas);
            bool ordinaryText = IsOrdinaryPlainText(drawingCanvas, _editText);
            bool deleteEmpty = ordinaryText && String.IsNullOrWhiteSpace(_txtBox.Text) &&
                !String.IsNullOrEmpty(_oldText);
            if (String.IsNullOrWhiteSpace(_txtBox.Text) && !deleteEmpty)
            {
                AbortOperation(drawingCanvas);
                return;
            }

            var newText = _editText.GetType() == typeof(GraphicText) ? _txtBox.Text : _txtBox.Text.Trim();
            _editText.Body = newText;
            if (_clickLeftMidpoint is Point anchor)
            {
                _editText.Editing = false;
                _editText.Normalize();
                AnchorLeftMidpoint(_editText, anchor);
            }

            _editText.Editing = false;
            if (deleteEmpty)
                drawingCanvas.GraphicsList.Remove(_editText);
            else
                // A finished ordinary text regains its frame. Notes, counts and overlay
                // retain the previous repeat-mode selection policy.
                _editText.IsSelected = ordinaryText || !drawingCanvas.RepeatsDrawingTool || drawingCanvas.Tool == ToolType.Pointer;
            if (deleteEmpty || newText != _oldText)
                drawingCanvas.AddCommandToHistory(false);

            // null the fields before removal so re-entrant LostFocus is a no-op (see AbortOperation)
            var txtBox = _txtBox;
            _txtBox = null;
            _editText = null;
            _clickLeftMidpoint = null;
            _drewRectangle = false;
            DetachDeactivated();
            RemoveDraftHint(drawingCanvas);
            drawingCanvas.Children.Remove(txtBox);
            drawingCanvas.SetTextEditing(false);

            // This enables back all ApplicationCommands,
            // which are disabled while textbox is active.
            drawingCanvas.Focus();
        }

        private void DetachDeactivated()
        {
            if (_topLevel != null && _deactivatedHandler != null)
                _topLevel.Deactivated -= _deactivatedHandler;
            _topLevel = null;
            _deactivatedHandler = null;
        }

        private static ControlTheme GetEditTextBoxTheme()
        {
            if (_editTextBoxTheme != null)
                return _editTextBoxTheme;

            // Minimal TextBox theme: transparent chrome in every state, Padding 0, black text/caret.
            // The template is just a ScrollViewer + TextPresenter (the required template parts), so none of
            // the Fluent pseudo-class backgrounds/borders ever appear.
            var theme = new ControlTheme(typeof(TextBox));
            theme.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent));
            theme.Setters.Add(new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent));
            theme.Setters.Add(new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)));
            theme.Setters.Add(new Setter(TemplatedControl.PaddingProperty, new Thickness(0)));
            theme.Setters.Add(new Setter(TemplatedControl.ForegroundProperty, Brushes.Black));
            theme.Setters.Add(new Setter(Layoutable.MinWidthProperty, 0d));
            theme.Setters.Add(new Setter(Layoutable.MinHeightProperty, 0d));
            // bound through to the template's ScrollViewer: TextBox coerces it to Disabled while
            // wrapping (a sticky note's editor), which hands the text the editor's width to wrap at —
            // a fixed Hidden would keep measuring it unbounded, all on one line
            theme.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden));
            theme.Setters.Add(new Setter(TextBox.CaretBrushProperty, Brushes.Black));
            theme.Setters.Add(new Setter(TextBox.SelectionBrushProperty, new SolidColorBrush(Color.FromArgb(0x80, 0x33, 0x99, 0xFF))));
            theme.Setters.Add(new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<TextBox>((tb, ns) =>
            {
                var presenter = new TextPresenter
                {
                    Name = "PART_TextPresenter",
                    [!TextPresenter.TextProperty] = new TemplateBinding(TextBox.TextProperty) { Mode = BindingMode.TwoWay },
                    [!TextPresenter.CaretIndexProperty] = new TemplateBinding(TextBox.CaretIndexProperty),
                    [!TextPresenter.SelectionStartProperty] = new TemplateBinding(TextBox.SelectionStartProperty),
                    [!TextPresenter.SelectionEndProperty] = new TemplateBinding(TextBox.SelectionEndProperty),
                    [!TextPresenter.TextAlignmentProperty] = new TemplateBinding(TextBox.TextAlignmentProperty),
                    [!TextPresenter.TextWrappingProperty] = new TemplateBinding(TextBox.TextWrappingProperty),
                    [!TextPresenter.LineHeightProperty] = new TemplateBinding(TextBox.LineHeightProperty),
                    [!TextPresenter.SelectionBrushProperty] = new TemplateBinding(TextBox.SelectionBrushProperty),
                    [!TextPresenter.SelectionForegroundBrushProperty] = new TemplateBinding(TextBox.SelectionForegroundBrushProperty),
                    [!TextPresenter.CaretBrushProperty] = new TemplateBinding(TextBox.CaretBrushProperty),
                    [!Layoutable.MarginProperty] = new TemplateBinding(TemplatedControl.PaddingProperty),
                };
                presenter.RegisterInNameScope(ns);

                var scrollViewer = new ScrollViewer
                {
                    Name = "PART_ScrollViewer",
                    [!ScrollViewer.HorizontalScrollBarVisibilityProperty] = new TemplateBinding(ScrollViewer.HorizontalScrollBarVisibilityProperty),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    Content = presenter,
                };
                scrollViewer.RegisterInNameScope(ns);

                // The outline is a visual sibling, not padding/chrome: it never shifts the glyphs.
                var outline = new Border {
                    IsHitTestVisible = false,
                    [!Border.BorderThicknessProperty] = new TemplateBinding(TemplatedControl.BorderThicknessProperty),
                    [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
                };
                return new Grid { Children = { scrollViewer, outline } };
            })));

            _editTextBoxTheme = theme;
            return theme;
        }
    }
}
