using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    [GraphicDesc("Image", Skills = Skill.Angle | Skill.Crop | Skill.Cursor | Skill.Radius | Skill.ImageOpacity | Skill.ImageFrame)]
    public class GraphicImage : GraphicRectangle
    {
        public bool Editing => !_editingAnchor.IsEmptyRect();

        public bool HasCursor => !String.IsNullOrWhiteSpace(_cursorFilePath) && File.Exists(_cursorFilePath);

        public int BitmapPixelWidth
        {
            get
            {
                if (_imageSource == null) UpdateImageCache();
                return _imageSource.PixelSize.Width;
            }
        }

        public int BitmapPixelHeight
        {
            get
            {
                if (_imageSource == null) UpdateImageCache();
                return _imageSource.PixelSize.Height;
            }
        }

        public string BitmapFilePath
        {
            get => _bitmapFilePath;
            set
            {
                _imageObscured = null;
                _imageSource = null;
                Set(ref _bitmapFilePath, value);
            }
        }

        public string CursorFilePath
        {
            get => _cursorFilePath;
            set
            {
                _imageObscured = null;
                _imageSource = null;
                Set(ref _cursorFilePath, value);
            }
        }

        public PixelRect CursorPosition
        {
            get => _cursorPosition;
            set
            {
                _imageObscured = null;
                _imageSource = null;
                Set(ref _cursorPosition, value);
            }
        }

        public bool CursorVisible
        {
            get => _cursorVisible;
            set
            {
                _imageObscured = null;
                _imageSource = null;
                Set(ref _cursorVisible, value);
            }
        }

        public override bool IsSelected
        {
            get => base.IsSelected;
            set
            {
                base.IsSelected = value;
                if (!value) EndCrop();
            }
        }

        // Only a session's first source image receives a transient global lock override.
        // Never serialize this preference into graphics/history/clipboard: changing the user's
        // setting must not invalidate an old undo chain or lock an independently pasted image.
        [Transient] private bool? _originalSessionLock;
        internal bool IsOriginalSessionImage => _originalSessionLock.HasValue;

        public override bool Locked
        {
            get => _originalSessionLock ?? base.Locked;
            set
            {
                if (_originalSessionLock.HasValue)
                    Set(ref _originalSessionLock, (bool?)value, nameof(Locked));
                else
                    base.Locked = value;
            }
        }

        internal void ApplyOriginalSessionLock(bool locked)
        {
            var previous = Locked;
            _originalSessionLock = locked;
            if (previous != locked)
                OnPropertyChanged(nameof(Locked));
        }

        /// <summary>Image opacity in percent. Older documents and newly inserted images are fully opaque.</summary>
        public double OpacityPercent
        {
            get => NormalizeOpacity(_opacityPercent);
            set => Set(ref _opacityPercent, NormalizeOpacity(value));
        }

        private static double NormalizeOpacity(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 100;

        public PixelRect Crop
        {
            get => _crop;
            set => Set(ref _crop, value);
        }

        /// <summary>
        /// For an image the inherited <see cref="GraphicRectangle.CornerRadius"/> is read in
        /// <b>bitmap (crop) pixels</b>, not canvas units: it is seeded from the capturer's
        /// <c>CornerRadius</c> (the OS corner radius of the picked window, in pixels of the crop —
        /// CAPTURE_PROTOCOL.md §1.3), and a corner radius that is a property of the photographed
        /// window should keep rounding the same pixels however the graphic is stretched on the
        /// canvas. At draw time it is scaled by the render scale (drawn width ÷ crop width) and
        /// clamped like a rectangle's, then applied as a rounded clip around the drawn crop, so the
        /// corners are transparent on screen and in every export. The properties bar edits it
        /// through the same "Radius" spinner rectangles use; at the 1:1 scale a capture opens at
        /// the number shown is exactly the pixels being cut.
        /// </summary>
        /// <remarks>Returns the clip radius in canvas units for <paramref name="drawn"/>, or 0 when
        /// there is nothing to round.</remarks>
        internal double DrawnCornerRadius(Rect drawn, Rect crop)
        {
            if (CornerRadius <= 0 || crop.Width <= 0 || drawn.Width <= 0)
                return 0;
            // the horizontal scale is the one the width-based radius travels with; the crop's
            // aspect is preserved on load and a user stretch changes both axes the same way in
            // the common (corner-handle) case — the clamp below covers the rest
            var scaled = CornerRadius * (drawn.Width / crop.Width);
            return Math.Max(0, Math.Min(scaled, Math.Min(drawn.Width, drawn.Height) / 2));
        }

        public int FlipX
        {
            get => _scaleX;
            set => Set(ref _scaleX, value);
        }

        public int FlipY
        {
            get => _scaleY;
            set => Set(ref _scaleY, value);
        }

        public Size OriginalSize
        {
            get => _originalSize;
            set => Set(ref _originalSize, value);
        }

        public ObscuredShape[] ObscuredShapes
        {
            get => _obscuredShapes;
            set
            {
                _imageObscured = null;
                Set(ref _obscuredShapes, value);
            }
        }

        /// <summary><paramref name="Mode"/> is optional and defaults to
        /// <see cref="ObscureMode.Mosaic"/>: shapes persisted before the mode existed carry no
        /// "Mode" property, and the serializer leaves absent members at their default.</summary>
        public record struct ObscuredShape(Point P0, Point P1, Point P2, Point P3, double BlurRadius,
                                           ObscureMode Mode = ObscureMode.Mosaic,
                                           string OperationId = null, bool Locked = false, double FeatherPercent = 0,
                                           [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
                                           Point[] Vertices = null,
                                           [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
                                           ObscureEraseStroke[] EraseStrokes = null);

        private string _cursorFilePath;
        private PixelRect _cursorPosition;
        private bool _cursorVisible;
        private string _bitmapFilePath;
        private int _scaleX = 1;
        private int _scaleY = 1;
        private PixelRect _crop;
        private double _frameWidth, _frameGlow;
        private Color _frameColor = Colors.Black;
        public double FrameWidth { get => FrameValue(_frameWidth); set => Set(ref _frameWidth, FrameValue(value)); }
        public double FrameGlow { get => FrameValue(_frameGlow); set => Set(ref _frameGlow, FrameValue(value)); }
        public Color FrameColor { get => _frameColor; set => Set(ref _frameColor, value); }
        private static double FrameValue(double n) => double.IsFinite(n) ? Math.Clamp(n, 0, 128) : 0;
        // The glow is outside the insertion; the solid border runs wholly inside the crop.
        // Handles and hit-testing stay on the original insertion rectangle.
        private double GlowPad => FrameGlow == 0 ? 0 : Math.Ceiling(FrameGlow * 2 + 2);
        protected override Rect ComputeBounds() => base.ComputeBounds().Inflate(GlowPad);
        private double _opacityPercent = 100; // persisted by GraphicsSerializer; absent in legacy documents
        private Size _originalSize;
        private ObscuredShape[] _obscuredShapes = new ObscuredShape[0];
        /// <summary>The decoded source bitmap (exposed for tests of the shared decode cache).</summary>
        internal Bitmap ImageSource
        {
            get
            {
                if (_imageSource == null) UpdateImageCache();
                return _imageSource;
            }
        }

        // not persisted by GraphicsSerializer
        [Transient] private Bitmap _imageSource;
        [Transient] private Bitmap _imageObscured;
        [Transient] private double _imageObscuredFeatherAspect;
        // Normally the obscure cache is a transparent overlay. A true mosaic over translucent
        // source pixels needs replacement, not source-over; then the same cache includes source.
        [Transient] private bool _imageObscuredContainsSource;
        [Transient] private Rect _editingAnchor;
        // geometry on entering crop mode, put back when the crop is cancelled (see EndCrop)
        [Transient] private (double Left, double Top, double Right, double Bottom, Point Center) _editingRestore;
        // sub-unit remainder carried between Move calls so pixel-snapping can't drift (see Move)
        [Transient] private double _moveRemainderX;
        [Transient] private double _moveRemainderY;
        [Transient] private DrawingCanvas _editingCanvas;

        protected GraphicImage()
        { }

        public GraphicImage(string imageFilePath, Size imageSize)
            : this(imageFilePath, new Rect(new Point(0, 0), imageSize), new PixelRect())
        { }

        public GraphicImage(string imageFilePath, Rect displayRect, PixelRect crop, double angle = 0, int flipX = 1, int flipY = 1,
                            string cursorFilePath = default, PixelRect cursorPosition = default, bool cursorVisible = false)
            : this(imageFilePath, displayRect, crop, angle, flipX, flipY, displayRect.Size, cursorFilePath, cursorPosition, cursorVisible)
        { }

        protected GraphicImage(string imageFilePath, Rect displayRect, PixelRect crop, double angle, int flipX, int flipY,
                               Size originalSize, string cursorFilePath, PixelRect cursorPosition, bool cursorVisible)
            : base(Colors.Transparent, 0, displayRect, angle, false)
        {
            _bitmapFilePath = imageFilePath;
            _cursorFilePath = cursorFilePath;
            _cursorPosition = cursorPosition;
            _cursorVisible = cursorVisible;
            _originalSize = originalSize;
            _crop = crop;
            _scaleX = flipX;
            _scaleY = flipY;
        }

        // PORT NOTE (aspect map entry): images have no shadow. Fields that change the decoded
        // composite invalidate ImageCache (the setters already null _imageSource/_imageObscured —
        // kept verbatim; this entry drives the funnel and the OnFieldsRestored path); obscuredShapes
        // affects only the overlay; crop/flip change the displayed pixels but not the artwork bounds
        // rectangle, so they map to Bounds (conservative recompute) only.
        internal override void DeclarePropertyEffects(Dictionary<string, InvalidationAspects> map)
        {
            base.DeclarePropertyEffects(map);
            const InvalidationAspects sourceAspects = InvalidationAspects.Bounds | InvalidationAspects.ImageCache;
            map[nameof(BitmapFilePath)] = sourceAspects;
            map[nameof(CursorFilePath)] = sourceAspects;
            map[nameof(CursorPosition)] = sourceAspects;
            map[nameof(CursorVisible)] = sourceAspects;
            map[nameof(ObscuredShapes)] = InvalidationAspects.ImageCache;
            map[nameof(FrameColor)] = InvalidationAspects.None;
            map[nameof(FrameWidth)] = InvalidationAspects.None;
            map[nameof(FrameGlow)] = InvalidationAspects.Bounds;
            map[nameof(OpacityPercent)] = InvalidationAspects.None; // repaint only; opacity does not change hit bounds or decoded pixels
            map[nameof(Crop)] = InvalidationAspects.Bounds;
            map[nameof(FlipX)] = InvalidationAspects.Bounds;
            map[nameof(FlipY)] = InvalidationAspects.Bounds;
        }

        // The history engine writes restored values straight into fields (no setter side-effects
        // fire), so re-null the decoded caches here — but only the ones whose inputs actually
        // changed, so undoing a non-image edit (e.g. a resize) does not force a PNG re-decode. The
        // JSON names mirror the setter side-effects: bitmap/cursor fields drop both source and
        // overlay; obscuredShapes drops only the overlay.
        internal override void OnFieldsRestored(IReadOnlyCollection<string> changedJsonNames)
        {
            bool sourceAffected = changedJsonNames.Contains("bitmapFilePath")
                                  || changedJsonNames.Contains("cursorFilePath")
                                  || changedJsonNames.Contains("cursorPosition")
                                  || changedJsonNames.Contains("cursorVisible");
            bool obscureAffected = sourceAffected || changedJsonNames.Contains("obscuredShapes");

            if (sourceAffected) _imageSource = null;
            if (obscureAffected) _imageObscured = null;

            base.OnFieldsRestored(changedJsonNames); // nuke the derived bounds/geometry sidecar
        }

        // Retained-instance trim (deleted graphics kept by the history engine): drop the decoded
        // bitmaps so a retained 4K screenshot costs a field record, not 33 MB. Reload is cheap via
        // the decode LRU if the graphic is ever re-inserted.
        internal override void TrimTransientCaches()
        {
            _imageSource = null;
            _imageObscured = null;
            base.TrimTransientCaches();
        }

        internal override void Draw(DrawingContext ctx, DpiScale uiscale)
        {
            if (_imageSource == null) UpdateImageCache();

            if (Editing)
            {
                DrawTransformed(
                    ctx,
                    c =>
                    {
                        DrawWithImageOpacity(c, _editingAnchor, true, body =>
                        {
                            using (body.PushOpacity(0.5))
                                body.DrawImage(_imageSource, _editingAnchor);
                            using (body.PushClip(UnrotatedBounds))
                                body.DrawImage(_imageSource, _editingAnchor);
                        });
                    },
                    c => DrawTrackers(c, uiscale));
            }
            else
            {
                Action<DrawingContext> trackers = ShowsHandles ? (c => DrawTrackers(c, uiscale)) : null;
                if (HasEraseMask)
                {
                    DrawMasked(ctx, () => DrawObject(ctx));
                    if (trackers != null)
                        using (ctx.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation)))
                            trackers(ctx);
                }
                else DrawTransformed(ctx, DrawImageBody, trackers);
            }
        }

        // A temporary alpha-contact probe shares the normal decoded source cache.
        // Preserve the exact transform/opacity and source-only pixels; the caller
        // may assign a prefix of effect shapes. The replica never belongs to history.
        internal GraphicImage CreateObscureCoverageReplica() =>
            new GraphicImage(BitmapFilePath,new Rect(Left,Top,Right-Left,Bottom-Top),Crop,
                flipX:FlipX,flipY:FlipY,cursorFilePath:CursorFilePath,
                cursorPosition:CursorPosition,cursorVisible:CursorVisible)
            { Angle=Angle,CenterOfRotation=CenterOfRotation,OpacityPercent=OpacityPercent,
              CornerRadius=CornerRadius,EraseStrokes=EraseStrokes,FrameGlow=FrameGlow,FrameWidth=FrameWidth,FrameColor=FrameColor };

        internal override void DrawObject(DrawingContext drawingContext)
        {
            if (_imageSource == null) UpdateImageCache();

            DrawTransformed(drawingContext, DrawImageBody);
        }

        internal override void DrawHoverOutline(DrawingContext ctx, IPen pen)
        {
            Rect r = UnrotatedBounds;
            var radius = _imageSource == null ? 0 : DrawnCornerRadius(r, Crop.IsEmptyRect() ? new Rect(_imageSource.Size) : Crop.ToRect());
            DrawTransformed(ctx, c => c.DrawRectangle(null, pen, r, radius, radius));
        }

        private void DrawImageBody(DrawingContext ctx)
        {
            // decision #21: CroppedBitmap → DrawImage with the crop as the source rect.
            Rect r = UnrotatedBounds;
            Rect src = Crop.IsEmptyRect() ? new Rect(_imageSource.Size) : Crop.ToRect();

            // A rounded image (a picked window's corner radius, or one the user set) is the same
            // blit under a rounded clip — the corners stay transparent rather than showing the
            // pixels that sat behind the window, on screen and in DrawObject's export alike. The
            // clip is pushed inside the rotate/flip transforms the body runs under, so it follows
            // them for free. No clip at all for 0: the plain path stays byte-identical.
            var radius = DrawnCornerRadius(r, src);
            DrawWithImageOpacity(ctx, r.Inflate(GlowPad), _obscuredShapes?.Length > 0 || FrameGlow > 0 || FrameWidth > 0, body =>
            {
                if (FrameGlow > 0 && FrameColor.A > 0)
                    body.DrawRectangle(Brushes.Transparent, null, new RoundedRect(r, radius),
                        new BoxShadows(new BoxShadow { Color = FrameColor, Blur = FrameGlow, Spread = FrameGlow / 4 }));
                if (radius > 0)
                {
                    using (body.PushClip(new RoundedRect(r, radius)))
                        DrawImagePixels(body, src, r);
                }
                else
                {
                    DrawImagePixels(body, src, r);
                }
                var width = Math.Min(FrameWidth, Math.Min(r.Width, r.Height)/2);
                if (width > 0 && FrameColor.A > 0)
                {
                    var path = r.Deflate(width / 2);
                    var rr = Math.Max(0, radius-width/2);
                    using (body.PushClip(new RoundedRect(r, radius)))
                        body.DrawRectangle(null, new Pen(RenderResources.GetBrush(FrameColor), width), path, rr, rr);
                }
            });
        }

        // A single draw can use PushOpacity. For an image plus an obscure overlay (or the
        // crop preview's two draws), first composite the whole object into a bounded mask
        // layer. Per-draw alpha would otherwise let the original unredacted pixels shine
        // through a translucent mosaic/solid redaction, and darken overlapping regions.
        // Leave the fully opaque path untouched; the selection handles are drawn outside
        // this scope and stay visible even when the image is completely transparent.
        private void DrawWithImageOpacity(DrawingContext ctx, Rect bounds, bool composite, Action<DrawingContext> draw)
        {
            var percent = OpacityPercent;
            if (percent <= 0) return;
            if (percent >= 100)
            {
                draw(ctx);
                return;
            }
            if (composite)
            {
                var alpha = (byte)Math.Round(percent * 255 / 100);
                var mask = RenderResources.GetBrush(Color.FromArgb(alpha, 255, 255, 255));
                using (ctx.PushOpacityMask(mask, bounds))
                    draw(ctx);
            }
            else
            {
                using (ctx.PushOpacity(percent / 100))
                    draw(ctx);
            }
        }

        private void DrawImagePixels(DrawingContext ctx, Rect src, Rect r)
        {
            // Non-uniform stretch changes a feather band's canvas-space width.
            if (_imageObscured != null && _obscuredShapes?.Any(o => o.Mode == ObscureMode.Blur && BlurFeather.Normalize(o.FeatherPercent) > 0) == true &&
                !BlurFeather.SameAspect(_imageObscuredFeatherAspect, FeatherAspect()))
                _imageObscured = null;
            bool hasObscure = _imageObscured != null || UpdateObscureCache();
            if (!hasObscure || !_imageObscuredContainsSource)
                ctx.DrawImage(_imageSource, src, r);
            if (hasObscure)
                ctx.DrawImage(_imageObscured, src, r);
        }

        // Transform-scoping rule (§2.1): order rotate → flip → temp-mirror; body runs inside all three,
        // trackers run inside the rotation scope only. All pushes are using-scoped (decision #27).
        private void DrawTransformed(DrawingContext ctx, Action<DrawingContext> body, Action<DrawingContext> trackers = null)
        {
            var centerPt = CenterOfRotation;

            using (ctx.PushTransform(MatrixHelper.Rotation(Angle, centerPt)))
            {
                using (ctx.PushTransform(MatrixHelper.ScaleAt(_scaleX, _scaleY, centerPt)))
                {
                    // push any current/unrealized resizing/rendering transform
                    if (Right <= Left || Bottom <= Top)
                    {
                        using (ctx.PushTransform(MatrixHelper.ScaleAt(Right <= Left ? -1 : 1, Bottom <= Top ? -1 : 1, centerPt)))
                            body(ctx);
                    }
                    else
                    {
                        body(ctx);
                    }
                }

                trackers?.Invoke(ctx);
            }
        }

        protected override Rect GetHandleRectangle(int handleNumber, DpiScale uiscale)
        {
            if (!Editing) return base.GetHandleRectangle(handleNumber, uiscale);

            double longEdge = 30 * uiscale.DpiScaleX;
            double longEdgeHalf = longEdge / 2;
            double shortEdge = 6 * uiscale.DpiScaleX;
            var pt = GetHandle(handleNumber, uiscale);

            return handleNumber switch
            {
                1 => new Rect(pt, new Point(pt.X + longEdge, pt.Y + longEdge)),
                2 => new Rect(pt.X - longEdgeHalf, pt.Y, longEdge, shortEdge),
                3 => new Rect(pt.X - longEdge, pt.Y, longEdge, longEdge),
                4 => new Rect(pt.X - shortEdge, pt.Y - longEdgeHalf, shortEdge, longEdge),
                5 => new Rect(new Point(pt.X - longEdge, pt.Y - longEdge), pt),
                6 => new Rect(pt.X - longEdgeHalf, pt.Y - shortEdge, longEdge, shortEdge),
                7 => new Rect(pt.X, pt.Y - longEdge, longEdge, longEdge),
                8 => new Rect(pt.X, pt.Y - longEdgeHalf, shortEdge, longEdge),
                9 => new Rect(0, 0, 0, 0),
                _ => base.GetHandleRectangle(handleNumber, uiscale),
            };
        }

        protected override void DrawSingleTracker(DrawingContext drawingContext, int handleNum, DpiScale uiscale)
        {
            if (!Editing)
            {
                base.DrawSingleTracker(drawingContext, handleNum, uiscale);
                return;
            }

            // crop brackets: 30 (long edge) / 6 (short edge) / 2 (buffer) × uiscale
            double edge = 6 * uiscale.DpiScaleX;
            double buffer = 2 * uiscale.DpiScaleX;

            var o = UnrotatedBounds;
            var r = o.Inflate(-edge);

            using (drawingContext.PushGeometryClip(
                       new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(o), new RectangleGeometry(r))))
                drawingContext.DrawRectangle(Brushes.White, null, GetHandleRectangle(handleNum, uiscale));

            r = r.Inflate(buffer);
            using (drawingContext.PushGeometryClip(
                       new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(o), new RectangleGeometry(r))))
                drawingContext.DrawRectangle(HandleBrush, null, GetHandleRectangle(handleNum, uiscale));
        }

        internal override void MoveHandleTo(Point point, int handleNumber)
        {
            base.MoveHandleTo(point, handleNumber);

            if (Editing)
            {
                Left = Math.Max(Left, _editingAnchor.Left);
                Top = Math.Max(Top, _editingAnchor.Top);
                Right = Math.Min(Right, _editingAnchor.Right);
                Bottom = Math.Min(Bottom, _editingAnchor.Bottom);
            }
        }

        internal override void Move(double deltaX, double deltaY)
        {
            if (Editing)
            {
                // decision #29: Matrix.Rotate + Transform(Vector) → transform by Matrix.CreateRotation.
                // (Avalonia has no Vector*Matrix operator; Point*Matrix is identical here since a pure
                // rotation matrix carries no translation.)
                var vector = new Point(deltaX, deltaY) * Matrix.CreateRotation(Matrix.ToRadians(-Angle));

                var centerPt = CenterOfRotation;
                base.Move(vector.X, vector.Y);

                Left = Math.Max(Left, _editingAnchor.Left);
                Top = Math.Max(Top, _editingAnchor.Top);
                Right = Math.Min(Right, _editingAnchor.Right);
                Bottom = Math.Min(Bottom, _editingAnchor.Bottom);
                CenterOfRotation = centerPt;
            }
            else
            {
                // Keep raster content pixel aligned. A body drag arrives as a fractional
                // logical-unit delta, and unlike a vector graphic an image is blitted rather than
                // re-rasterized: land it on a fractional origin and the sampler resamples every
                // pixel, which reads as a blurry screenshot with a half-transparent edge row — on
                // screen and in anything exported from the canvas.
                //
                // Move is called with INCREMENTAL deltas, so the rounding residual has to be carried
                // forward explicitly. Rounding each delta in isolation discards it, and since the
                // discarded part is a signed quantity that nothing ever repays, the image separates
                // from the cursor without bound: at 150% DPI a 0.667-unit step rounds to 1 every
                // event (the image outruns the pointer by half), and at zoom 2 a steady 0.5-unit
                // step rounds to even — i.e. to zero — every event, freezing the image completely.
                // Carrying the residual keeps the quantized position within half a unit of the
                // intended one forever. Nudges (already integral) are unaffected either way.
                var targetX = Left + deltaX + _moveRemainderX;
                var targetY = Top + deltaY + _moveRemainderY;

                var appliedX = Math.Round(targetX) - Left;
                var appliedY = Math.Round(targetY) - Top;

                _moveRemainderX = targetX - (Left + appliedX);
                _moveRemainderY = targetY - (Top + appliedY);

                base.Move(appliedX, appliedY);
            }
        }

        internal override void Activate(DrawingCanvas canvas)
        {
            if (Editing)
            {
                EndCrop();
                return;
            }

            _editingAnchor = GetExtendedImageRect();
            _editingRestore = (Left, Top, Right, Bottom, CenterOfRotation);
            _editingCanvas = canvas;

            OnPropertyChanged(nameof(Editing));
        }

        /// <summary>Leaves crop mode. Committing turns the adjusted bounds into the new crop;
        /// cancelling puts the bounds back as they were when crop mode was entered. Either way a
        /// history step is offered once crop mode has closed: the canvas records no steps while
        /// a crop is open, so a commit is the whole crop as one step, and a cancel is a no-op
        /// the undo manager drops.</summary>
        internal void EndCrop(bool commit = true)
        {
            if (!Editing) return;

            if (!commit)
            {
                (Left, Top, Right, Bottom, CenterOfRotation) = _editingRestore;
                FinishCrop();
                return;
            }

            var renderW = Right - Left;
            var renderH = Bottom - Top;
            var scaleX = BitmapPixelWidth / _editingAnchor.Width;
            var scaleY = BitmapPixelHeight / _editingAnchor.Height;

            var x = (Left - _editingAnchor.Left) * scaleX;
            var y = (Top - _editingAnchor.Top) * scaleY;
            var w = renderW * scaleX;
            var h = renderH * scaleY;

            Crop = new PixelRect((int)x, (int)y, (int)w, (int)h);
            FinishCrop();
        }

        private void FinishCrop()
        {
            // close crop mode before committing: DrawingCanvas.AddCommandToHistory ignores
            // commits while a crop is open
            var canvas = _editingCanvas;
            _editingAnchor = default;
            _editingRestore = default;
            _editingCanvas = null;

            OnPropertyChanged(nameof(Editing));
            canvas?.AddCommandToHistory(false);
        }

        /// <summary>Drop the carried sub-unit rounding residual at the end of a drag — it belongs to
        /// the gesture that produced it. Without this the next drag's first step would pop by up to
        /// half a unit. Normalize covers the geometry-rewrite paths (undo/redo, restore, resize);
        /// this covers a plain body move, which is the only gesture that actually builds residue and
        /// the one path that never calls Normalize.</summary>
        internal override void OnGestureCompleted()
        {
            _moveRemainderX = 0;
            _moveRemainderY = 0;
        }

        internal override void Normalize()
        {
            _moveRemainderX = 0;
            _moveRemainderY = 0;

            if (Editing) return;
            if (Right <= Left) _scaleX /= -1;
            if (Bottom <= Top) _scaleY /= -1;
            base.Normalize();
        }

        internal void AddObscuredArea(Rect rect, double blurRadius, ObscureMode mode = ObscureMode.Mosaic, string operationId = null, double featherPercent = 0)
        {
            if (rect.Width < 1 || rect.Height < 1 || UnrotatedBounds.Width <= 0 || UnrotatedBounds.Height <= 0)
                return;
            var pts = new Point[] { rect.TopLeft, rect.TopRight, rect.BottomRight, rect.BottomLeft }.Select(UnapplyRotation).ToArray();
            // The old 'one corner inside' test missed a region enclosing an entire image or
            // intersecting it across two edges. The transformed rectangle and image intersect
            // iff neither of their two pairs of separating axes separates their projections.
            if (!ConvexOverlap(pts, new[] {UnrotatedBounds.TopLeft, UnrotatedBounds.TopRight, UnrotatedBounds.BottomRight, UnrotatedBounds.BottomLeft}))
                return;
            pts = pts.Select(TranslateUnrotatedPointToImageSpace).ToArray();
            ObscuredShapes = (ObscuredShapes ?? Array.Empty<ObscuredShape>()).Append(new ObscuredShape(pts[0], pts[1], pts[2], pts[3], blurRadius, mode, operationId, FeatherPercent: BlurFeather.Normalize(featherPercent))).ToArray();
        }

        internal void AddObscuredArea(RegionShape shape, double blurRadius, ObscureMode mode = ObscureMode.Mosaic,
            string operationId = null, double featherPercent = 0)
        {
            if (!shape.IsPolygon) { AddObscuredArea(shape.Bounds, blurRadius, mode, operationId, featherPercent); return; }
            if (UnrotatedBounds.Width <= 0 || UnrotatedBounds.Height <= 0) return;
            var pts = shape.Vertices.Select(UnapplyRotation).ToArray();
            if (!RegionShape.PolygonsIntersect(pts, RegionShape.Rectangle(UnrotatedBounds).Vertices)) return;
            pts = pts.Select(TranslateUnrotatedPointToImageSpace).ToArray();
            if (!RegionShape.TryPolygon(pts, out _, 1e-12)) return;
            // Keep the entire contour in image pixels, not one clipped contour per bitmap.
            // Legacy viewers that ignore Vertices still draw a conservative bounding mask.
            var bounds = RegionShape.BoundsOf(pts);
            var shapeRecord = new ObscuredShape(bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft,
                blurRadius, mode, operationId, FeatherPercent: BlurFeather.Normalize(featherPercent), Vertices: pts);
            ObscuredShapes = (ObscuredShapes ?? Array.Empty<ObscuredShape>()).Append(shapeRecord).ToArray();
        }

        // Arrays are immutable snapshots. A malformed imported contour falls back to the
        // persisted conservative quad rather than silently revealing its source pixels.
        private sealed class PolygonValidity { public readonly bool Valid; public PolygonValidity(Point[] pts) => Valid = RegionShape.TryPolygon(pts, out _, 1e-12); }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Point[], PolygonValidity> PolygonValidation = new();
        internal static bool HasPolygon(ObscuredShape shape) => shape.Vertices is { } pts &&
            PolygonValidation.GetValue(pts, p => new PolygonValidity(p)).Valid;

        internal static ObscuredShape WithShapePoints(ObscuredShape shape, Point[] points)
        {
            if (HasPolygon(shape))
            {
                if (shape.Vertices.SequenceEqual(points) || !RegionShape.TryPolygon(points, out _, 1e-12)) return shape;
                var r = RegionShape.BoundsOf(points);
                return shape with { P0 = r.TopLeft, P1 = r.TopRight, P2 = r.BottomRight, P3 = r.BottomLeft,
                    Vertices = points.ToArray() };
            }
            return shape with { P0 = points[0], P1 = points[1], P2 = points[2], P3 = points[3], Vertices = null };
        }

        internal static bool ShapesOverlap(Point[] a, Point[] b, bool arbitrary) =>
            arbitrary ? RegionShape.PolygonsIntersect(a, b) : ConvexOverlap(a, b);

        internal static bool ConvexOverlap(Point[] a, Point[] b)
        {
            foreach (var poly in new[] { a, b })
            for (int i = 0; i < 2; i++)
            {
                var edge = poly[i + 1] - poly[i];
                var axis = new Vector(-edge.Y, edge.X);
                double Project(Point p) => p.X * axis.X + p.Y * axis.Y;
                if (a.Max(Project) <= b.Min(Project) || b.Max(Project) <= a.Min(Project))
                    return false;
            }
            return true;
        }

        internal static Point[] ShapePoints(ObscuredShape shape) => HasPolygon(shape) ? shape.Vertices :
            new[] { shape.P0, shape.P1, shape.P2, shape.P3 };

        internal Point ObscureToCanvas(Point pixel)
        {
            var crop = Crop.IsEmptyRect() ? new PixelRect(0, 0, BitmapPixelWidth, BitmapPixelHeight) : Crop;
            double x = pixel.X - crop.X, y = pixel.Y - crop.Y;
            if (FlipX < 0) x = crop.Width - x;
            if (FlipY < 0) y = crop.Height - y;
            return ApplyRotation(new Point(Left + x * (Right - Left) / crop.Width,
                                           Top + y * (Bottom - Top) / crop.Height));
        }

        internal Point CanvasToObscure(Point point) => TranslateUnrotatedPointToImageSpace(UnapplyRotation(point));

        internal int[] ObscuresAt(Point point)
        {
            if (ObscuredShapes == null || ObscuredShapes.Length == 0 || Editing || Hidden || !Contains(point) || UnrotatedBounds.Width <= 0 || UnrotatedBounds.Height <= 0)
                return Array.Empty<int>();
            var p = CanvasToObscure(point);
            bool Hit(ObscuredShape shape)
            {
                if (ObscureEraseMask.IsHole(shape,p)) return false;
                var pts = ShapePoints(shape);
                if (HasPolygon(shape)) return RegionShape.Contains(pts, p);
                var u = pts[1] - pts[0]; var v2 = pts[3] - pts[0];
                if (Math.Abs(u.X * v2.Y - u.Y * v2.X) < 1e-8) return false;
                bool positive = false, negative = false;
                for (int i = 0; i < 4; i++)
                {
                    var v = pts[(i + 1) % 4] - pts[i];
                    var w = p - pts[i];
                    double cross = v.X * w.Y - v.Y * w.X;
                    positive |= cross > 1e-8; negative |= cross < -1e-8;
                }
                return !(positive && negative);
            }
            // Solid masks are drawn last (privacy); otherwise the latest effect is topmost.
            return Enumerable.Range(0, ObscuredShapes.Length).Where(i => Hit(ObscuredShapes[i]))
                .OrderByDescending(i => ObscuredShapes[i].Mode == ObscureMode.Solid).ThenByDescending(i => i).ToArray();
        }

        private Rect GetExtendedImageRect()
        {
            if (Crop.IsEmptyRect())
                return UnrotatedBounds;

            var renderW = Right - Left;
            var renderH = Bottom - Top;
            var scaleX = Math.Abs(renderW / Crop.Width);
            var scaleY = Math.Abs(renderH / Crop.Height);
            return new Rect(Left - (Crop.X * scaleX), Top - (Crop.Y * scaleY), BitmapPixelWidth * scaleX, BitmapPixelHeight * scaleY);
        }

        private Point TranslateUnrotatedPointToImageSpace(Point p)
        {
            var x = p.X;
            var y = p.Y;

            var renderW = Right - Left;
            var renderH = Bottom - Top;
            var cropW = Crop.IsEmptyRect() ? BitmapPixelWidth : Crop.Width;
            var cropH = Crop.IsEmptyRect() ? BitmapPixelHeight : Crop.Height;
            var offsetX = Crop.IsEmptyRect() ? 0 : Crop.X;
            var offsetY = Crop.IsEmptyRect() ? 0 : Crop.Y;

            x -= Left;
            x /= renderW;
            x *= cropW;
            if (FlipX < 0) x = cropW - x;
            x += offsetX;

            y -= Top;
            y /= renderH;
            y *= cropH;
            if (FlipY < 0) y = cropH - y;
            y += offsetY;

            return new Point(x, y);
        }

        // Every blur, mosaic, solid and final privacy re-paint uses the same
        // effect-local clipped geometry. A hole reveals the preceding composition.
        private Geometry ShapeToGeometry(ObscuredShape shape) => ObscureEraseMask.Visible(shape);

        // Decoding the screenshot (disk read + PNG decode + optional cursor composite) costs far
        // more than everything else on the undo/redo and editor-open paths, and undo/redo restores
        // snapshots into brand new GraphicImage instances whose [Transient] caches start out null.
        // The decoded result is therefore shared process-wide, keyed by every input that affects
        // it (paths include mtime/size so a rewritten file is not served stale). Entries are never
        // disposed on eviction — live graphics may still be drawing them; the GC reclaims them.
        private readonly record struct ImageCacheKey(string BitmapPath, long BitmapStamp, string CursorPath, long CursorStamp,
                                                     PixelRect CursorPosition);

        private const int SourceCacheCapacity = 8;
        private static readonly object _sourceCacheLock = new object();
        private static readonly Dictionary<ImageCacheKey, Bitmap> _sourceCache = new Dictionary<ImageCacheKey, Bitmap>();
        private static readonly List<ImageCacheKey> _sourceCacheLru = new List<ImageCacheKey>(); // most recently used last

        private static long GetFileStamp(string path)
        {
            var fi = new FileInfo(path);
            return fi.Exists ? fi.LastWriteTimeUtc.Ticks ^ (fi.Length << 1) : 0;
        }

        private void UpdateImageCache()
        {
            bool compositeCursor = HasCursor && CursorVisible;
            var key = new ImageCacheKey(
                _bitmapFilePath,
                GetFileStamp(_bitmapFilePath),
                compositeCursor ? _cursorFilePath : null,
                compositeCursor ? GetFileStamp(_cursorFilePath) : 0,
                compositeCursor ? _cursorPosition : default);

            lock (_sourceCacheLock)
            {
                if (_sourceCache.TryGetValue(key, out var cached))
                {
                    _sourceCacheLru.Remove(key);
                    _sourceCacheLru.Add(key);
                    _imageSource = cached;
                    return;
                }
            }

            var loaded = LoadImageSource(compositeCursor);

            lock (_sourceCacheLock)
            {
                if (!_sourceCache.ContainsKey(key))
                {
                    _sourceCache.Add(key, loaded);
                    _sourceCacheLru.Add(key);
                    if (_sourceCacheLru.Count > SourceCacheCapacity)
                    {
                        _sourceCache.Remove(_sourceCacheLru[0]);
                        _sourceCacheLru.RemoveAt(0);
                    }
                }
            }

            _imageSource = loaded;
        }

        private Bitmap LoadImageSource(bool compositeCursor)
        {
            // decision #22: BitmapFactory.FromStream + Blit → new Bitmap(stream), composited into a
            // RenderTargetBitmap at image pixel size / 96 DPI (image first, then cursor rect).
            // decision #21 note: bitmaps are normalized to 96 DPI on load so pixel rects == DIP rects.
            Bitmap bi;
            using (var bifs = File.OpenRead(_bitmapFilePath))
                bi = new Bitmap(bifs);

            bool normalizeDpi = Math.Abs(bi.Dpi.X - 96) > 0.01 || Math.Abs(bi.Dpi.Y - 96) > 0.01;

            if (!compositeCursor && !normalizeDpi)
                return bi;

            if (!compositeCursor)
            {
                // DPI is metadata only — re-tag the pixels as 96 DPI with a raw copy (no render pass)
                var copied = TryCopyPixels(bi);
                if (copied != null)
                {
                    bi.Dispose();
                    return copied;
                }
            }

            using (bi)
            {
                using var rtb = new RenderTargetBitmap(bi.PixelSize, new Vector(96, 96));
                using (var ctx = rtb.CreateDrawingContext())
                {
                    ctx.DrawImage(bi, new Rect(0, 0, bi.PixelSize.Width, bi.PixelSize.Height));

                    if (compositeCursor)
                    {
                        using var curfs = File.OpenRead(_cursorFilePath);
                        using var wcursor = new Bitmap(curfs);
                        ctx.DrawImage(wcursor, new Rect(wcursor.Size), _cursorPosition.ToRect());
                    }
                }

                // a RenderTargetBitmap is not a readable bitmap — CreateScaledBitmap (obscure cache)
                // throws "invalid source bitmap type" on it — so copy the pixels out into a plain
                // (readable) bitmap, falling back to a PNG round-trip if the copy is unsupported.
                var copied = TryCopyPixels(rtb);
                if (copied != null)
                    return copied;

                using var ms = new MemoryStream();
                rtb.Save(ms, PngBitmapEncoderOptions.Default);
                ms.Position = 0;
                return new Bitmap(ms);
            }
        }

        /// <summary>Raw-copies a bitmap's pixels into a readable 96-DPI bitmap, avoiding a render
        /// pass / PNG round-trip. The raw-data Bitmap constructor is used (not a WriteableBitmap)
        /// because it produces an immutable bitmap — the only kind Skia's CreateScaledBitmap (the
        /// pixelate obscure cache) accepts. Returns null if the source does not support
        /// CopyPixels.</summary>
        private static Bitmap TryCopyPixels(Bitmap source)
        {
            if (source.Format == null)
                return null;

            var format = source.Format.Value;
            var size = source.PixelSize;
            var stride = (size.Width * format.BitsPerPixel + 7) / 8;
            var buffer = Marshal.AllocHGlobal(stride * size.Height);
            try
            {
                source.CopyPixels(new PixelRect(size), buffer, stride * size.Height, stride);
                return new Bitmap(format, AlphaFormat.Premul, buffer, size, new Vector(96, 96), stride);
            }
            catch (NotSupportedException)
            {
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        /// <summary>
        /// Draws one <see cref="ObscureMode.Blur"/> shape by blurring a copy of the source pixels
        /// under it. Only the shape's neighborhood is blurred — a whole-image gaussian would cost
        /// several passes over a 4K screenshot per cache rebuild — and the cut-out is padded by the
        /// blur reach so the rim the kernel darkens against the transparent outside lands beyond
        /// the geometry clip. Returns false when the source pixels cannot be read back.
        /// </summary>
        private double FeatherAspect()
        {
            var crop = Crop.IsEmptyRect() ? new PixelRect(0, 0, BitmapPixelWidth, BitmapPixelHeight) : Crop;
            var ratio = ((Right - Left) / crop.Width) / ((Bottom - Top) / crop.Height);
            return double.IsFinite(ratio) && ratio > 0 ? ratio : 1;
        }

        private bool TryDrawBlurred(DrawingContext ctx, Bitmap source, ObscuredShape shape, int pixelW, int pixelH)
        {
            if (source.Format is not { BitsPerPixel: 32 })
                return false;

            var format = source.Format.Value;
            var sigma = shape.BlurRadius > 0 ? shape.BlurRadius : 8;
            var region = ShapeRegion(shape, pixelW, pixelH, (int)Math.Ceiling(sigma * 3) + 1);
            if (region.Width <= 0 || region.Height <= 0)
                return true; // entirely off-image: nothing to obscure, but not a failure

            var stride = region.Width * 4;
            var pixels = new byte[stride * region.Height];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                source.CopyPixels(region, handle.AddrOfPinnedObject(), pixels.Length, stride);
            }
            catch (NotSupportedException)
            {
                return false;
            }
            finally
            {
                handle.Free();
            }

            BoxBlur.Blur3(pixels, region.Width, region.Height, sigma, 4);
            if (BlurFeather.TryCreate(shape, _imageObscuredFeatherAspect, out var feather))
                feather.Apply(pixels, region);

            handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                // the raw-data constructor copies the buffer, so the pin ends with this scope
                using var blurred = new Bitmap(format, AlphaFormat.Premul, handle.AddrOfPinnedObject(), region.Size,
                                               new Vector(96, 96), stride);
                using (ctx.PushGeometryClip(ShapeToGeometry(shape)))
                    ctx.DrawImage(blurred, region.ToRect());
            }
            finally
            {
                handle.Free();
            }

            return true;
        }

        /// <summary>Shape bounds in image pixel space, inflated by <paramref name="pad"/> and
        /// clamped to the image.</summary>
        private static PixelRect ShapeRegion(ObscuredShape shape, int pixelW, int pixelH, int pad)
        {
            var bounds = RegionShape.BoundsOf(ShapePoints(shape));
            var minX = bounds.Left; var maxX = bounds.Right;
            var minY = bounds.Top; var maxY = bounds.Bottom;

            // clamp before narrowing: the points are unvalidated doubles and may sit far outside
            // int range (a NaN survives the clamp and narrows to 0, giving an empty region)
            var x0 = (int)Math.Clamp(Math.Floor(minX) - pad, 0, pixelW);
            var y0 = (int)Math.Clamp(Math.Floor(minY) - pad, 0, pixelH);
            var x1 = (int)Math.Clamp(Math.Ceiling(maxX) + pad, 0, pixelW);
            var y1 = (int)Math.Clamp(Math.Ceiling(maxY) + pad, 0, pixelH);

            return new PixelRect(x0, y0, x1 - x0, y1 - y0);
        }

        private void DrawObscureFallback(DrawingContext ctx, Bitmap mosaic, Rect full, ObscuredShape shape, int pixelW, int pixelH)
        {
            using (ctx.PushGeometryClip(ShapeToGeometry(shape)))
            {
                // A zero feather or the normal Mosaic mode follows the old exact path. If
                // Gaussian readback failed, preserve the Blur user's selected edge on its
                // existing mosaic fallback without changing the Mosaic tool itself.
                if (shape.Mode == ObscureMode.Blur &&
                    BlurFeather.TryCreate(shape, _imageObscuredFeatherAspect, out var feather))
                {
                    var region = ShapeRegion(shape, pixelW, pixelH, 0);
                    if (region.Width <= 0 || region.Height <= 0) return;
                    using var mask = feather.CreateOpacityMask(region);
                    var brush = new ImageBrush(mask) { Stretch = Stretch.Fill };
                    using (ctx.PushOpacityMask(brush, region.ToRect()))
                        ctx.DrawImage(mosaic, full);
                }
                else ctx.DrawImage(mosaic, full);
            }
        }

        private static Bitmap CopyReadable(RenderTargetBitmap source)
        {
            var copied = TryCopyPixels(source);
            if (copied != null) return copied;
            using var data = new MemoryStream();
            source.Save(data, PngBitmapEncoderOptions.Default);
            data.Position = 0;
            return new Bitmap(data);
        }

        private bool UpdateObscureCache()
        {
            if (_imageSource == null) UpdateImageCache();

            if (_obscuredShapes?.Any() != true)
            {
                _imageObscured = null;
                return false;
            }

            _imageObscuredFeatherAspect = FeatherAspect();
            var pixelW = _imageSource.PixelSize.Width;
            var pixelH = _imageSource.PixelSize.Height;
            var full = new Rect(0, 0, pixelW, pixelH);
            var prior = new List<(Point[] Points, bool Polygon)>();
            var priorSolids = new List<ObscuredShape>();
            var protectedSolids = new HashSet<ObscuredShape>();
            double blurScale = 0;
            Bitmap blurCache = null;
            bool containsSource = false;
            var obscured = new RenderTargetBitmap(new PixelSize(pixelW, pixelH), new Vector(96, 96));
            foreach (var o in _obscuredShapes)
            {
                var points = ShapePoints(o);
                bool polygon = HasPolygon(o);
                bool overlap = prior.Any(p => ShapesOverlap(points, p.Points, polygon || p.Polygon));
                // A mosaic samples its complete grid cells; a prior mask can touch the sampled
                // cell even when the new clipped shape does not overlap its visible geometry.
                // Never reintroduce raw pixels from that earlier concealed neighbor.
                if (!overlap && o.Mode == ObscureMode.Mosaic && prior.Count > 0)
                {
                    var sample = MosaicPixelAverage.AlignRegion(ShapeRegion(o, pixelW, pixelH, 0), pixelW, pixelH,
                        MosaicPixelAverage.BlockSize(o.BlurRadius, pixelW, pixelH)).ToRect();
                    if (sample.Width > 0 && sample.Height > 0)
                    {
                        var sampleCorners = new[] { sample.TopLeft, sample.TopRight, sample.BottomRight, sample.BottomLeft };
                        overlap = prior.Any(p => ShapesOverlap(sampleCorners, p.Points, polygon || p.Polygon));
                    }
                }
                // Polygon effects may meet a prior mask within the Gaussian sampling pad
                // without the visible contours intersecting. Sample the already obscured
                // composite in that case, preserving the legacy Rect-only pipeline otherwise.
                if (!overlap && o.Mode == ObscureMode.Blur && prior.Count > 0 &&
                    (polygon || prior.Any(p => p.Polygon)))
                {
                    var sigma = o.BlurRadius > 0 ? o.BlurRadius : 8;
                    var sample = ShapeRegion(o, pixelW, pixelH, (int)Math.Ceiling(sigma * 3) + 1).ToRect();
                    overlap = prior.Any(p => RegionShape.PolygonsIntersect(RegionShape.Rectangle(sample).Vertices, p.Points));
                }
                if (o.Mode != ObscureMode.Solid)
                {
                    foreach (var solid in priorSolids)
                        if (ShapesOverlap(points, ShapePoints(solid), polygon || HasPolygon(solid)))
                            protectedSolids.Add(solid);
                }
                else
                {
                    priorSolids.Add(o);
                }
                Bitmap source = _imageSource;
                Bitmap composite = null;
                // Later effects read the already-obscured pixels under their overlapping
                // area, rather than reintroducing a weaker image of the raw source. Retain the
                // original cheap source/cache path for non-overlapping shapes.
                if (overlap && o.Mode != ObscureMode.Solid)
                {
                    if (containsSource)
                        composite = CopyReadable(obscured);
                    else
                    {
                        using var combined = new RenderTargetBitmap(new PixelSize(pixelW, pixelH), new Vector(96, 96));
                        using (var ctx = combined.CreateDrawingContext())
                        {
                            ctx.DrawImage(_imageSource, full);
                            ctx.DrawImage(obscured, full);
                        }
                        composite = CopyReadable(combined);
                    }
                    source = composite;
                }

                Bitmap mosaic = null;
                PixelRect mosaicRegion = default;
                bool transparent = false;
                bool exactMosaic = o.Mode == ObscureMode.Mosaic &&
                    MosaicPixelAverage.TryCreate(source, ShapeRegion(o, pixelW, pixelH, 0), o.BlurRadius,
                        out mosaic, out mosaicRegion, out transparent);
                if (exactMosaic && transparent && !containsSource)
                {
                    // Source-over would reveal the original through the new average and make
                    // alpha too opaque. Promote only this cache, keeping the opaque path intact.
                    var combined = new RenderTargetBitmap(new PixelSize(pixelW, pixelH), new Vector(96, 96));
                    using (var ctx = combined.CreateDrawingContext())
                    {
                        ctx.DrawImage(_imageSource, full);
                        if (prior.Count > 0) ctx.DrawImage(obscured, full);
                    }
                    obscured.Dispose();
                    obscured = combined;
                    containsSource = true;
                }

                using (var ctx = obscured.CreateDrawingContext(clear: prior.Count == 0 && !containsSource))
                using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                {
                    if (o.Mode == ObscureMode.Solid)
                    {
                        using (ctx.PushGeometryClip(ShapeToGeometry(o)))
                            ctx.DrawRectangle(Brushes.Black, null, full);
                    }
                    else if (exactMosaic)
                    {
                        if (mosaic != null)
                            using (ctx.PushGeometryClip(ShapeToGeometry(o)))
                            using (ctx.PushRenderOptions(new RenderOptions {
                                BitmapBlendingMode = containsSource ? BitmapBlendingMode.Source : BitmapBlendingMode.SourceOver,
                                BitmapInterpolationMode = BitmapInterpolationMode.None }))
                                ctx.DrawImage(mosaic, mosaicRegion.ToRect());
                    }
                    else if (o.Mode != ObscureMode.Blur || !TryDrawBlurred(ctx, source, o, pixelW, pixelH))
                    {
                        // When blur read-back is unavailable, the old mosaic fallback remains.
                        // A composite has a different sampling source, so never reuse raw-source
                        // cached pixels for this one.
                        var sc = o.BlurRadius > 0 ? 1 / o.BlurRadius : 0.125;
                        var scaledSize = new PixelSize(Math.Max(1, (int)Math.Round(pixelW * sc)),
                                                       Math.Max(1, (int)Math.Round(pixelH * sc)));
                        if (composite != null)
                        {
                            using var temporary = source.CreateScaledBitmap(scaledSize, BitmapInterpolationMode.LowQuality);
                            DrawObscureFallback(ctx, temporary, full, o, pixelW, pixelH);
                        }
                        else
                        {
                            if (sc != blurScale || blurCache == null)
                            {
                                blurScale = sc;
                                blurCache?.Dispose();
                                blurCache = source.CreateScaledBitmap(scaledSize, BitmapInterpolationMode.LowQuality);
                            }
                            DrawObscureFallback(ctx, blurCache, full, o, pixelW, pixelH);
                        }
                    }
                }
                mosaic?.Dispose();
                composite?.Dispose();
                prior.Add((points, polygon));
            }

            // Blackout is absolute, even if a later blur/mosaic straddles its boundary:
            // a sampled average must never introduce visible source-colored pixels inside it.
            // Do not repaint unaffected solid edges: preserve their previous antialias coverage.
            if (protectedSolids.Count > 0)
                using (var ctx = obscured.CreateDrawingContext(clear: false))
                foreach (var o in protectedSolids)
                    using (ctx.PushGeometryClip(ShapeToGeometry(o)))
                        ctx.DrawRectangle(Brushes.Black, null, full);

            blurCache?.Dispose();

            // this overlay is drawn over the image every frame it renders; a live RenderTargetBitmap
            // is a surface-backed image (slower to draw repeatedly, and it pins a full GPU surface),
            // so copy the pixels out into an immutable bitmap and release the surface.
            _imageObscuredContainsSource = containsSource;
            var copied = TryCopyPixels(obscured);
            if (copied != null)
            {
                obscured.Dispose();
                _imageObscured = copied;
            }
            else
            {
                _imageObscured = obscured;
            }

            return true;
        }
    }
}
