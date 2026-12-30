using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Prisc.Drawing.Rendering;
using Prisc.Localization;

namespace Prisc.Drawing.Graphics
{
    /// <summary>
    /// Free-form text: the body drawn in <see cref="Foreground"/> on an optional background fill,
    /// the object color — transparent by default. (Sticky notes are <see cref="GraphicStickyNote"/>.)
    ///
    /// The object color is the fill, not the text color, because that is what it has always been:
    /// text was once a note card filled with it, with black text. Documents saved then have no
    /// foreground field and load with its black default, so they render exactly as they did.
    /// </summary>
    [GraphicDesc("Text", Skills = Skill.Color | Skill.Fill | Skill.Font | Skill.Angle)]
    public class GraphicText : GraphicRectangle
    {
        /// <summary>Inset of the body from the bounds of text with a visible fill.</summary>
        public const int TextPadding = 15;

        /// <summary>Inset of the body from the bounds of text with no fill: just enough that the
        /// selection border does not touch the glyphs.</summary>
        public const int PlainTextPadding = 4;

        /// <summary>The text color.</summary>
        public Color Foreground
        {
            get => _foreground;
            set => Set(ref _foreground, value);
        }

        /// <summary>The background fill; fully transparent for none.</summary>
        public override Color ObjectColor
        {
            get => base.ObjectColor;
            set
            {
                // a visible fill gets the roomier padding, so showing or hiding it resizes the box
                // (not during construction: the base sets the color before there is a body)
                var hadFill = HasFill;
                base.ObjectColor = value;
                if (_body != null && HasFill != hadFill)
                    Normalize();
            }
        }

        internal bool HasFill => ObjectColor.A > 0;

        /// <summary>Text casts a drop shadow only from a visible fill: a shadow under bare
        /// letters on the page just looks smudged.</summary>
        public override bool DropShadowEffect
        {
            get => base.DropShadowEffect && HasShadowSurface;
            set => base.DropShadowEffect = value;
        }

        /// <summary>Whether there is something besides bare letters to cast the drop shadow.</summary>
        internal virtual bool HasShadowSurface => HasFill;

        internal override string ColorPropertyName => nameof(Foreground);

        public bool Editing
        {
            get => _editing;
            set => Set(ref _editing, value);
        }

        public string Body
        {
            get => _body;
            set => SetAndNormalize(ref _body, value);
        }

        public string FontName
        {
            get => _fontName;
            set => SetAndNormalize(ref _fontName, value);
        }

        public double FontSize
        {
            get => _fontSize;
            set => SetAndNormalize(ref _fontSize, value);
        }

        public FontStyle FontStyle
        {
            get => _fontStyle;
            set => SetAndNormalize(ref _fontStyle, value);
        }

        public FontWeight FontWeight
        {
            get => _fontWeight;
            set => SetAndNormalize(ref _fontWeight, value);
        }

        public FontStretch FontStretch
        {
            get => _fontStretch;
            set => SetAndNormalize(ref _fontStretch, value);
        }

        /// <summary>
        /// Explicit width of the body, excluding the fill padding, in canvas units.
        /// Zero retains the old auto-sized behavior, including for previously saved graphics.
        /// </summary>
        public double WrapWidth
        {
            get => _wrapWidth;
            set
            {
                if (double.IsFinite(value))
                    SetAndNormalize(ref _wrapWidth, value <= 0 ? 0 : Math.Max(24, value));
            }
        }

        /// <summary>The minimum body height of a box drawn explicitly with the mouse.
        /// Zero retains the automatic height of earlier annotations. Overflow grows the
        /// box instead of clipping the text or altering the type size.</summary>
        internal double MinimumBodyHeight
        {
            get => _minimumBodyHeight;
            set
            {
                if (double.IsFinite(value))
                    SetAndNormalize(ref _minimumBodyHeight, Math.Max(0, value));
            }
        }

        /// <summary>
        /// Requested line advance in font-size units (0 = the original automatic font metrics).
        /// Expressing this as an em ratio keeps corner transforms proportional. The effective
        /// height is always clamped against the current shaped text, including fallback fonts.
        /// </summary>
        public double LineHeightFactor
        {
            get => _lineHeightFactor;
            private set => SetAndNormalize(ref _lineHeightFactor, value);
        }

        private double _lineHeightFactor; // old documents retain their original automatic layout
        [Transient] private LineSpacingProfile _spacingProfile;
        [Transient] private object _spacingProfileKey;
        [Transient] private double _effectiveSpacingFactor;
        [Transient] private TextSpacingMetrics _effectiveSpacing;

        private double _wrapWidth; // persisted by GraphicsSerializer; absent from old JSON -> 0
        private double _minimumBodyHeight; // explicit mouse-drawn text box; absent from old JSON -> automatic
        private double _paddingScale = 1; // corner scaling also scales the inset; old JSON -> 1
        private string _body;
        private string _fontName = "Segoe UI";
        private double _fontSize = 12;
        private FontStyle _fontStyle = FontStyle.Normal;
        private FontWeight _fontWeight = FontWeight.Normal;
        private FontStretch _fontStretch = FontStretch.Normal;
        [Transient] private bool _editing; // not persisted by GraphicsSerializer
        private Color _foreground = Colors.Black; // absent from documents saved before it existed

        private static Random _rnd = new Random();

        // auto-fill cycles new text through note-card pastels
        private static Color[] _autoFills = new Color[]
        {
            Color.FromRgb(255, 255, 203), Color.FromRgb(229, 203, 228), Color.FromRgb(203, 228, 222),
        };

        private static int _nextAutoFill = 0;

        protected GraphicText()
        { }

        public GraphicText(DrawingCanvas canvas, Point point)
            : this(canvas.ObjectFill, canvas.LineWidth, point)
        {
            if (canvas.ObjectFillAuto)
            {
                ObjectColor = _autoFills[_nextAutoFill];
                _nextAutoFill = (_nextAutoFill + 1) % _autoFills.Length;
                // a slight tilt, so cards dropped one after another look hand-placed
                Angle = _rnd.NextDouble() * 8 - 4;
            }

            Foreground = canvas.ObjectColor;
            FontName = canvas.TextFontFamilyName;
            FontSize = canvas.TextFontSize;
            FontStretch = canvas.TextFontStretch;
            FontStyle = canvas.TextFontStyle;
            FontWeight = canvas.TextFontWeight;
        }

        /// <param name="objectColor">The background fill (transparent for none); the text is
        /// <see cref="Foreground"/>, black unless set.</param>
        public GraphicText(Color objectColor, double lineWidth, Point point, double angle = 0, string body = null)
            : base(objectColor, lineWidth, new Rect(point, new Size(1, 1)), angle)
        {
            Body = body ?? EditorText.T("Extra_LegacyTextExample");
        }

        // PORT NOTE (aspect map entry): text shaping inputs invalidate the cached FormattedText
        // (Text) on top of the geometry/bounds a shape change implies. Editing is
        // transient and left to the conservative default (it repaints, and CreateFormattedText's
        // key already accounts for the editing trailing-newline suffix).
        internal override void DeclarePropertyEffects(Dictionary<string, InvalidationAspects> map)
        {
            base.DeclarePropertyEffects(map);
            const InvalidationAspects text =
                InvalidationAspects.Bounds | InvalidationAspects.Geometry | InvalidationAspects.Text;
            map[nameof(Body)] = text;
            map[nameof(FontName)] = text;
            map[nameof(WrapWidth)] = text;
            map[nameof(MinimumBodyHeight)] = InvalidationAspects.Bounds | InvalidationAspects.Geometry;
            map[nameof(LineHeightFactor)] = text;
            map[nameof(Padding)] = InvalidationAspects.Bounds | InvalidationAspects.Geometry;
            map[nameof(FontSize)] = text;
            map[nameof(FontStyle)] = text;
            map[nameof(FontWeight)] = text;
            map[nameof(FontStretch)] = text;
            map[nameof(Foreground)] = InvalidationAspects.Text;
        }

        // Preserve the familiar right/left width and rotation trackers. The four corners
        // scale text, wrapping width and inset together, just like a proportional transform.
        // Free-form text gets independent spacing trackers; a one-line mouse-drawn box uses
        // those trackers for its explicit height. Sticky notes supply their own paper-size
        // trackers; badges retain their handles.
        internal const int TopSpacingHandle = 8;
        internal const int BottomSpacingHandle = 9;
        internal override int HandleCount => HasVerticalHandles ? 9 : 7;

        private bool HasVerticalHandles => HasMultipleTextLines || IsPlainText && MinimumBodyHeight > 0;

        private bool IsPlainText => GetType() == typeof(GraphicText);
        private static readonly char[] _lineBreaks = { '\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029' };
        private string SpacingText => String.IsNullOrEmpty(Body) ? " " : Body;
        private bool HasMultipleTextLines => IsPlainText
            && (WrapWidth > 0 || SpacingText.IndexOfAny(_lineBreaks) >= 0)
            && GetSpacingProfile().Count > 1;

        private static int RectangleHandle(int handleNumber) => handleNumber switch
        {
            1 => 9, 2 => 4, 3 => 8, 4 => 1, 5 => 3, 6 => 5, 7 => 7,
            TopSpacingHandle => 2, BottomSpacingHandle => 6, _ => 0,
        };

        internal override Point GetHandle(int handleNumber, DpiScale uiscale) =>
            base.GetHandle(RectangleHandle(handleNumber), uiscale);

        internal override Cursor GetHandleCursor(int handleNumber) =>
            base.GetHandleCursor(RectangleHandle(handleNumber));

        internal override int MakeHitTest(Point point, DpiScale uiscale)
        {
            // A small single-line text can have overlapping tracker squares at high DPI.
            // Pick the nearest center, rather than always letting a side tracker mask a corner.
            if (ShowsHandles && !Editing)
            {
                var local = UnapplyRotation(point);
                var nearest = -1;
                var best = double.PositiveInfinity;
                for (int i = 1; i <= HandleCount; i++)
                {
                    if (!GetHandleRectangle(i, uiscale).Contains(local))
                        continue;
                    var d = local - GetHandle(i, uiscale);
                    var distance = d.X * d.X + d.Y * d.Y;
                    if (distance < best)
                    {
                        best = distance;
                        nearest = i;
                    }
                }
                if (nearest > 0)
                    return nearest;
            }
            return Contains(point) ? 0 : -1;
        }

        // FontDialog's existing limits. Clamp the scale, not each dimension independently,
        // so the frame and font stay in proportion at the limits as well.
        internal const double MinCornerFontSize = 8;
        internal const double MaxCornerFontSize = 64;

        internal sealed record CornerResize(int Handle, Point Anchor, Vector Diagonal,
            Vector PressOffset, double Font, double Wrap, double MinHeight, double PaddingScale, double? NoteScale);

        private Point OppositeCorner(int handle) => handle switch
        {
            4 => new Point(Right, Bottom), 5 => new Point(Left, Bottom),
            6 => new Point(Left, Top), 7 => new Point(Right, Top),
            _ => throw new ArgumentOutOfRangeException(nameof(handle)),
        };

        // Snapshot once per pointer gesture. Computing the factor from the original diagonal
        // prevents accumulated shape/font rounding, and lets the user reverse out of a clamp.
        // Preserve where inside the tracker the mouse was pressed to avoid a first-move jump.
        internal CornerResize BeginCornerResize(int handle, Point pressed, DpiScale dpi)
        {
            if (handle is < 4 or > 7 || handle > HandleCount)
                return null;
            var corner = ApplyRotation(GetHandle(handle, dpi));
            var anchor = ApplyRotation(OppositeCorner(handle));
            var diagonal = corner - anchor;
            if (!double.IsFinite(diagonal.X) || !double.IsFinite(diagonal.Y)
                || (diagonal.X == 0 && diagonal.Y == 0))
                return null;
            return new CornerResize(handle, anchor, diagonal, pressed - corner, FontSize,
                WrapWidth, MinimumBodyHeight, _paddingScale, (this as GraphicStickyNote)?.Scale);
        }

        internal void MoveCornerTo(Point point, CornerResize drag)
        {
            var delta = point - drag.PressOffset - drag.Anchor;
            var d = drag.Diagonal;
            // Project the pointer onto the original, rotated diagonal. The opposite corner
            // is the fixed reference point; crossing it shrinks to the non-flipping minimum.
            var factor = (delta.X * d.X + delta.Y * d.Y) / (d.X * d.X + d.Y * d.Y);
            if (!double.IsFinite(factor))
                return;

            if (this is GraphicStickyNote note && drag.NoteScale is double noteScale)
            {
                // The note's own Scale already scales its entire square, inset and fit font.
                note.Scale = Math.Clamp(noteScale * factor, GraphicStickyNote.MinScale, GraphicStickyNote.MaxScale);
            }
            else
            {
                if (!double.IsFinite(drag.Font) || drag.Font <= 0)
                    return;
                // An older document may contain a font size outside the current dialog's range;
                // leave its current size legal until the user drags towards the supported range.
                var min = Math.Min(MinCornerFontSize, drag.Font) / drag.Font;
                var max = Math.Max(MaxCornerFontSize, drag.Font) / drag.Font;
                if (drag.Wrap > 0)
                    min = Math.Max(min, Math.Min(24, drag.Wrap) / drag.Wrap);
                factor = Math.Clamp(factor, min, max);

                Set(ref _fontSize, drag.Font * factor, nameof(FontSize));
                Set(ref _wrapWidth, drag.Wrap * factor, nameof(WrapWidth));
                Set(ref _minimumBodyHeight, drag.MinHeight * factor, nameof(MinimumBodyHeight));
                Set(ref _paddingScale, drag.PaddingScale * factor, nameof(Padding));
                Normalize();
            }

            // Text layout normalizes around its rotated top-left, so correct the translation
            // after measuring and keep the original opposing corner pinned for every move.
            var after = ApplyRotation(OppositeCorner(drag.Handle));
            Move(drag.Anchor.X - after.X, drag.Anchor.Y - after.Y);
            RenderCache.Clear(InvalidationAspects.Bounds);
        }

        internal sealed record SpacingResize(int Handle, Point Anchor, Point Grab, Vector Axis,
            Vector PressOffset, double InitialBodyHeight, double InitialFactor,
            double InitialMinHeight, bool AdjustLineSpacing);

        private Point OppositeSpacingEdge(int handle) => new Point((Left + Right) / 2,
            handle == TopSpacingHandle ? Bottom : Top);

        internal SpacingResize BeginSpacingResize(int handle, Point pressed, DpiScale dpi)
        {
            if (handle is not (TopSpacingHandle or BottomSpacingHandle) || !HasVerticalHandles)
                return null;

            var grab = ApplyRotation(GetHandle(handle, dpi));
            var anchor = ApplyRotation(OppositeSpacingEdge(handle));
            var delta = grab - anchor;
            var length = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
            if (!double.IsFinite(length) || length <= 0)
                return null;
            return new SpacingResize(handle, anchor, grab, delta / length, pressed - grab,
                MeasureBody().Height, LineHeightFactor, MinimumBodyHeight, HasMultipleTextLines);
        }

        internal void MoveSpacingTo(Point point, SpacingResize drag)
        {
            // Derive every move from the original gesture (not from the last clamped position).
            // Project onto the rotated vertical axis so off-axis movement cannot skew the text.
            var movement = point - drag.PressOffset - drag.Grab;
            var delta = movement.X * drag.Axis.X + movement.Y * drag.Axis.Y;
            if (!double.IsFinite(delta))
                return;

            // Keep the existing line-spacing gesture on multiline text. A mouse-drawn box's
            // explicit floor follows the very same drag, so excess empty space cannot prevent
            // shrinking the frame. Single-line drawn boxes use the handles for height only.
            if (drag.InitialMinHeight > 0)
                MinimumBodyHeight = Math.Max(Math.Min(1, drag.InitialMinHeight), drag.InitialMinHeight + delta);

            if (drag.AdjustLineSpacing)
            {
                if (Math.Abs(delta) < 1e-8)
                    LineHeightFactor = drag.InitialFactor;
                else
                {
                    var profile = GetSpacingProfile();
                    var height = profile.LineHeightForBodyHeight(drag.InitialBodyHeight + delta, FontSize);
                    LineHeightFactor = height / FontSize;
                }
            }

            var after = ApplyRotation(OppositeSpacingEdge(drag.Handle));
            Move(drag.Anchor.X - after.X, drag.Anchor.Y - after.Y);
            RenderCache.Clear(InvalidationAspects.Bounds);
        }

        internal override void MoveHandleTo(Point point, int handleNumber)
        {
            if (handleNumber == 1)
            {
                base.MoveHandleTo(point, 9);
                return;
            }

            if (handleNumber is >= 4 and <= 7)
            {
                // Non-pointer callers get the same transform from the current state.
                var dpi = new DpiScale(1, 1);
                var drag = BeginCornerResize(handleNumber, ApplyRotation(GetHandle(handleNumber, dpi)), dpi);
                if (drag != null)
                    MoveCornerTo(point, drag);
                return;
            }

            if (handleNumber is TopSpacingHandle or BottomSpacingHandle)
            {
                var dpi = new DpiScale(1, 1);
                var drag = BeginSpacingResize(handleNumber, ApplyRotation(GetHandle(handleNumber, dpi)), dpi);
                if (drag != null)
                    MoveSpacingTo(point, drag);
                return;
            }

            if (handleNumber is not (2 or 3))
                return;

            var unrotated = UnapplyRotation(point);
            var fromLeft = handleNumber == 3;
            var anchor = ApplyRotation(new Point(fromLeft ? Right : Left, Top));
            var width = fromLeft ? Right - unrotated.X : unrotated.X - Left;
            if (!double.IsFinite(width))
                return;

            ResizeWidth(width);

            // Normalize preserves the rotated top-left when the text grows; the opposite
            // top-right should instead stay in place when pulling the left-side handle.
            var after = ApplyRotation(new Point(fromLeft ? Right : Left, Top));
            Move(anchor.X - after.X, anchor.Y - after.Y);
        }

        protected virtual void ResizeWidth(double width) =>
            WrapWidth = Math.Max(24, width - Padding * 2);

        internal override void Draw(DrawingContext context, DpiScale uiscale)
        {
            // if editing (TextBox is visible) we hide the text / selection ui.
            // Transform-scoping rule (§2.1): the rotation scope is owned here, and the trackers are drawn inside it.
            if (HasEraseMask)
                DrawMasked(context, () =>
                {
                    using (context.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation)))
                        DrawObjectImpl(context, !Editing);
                });
            using (context.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation)))
            {
                if (!HasEraseMask) DrawObjectImpl(context, !Editing);
                if (ShowsHandles && !Editing)
                {
                    DrawRotationTracker(context, new Point(Right, ((Bottom - Top) / 2) + Top), GetHandleRectangle(1, uiscale), uiscale);
                    DrawDashedBorder(context, UnrotatedBounds);
                    int count = HandleCount;
                    for (int i = 2; i <= count; i++)
                        DrawSingleTracker(context, i, uiscale);
                }
            }
        }

        internal override void DrawObject(DrawingContext context)
        {
            // DrawObject is called directly when drawing to an off-screen surface. we always want to render text
            using (context.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation)))
                DrawObjectImpl(context, true);
        }

        /// <summary>Color the body text is drawn in. Also used by the in-place editor so typing
        /// looks like the committed text.</summary>
        internal virtual Color TextColor => Foreground;

        /// <summary>Whether the drop shadow is cast by the body text. Such a shadow goes stale as
        /// soon as editing starts, so it is hidden until the edit commits.</summary>
        internal virtual bool ShadowIncludesText => true;

        /// <summary>Inset of the body from the bounds, where the in-place editor sits.</summary>
        internal double Padding => (HasFill ? TextPadding : PlainTextPadding) * _paddingScale;

        protected virtual void DrawObjectImpl(DrawingContext context, bool showText)
        {
            // NOTE: unlike WPF, the rotation transform is pushed by the callers (Draw/DrawObject), not here.
            if (HasFill)
                context.DrawRectangle(RenderResources.GetBrush(ObjectColor), null, UnrotatedBounds);
            if (showText)
            {
                var spacing = EffectiveSpacing;
                if (spacing.LineHeight > 0)
                    GetSpacedTextLayout(spacing).Draw(context,
                        new Point(Left + Padding, Top + Padding + spacing.TopExtra));
                else
                    context.DrawText(CreateFormattedText(), new Point(Left + Padding, Top + Padding));
            }
        }

        internal override void Activate(DrawingCanvas canvas)
        {
            canvas.ToolText.CreateTextBox(this, canvas, false);
        }

        internal override void Normalize()
        {
            // size first, so the base re-centers the rotation on the new bounds (keeping a rotated
            // text's top-left corner in place as it grows)
            var size = MeasureBox();
            Right = Left + size.Width;
            Bottom = Top + size.Height;
            base.Normalize();
        }

        /// <summary>The bounds size the current body needs.</summary>
        protected virtual Size MeasureBox()
        {
            var body = MeasureBody();
            return new Size(body.Width + Padding * 2,
                Math.Max(body.Height, MinimumBodyHeight) + Padding * 2);
        }

        private Size MeasureBody()
        {
            var spacing = EffectiveSpacing;
            if (spacing.LineHeight > 0)
            {
                var layout = GetSpacedTextLayout(spacing);
                return new Size(WrapWidth > 0 ? WrapWidth : layout.Width,
                    layout.Height + spacing.TopExtra + spacing.BottomExtra);
            }
            var form = CreateFormattedText();
            return new Size(WrapWidth > 0 ? WrapWidth : form.Width, form.Height);
        }

        /// <summary>The body as laid out: never empty (so Ctrl+A, Bksp still measures a line), and
        /// while editing a trailing newline gets a '_' — trailing whitespace is dropped from height
        /// measurements, and the bounds must already include the caret's new line. The '_' is
        /// never drawn: the in-place editor shows the text while Editing.</summary>
        protected string LayoutText
        {
            get
            {
                string txt = Body;
                if (String.IsNullOrEmpty(txt))
                    txt = " ";
                if (Editing && (txt.EndsWith('\r') || txt.EndsWith('\n')))
                    txt += "_";
                return txt;
            }
        }

        private LineSpacingProfile GetSpacingProfile()
        {
            var txt = SpacingText;
            var key = (txt, FontName, FontSize, FontStyle, FontWeight, FontStretch, WrapWidth);
            if (_spacingProfile != null && key.Equals(_spacingProfileKey))
                return _spacingProfile;
            _spacingProfile = new LineSpacingProfile(txt,
                new Typeface(FontUtil.CreateSafe(FontName), FontStyle, FontWeight, FontStretch),
                FontSize, WrapWidth);
            _spacingProfileKey = key;
            _effectiveSpacingFactor = 0;
            return _spacingProfile;
        }

        internal override void TrimTransientCaches()
        {
            base.TrimTransientCaches();
            _spacingProfile = null;
            _spacingProfileKey = null;
            _effectiveSpacingFactor = 0;
            _effectiveSpacing = default;
        }

        // The legacy zero value and single-line texts keep the original FormattedText layout.
        // On changes to body, font or wrap width, the same saved em ratio is re-clamped against
        // the newly shaped glyphs, so replacing small letters with tall glyphs cannot overlap.
        internal TextSpacingMetrics EffectiveSpacing
        {
            get
            {
                if (!IsPlainText || !double.IsFinite(LineHeightFactor) || LineHeightFactor <= 0
                    || !HasMultipleTextLines)
                    return default;
                var profile = GetSpacingProfile();
                if (_effectiveSpacingFactor != LineHeightFactor)
                {
                    _effectiveSpacing = profile.Effective(LineHeightFactor * FontSize, FontSize);
                    _effectiveSpacingFactor = LineHeightFactor;
                }
                return _effectiveSpacing;
            }
        }

        private TextLayout GetSpacedTextLayout(TextSpacingMetrics spacing)
        {
            var txt = SpacingText;
            var color = TextColor;
            var key = (txt, FontName, FontSize, FontStyle, FontWeight, FontStretch, color, WrapWidth, spacing.LineHeight);
            if (RenderCache.SpacedText != null && key.Equals(RenderCache.SpacedTextKey))
                return RenderCache.SpacedText;
            RenderCache.SpacedText?.Dispose();
            RenderCache.SpacedText = LineSpacingProfile.CreateLayout(txt,
                new Typeface(FontUtil.CreateSafe(FontName), FontStyle, FontWeight, FontStretch),
                FontSize, RenderResources.GetBrush(color), WrapWidth, spacing.LineHeight);
            RenderCache.SpacedTextKey = key;
            return RenderCache.SpacedText;
        }

        protected virtual FormattedText CreateFormattedText()
        {
            var txt = LayoutText;

            // PORT NOTE (Text cache): shaping is the expensive step and Normalize()+Draw both call
            // this per keystroke — cache the FormattedText in RenderCache keyed by the full shaping
            // input (the effective text incl. the editing suffix, the font 5-tuple and the text
            // color). Normalize and Draw thus share the ONE instance, so their measurements are
            // identical by construction. The key guards correctness even for aspects not cleared by
            // the map (e.g. transient Editing toggles, or an ObjectColor change flipping the text
            // color); the Text aspect clear is the fast common path.
            var textColor = TextColor;
            var key = (txt, FontName, FontSize, FontStyle, FontWeight, FontStretch, textColor, WrapWidth);
            if (RenderCache.Text is { } cached && key.Equals(RenderCache.TextKey))
                return cached;

            // decision #31: WPF FormattedText(…, Ideal, pixelsPerDip) → Avalonia FormattedText
            var form = new FormattedText(
                txt,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontUtil.CreateSafe(FontName), FontStyle, FontWeight, FontStretch),
                FontSize,
                RenderResources.GetBrush(textColor));
            if (WrapWidth > 0)
            {
                form.MaxTextWidth = WrapWidth;
                // Break a long word across lines instead of eliding it from the exported image.
                form.Trimming = TextTrimming.None;
            }
            RenderCache.Text = form;
            RenderCache.TextKey = key;
            return form;
        }
    }
}
