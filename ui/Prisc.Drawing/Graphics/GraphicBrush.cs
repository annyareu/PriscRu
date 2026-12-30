using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Ink;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    /// <summary>
    /// A freehand brush stroke. What is persisted is the raw pointer input — the samples, local to
    /// <see cref="Origin"/>, each with its time — and nothing else: the ink is a filled outline
    /// that <see cref="FreehandStroke"/> rebuilds from them, a pure function, so what you saw while
    /// drawing is exactly what gets saved and a lift never changes the stroke. The outline is local
    /// to the origin, so Move is a translation of the origin and the geometry survives it. There
    /// are normally no handles: the selection chrome is a dashed marquee. Double-clicking an
    /// existing stroke enables a transient transform frame; its persisted affine transform moves
    /// the finished outline without rewriting the timed samples or recomputing pressure.
    ///
    /// The outline is kept by a <see cref="FreehandStrokeBuilder"/> that only redoes the few points
    /// at the tip per pointer event, whether the stroke is being drawn or was just loaded (a cold
    /// rebuild is the same builder fed everything at once), and is drawn as its two pieces: the
    /// settled chunks and the tail. Cache slots: Geometry = the tail, SecondaryGeometry = the
    /// settled group, both local to Origin; a null Geometry slot means "ask the builder again".
    /// </summary>
    [GraphicDesc("Brush Stroke", Skills = Skill.Color | Skill.Stroke)]
    public class GraphicBrush : GraphicBase
    {
        /// <summary>One raw pointer sample, relative to <see cref="Origin"/>, with its time in
        /// milliseconds since the stroke began. Raw on purpose: smoothing and pressure are recomputed
        /// from these by <see cref="FreehandStroke"/>, so the live stroke and the saved stroke are
        /// the same function of the same input.</summary>
        public record struct Sample(Point P, double T)
        {
            // Pins both ends of a Shift segment when the brush's centreline smooths adjacent
            // freehand samples. Ordinary strokes keep their original P/T-only JSON contract.
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
            public bool StraightEnd { get; init; }
        }

        /// <summary>The mouse-down point; the samples are offsets from it.</summary>
        public Point Origin
        {
            get => _origin;
            set => Set(ref _origin, value);
        }

        /// <summary>The persisted samples — the live array, edit it in place and raise. While the
        /// brush tool is still drawing this stroke they lag the ones being collected, which only
        /// <see cref="GetSamples"/> / <see cref="SampleCount"/> see until <see cref="EndStroke"/>.</summary>
        public Sample[] Samples
        {
            get => _samples;
            set
            {
                _building = null;
                _stroke = null;
                Set(ref _samples, value ?? Array.Empty<Sample>());
            }
        }

        // Artistic is zero: old session, history and clipboard payloads without this field
        // rebuild exactly as before. The mode belongs to each stroke, not to the current tool.
        private BrushInkStyle _inkStyle;
        public BrushInkStyle InkStyle => _inkStyle;
        public override bool DropShadowEffect
        {
            get => _inkStyle != BrushInkStyle.Solid && base.DropShadowEffect;
            set => base.DropShadowEffect = value;
        }

        public override Color ObjectColor
        {
            get
            {
                var color = base.ObjectColor;
                return _inkStyle == BrushInkStyle.Solid ? Color.FromRgb(color.R, color.G, color.B) : color;
            }
            set => base.ObjectColor = value;
        }

        private Point _origin;
        private Sample[] _samples = Array.Empty<Sample>();
        // Identity defaults preserve all existing session, history and clipboard strokes.
        private double _strokeScaleX = 1, _strokeScaleY = 1, _strokeAngle;
        [Transient] private bool _transformEditing;
        [Transient] private Geometry _worldOutline;
        [Transient] private Geometry _worldOutlineLocal;
        [Transient] private Matrix _worldOutlineTransform;

        private static double ValidScale(double value) => double.IsFinite(value) && value > 0 ? Math.Clamp(value, 0.001, 1000) : 1;
        private static double ValidAngle(double value) => double.IsFinite(value) ? ((value % 360 + 540) % 360) - 180 : 0;
        internal double StrokeScaleX => ValidScale(_strokeScaleX);
        internal double StrokeScaleY => ValidScale(_strokeScaleY);
        internal double StrokeAngle => ValidAngle(_strokeAngle);
        internal bool HasStrokeTransform => StrokeScaleX != 1 || StrokeScaleY != 1 || StrokeAngle != 0;
        internal Matrix StrokeOrientation => Matrix.CreateRotation(StrokeAngle * Math.PI / 180) * Matrix.CreateTranslation(_origin.X, _origin.Y);
        internal Matrix StrokeTransform => Matrix.CreateScale(StrokeScaleX, StrokeScaleY) * StrokeOrientation;
        internal bool TransformEditing => _transformEditing && ShowsHandles && !Hidden;

        public override bool IsSelected
        {
            get => base.IsSelected;
            set { if (!value) EndTransformEditing(); base.IsSelected = value; }
        }
        public override bool Locked
        {
            get => base.Locked;
            set { if (value) EndTransformEditing(); base.Locked = value; }
        }
        public override bool Hidden
        {
            get => base.Hidden;
            set { if (value) EndTransformEditing(); base.Hidden = value; }
        }

        internal void EndTransformEditing(bool notify = true)
        {
            if (!_transformEditing) return;
            _transformEditing = false;
            if (notify) OnPropertyChanged(nameof(TransformEditing));
        }

        internal override void Activate(DrawingCanvas canvas)
        {
            if (Locked || Hidden || SampleCount == 0) return;
            canvas.UnselectAllExcept(this);
            IsSelected = true;
            _transformEditing = !_transformEditing;
            OnPropertyChanged(nameof(TransformEditing));
        }

        private void SetStrokeTransform(Point origin, double sx, double sy, double angle)
        {
            if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y)) return;
            sx = ValidScale(sx); sy = ValidScale(sy); angle = ValidAngle(angle);
            if (origin == _origin && sx == StrokeScaleX && sy == StrokeScaleY && angle == StrokeAngle) return;
            _origin = origin; _strokeScaleX = sx; _strokeScaleY = sy; _strokeAngle = angle;
            // Single cache/view notification; the pointer gesture commits one undo step.
            OnPropertyChanged(nameof(StrokeTransform));
        }

        // not persisted by GraphicsSerializer: the stroke being drawn grows here (amortized
        // appends) and is published to _samples once by EndStroke, so a long stroke is not
        // reallocated per sample. Only the brush tool adds samples, and nothing commits history
        // mid-drag, so the persisted array lagging the live one is never observed.
        [Transient] private List<Sample> _building;

        // the incremental outline (see the class doc); dropped whenever the samples are replaced
        // rather than appended to, and compacted to its geometries once the stroke is finished
        [Transient] private IInkOutline _stroke;

        // the hover outline: the stroke's pieces unioned, so chunk seams and self-crossings are not
        // outlined. A path-op over the whole stroke, so it is kept for the stroke it was made from.
        [Transient] private Geometry _hoverOutline;
        [Transient] private IInkOutline _hoverOutlineStroke;
        [Transient] private int _hoverOutlineSamples;

        protected GraphicBrush() // serializer constructor
        { }

        public GraphicBrush(DrawingCanvas canvas, Point origin)
            : this(canvas.ObjectColor, canvas.LineWidth, origin, canvas.NewBrushStyle)
        { }

        public GraphicBrush(Color objectColor, double lineWidth, Point origin, BrushInkStyle style = BrushInkStyle.Artistic)
            : base(objectColor, lineWidth, style != BrushInkStyle.Solid)
        {
            _inkStyle = style;
            _origin = origin;
            _samples = new[] { new Sample(default, 0) };
        }

        /// <summary>
        /// perfect-freehand size per unit of stroke width. With thinning 0.5 the ink runs from
        /// 0.5·size (at speed) to 1.5·size (at rest), so at 3 a fast stroke is 1.5·LineWidth, a slow
        /// one 4.5·LineWidth and a click dots 3·LineWidth across. It was 2, which put a quick stroke
        /// at exactly LineWidth: since most of a hand-drawn line is quick, the brush read noticeably
        /// thinner than a shape outlined at the same width.
        /// </summary>
        internal const double SizePerLineWidth = 3;

        /// <summary>The perfect-freehand size: <see cref="SizePerLineWidth"/> times the stroke width.</summary>
        internal virtual double Size => Math.Max(1, SizePerLineWidth * LineWidth);

        /// <summary>A fresh, empty outline for the current <see cref="Size"/>: the ink's shape.</summary>
        internal virtual IInkOutline CreateOutline() => new FreehandStrokeBuilder(Size, _inkStyle == BrushInkStyle.Solid);

        internal int SampleCount => _building?.Count ?? _samples.Length;

        internal ReadOnlySpan<Sample> GetSamples() =>
            _building != null ? CollectionsMarshal.AsSpan(_building) : _samples;

        internal override void DeclarePropertyEffects(Dictionary<string, InvalidationAspects> map)
        {
            base.DeclarePropertyEffects(map);
            map[nameof(Origin)] = InvalidationAspects.Bounds; // the outline is local: only where it sits changes
            map[nameof(Samples)] = InvalidationAspects.Bounds | InvalidationAspects.Geometry;
            map[nameof(StrokeTransform)] = InvalidationAspects.Bounds;
            map[nameof(TransformEditing)] = InvalidationAspects.None;
        }

        // the geometry is local to the origin, so a translation stales nothing (see Move)
        internal override InvalidationAspects TranslationAspects => InvalidationAspects.None;

        // ---- capture API (ToolBrush) ----------------------------------------------------------

        /// <summary>
        /// Appends a pointer sample (canvas coordinates, milliseconds since the stroke began).
        /// A sample closer than <paramref name="dedupeDistance"/> to the previous one is dropped —
        /// sub-pixel jitter adds points, not shape — and time never runs backwards. True when a
        /// sample was added. A caller adding several per pointer event passes
        /// <paramref name="notify"/> false and raises once with <see cref="NotifySamplesChanged"/>:
        /// every raise is a cache clear plus the collection funnel, and one per event is enough.
        /// </summary>
        internal bool AddSample(Point canvasPoint, double tMs, double dedupeDistance, bool notify = true)
        {
            var building = _building ??= new List<Sample>(_samples);
            var local = new Point(canvasPoint.X - _origin.X, canvasPoint.Y - _origin.Y);

            if (building.Count > 0)
            {
                var last = building[building.Count - 1];
                if (GraphicLine.Distance(local, last.P) < dedupeDistance)
                    return false;
                if (tMs < last.T)
                    tMs = last.T;
            }

            building.Add(new Sample(local, tMs));
            if (notify)
                NotifySamplesChanged();
            return true;
        }

        /// <summary>Updates the one live endpoint after an untouched sample prefix. The
        /// builders never settle the last sample, so changing only its location can reuse
        /// every settled chunk. Going back to the anchor removes the temporary endpoint.</summary>
        internal bool SetSegmentTip(int prefixCount, Point point, double time, double dedupe)
        {
            var samples = _building ??= new List<Sample>(_samples);
            var local = new Point(point.X - Origin.X, point.Y - Origin.Y);
            if (GraphicLine.Distance(local, samples[prefixCount - 1].P) < dedupe)
            {
                if (samples.Count == prefixCount)
                    return false;
                samples.RemoveAt(prefixCount);
                _stroke = null; // the preceding sample is the live tip again
            }
            else
            {
                var tip = new Sample(local, Math.Max(samples[prefixCount - 1].T, time)) { StraightEnd = true };
                if (samples.Count == prefixCount)
                    samples.Add(tip);
                else
                {
                    if (GraphicLine.Distance(local, samples[prefixCount].P) < dedupe)
                        return false;
                    samples[prefixCount] = tip;
                    _stroke?.InvalidateTip();
                }
            }
            _hoverOutline = null;
            return true;
        }

        /// <summary>Raises for samples appended with <c>notify: false</c>.</summary>
        internal void NotifySamplesChanged() => OnPropertyChanged(nameof(Samples));

        /// <summary>Publishes the collected samples as the persisted array. The outline is the
        /// same function of the same points, so the cached geometry stays — no rebuild, and
        /// nothing on screen changes. The builder keeps only its geometries from here (a finished
        /// stroke's builder is a cache).</summary>
        internal void EndStroke()
        {
            if (_building == null)
                return;

            _samples = _building.ToArray();
            _building = null;
            // The final move can replace a live tip before its next paint. A compacted
            // builder cannot regenerate that stale tip: cold-rebuild on the next draw instead.
            if (_stroke?.Tail != null && _stroke.SampleCount == _samples.Length)
                _stroke.Compact();
            else
                _stroke = null;
        }

        // ---- explicit transform handles -------------------------------------------------------

        internal override int HandleCount => TransformEditing ? 9 : 0;

        private Rect LocalInkBounds => SampleCount == 0
            ? new Rect(-Size / 2, -Size / 2, Size, Size) : GetOutline().Bounds;

        private static Point FramePoint(Rect r, int handle) => handle switch
        {
            1 => r.TopLeft, 2 => new Point(r.Center.X, r.Top), 3 => r.TopRight,
            4 => new Point(r.Right, r.Center.Y), 5 => r.BottomRight,
            6 => new Point(r.Center.X, r.Bottom), 7 => r.BottomLeft,
            8 => new Point(r.Left, r.Center.Y), _ => r.Center,
        };

        internal override Point GetHandle(int handleNumber, DpiScale uiscale)
        {
            var r = LocalInkBounds;
            if (handleNumber == 9)
            {
                // Rotation knob is 32 canvas UI units outside the right edge, never itself scaled.
                var local = new Point(r.Right + 32 * uiscale.DpiScaleX / StrokeScaleX, r.Center.Y);
                return local * StrokeTransform;
            }
            return FramePoint(r, handleNumber) * StrokeTransform;
        }

        internal override Cursor GetHandleCursor(int handleNumber)
        {
            if (handleNumber < 1 || handleNumber > 9) return HelperFunctions.DefaultCursor;
            if (handleNumber == 9) return CursorResources.Rotate;
            int cursor = (int)Math.Floor((45 * handleNumber + StrokeAngle + 272.5) / 5);
            return CursorResources.GetResizeCursor((cursor % 36 + 36) % 36);
        }

        internal sealed record TransformDrag(int Handle, Rect Local, Point Grab, Point Pressed,
            Point Anchor, Point AnchorWorld, Point CenterWorld, double X, double Y, double Angle);

        internal TransformDrag BeginTransformDrag(int handle, Point pressed, DpiScale dpi)
        {
            if (!TransformEditing || handle is < 1 or > 9) return null;
            var r = LocalInkBounds;
            if (r.Width <= 1e-8 || r.Height <= 1e-8) return null;
            var anchor = handle == 9 ? r.Center : FramePoint(r, (handle + 3) % 8 + 1);
            return new TransformDrag(handle, r, GetHandle(handle, dpi), pressed, anchor,
                anchor * StrokeTransform, r.Center * StrokeTransform, StrokeScaleX, StrokeScaleY, StrokeAngle);
        }

        internal void MoveTransformTo(Point point, TransformDrag drag, KeyModifiers modifiers)
        {
            if (drag == null || Locked || Hidden || !TransformEditing) return;
            bool shift = (modifiers & KeyModifiers.Shift) != 0;
            if (drag.Handle == 9)
            {
                double Phase(Point p) => Math.Atan2(p.Y - drag.CenterWorld.Y, p.X - drag.CenterWorld.X) * 180 / Math.PI;
                double angle = drag.Angle + Phase(point) - Phase(drag.Pressed);
                if (shift) angle = Math.Round(angle / 15) * 15;
                var centerOffset = drag.Local.Center * (Matrix.CreateScale(drag.X, drag.Y) * Matrix.CreateRotation(angle * Math.PI / 180));
                SetStrokeTransform(drag.CenterWorld - new Vector(centerOffset.X, centerOffset.Y), drag.X, drag.Y, angle);
                return;
            }

            // Use the original local frame and opposite anchor throughout the entire drag. Correct
            // for pressing anywhere inside the knob rather than teleporting it to the cursor.
            var desiredWorld = point - (drag.Pressed - drag.Grab);
            var displacement = desiredWorld - drag.AnchorWorld;
            var oriented = new Point(displacement.X, displacement.Y) * Matrix.CreateRotation(-drag.Angle * Math.PI / 180);
            var delta = FramePoint(drag.Local, drag.Handle) - drag.Anchor;
            double sx = drag.X, sy = drag.Y;
            double minX = Math.Min(1000, Math.Max(0.001, 1 / drag.Local.Width));
            double minY = Math.Min(1000, Math.Max(0.001, 1 / drag.Local.Height));
            if (shift && drag.Handle is 1 or 3 or 5 or 7)
            {
                double ix = delta.X * drag.X, iy = delta.Y * drag.Y;
                double factor = (oriented.X * ix + oriented.Y * iy) / (ix * ix + iy * iy);
                var upper = Math.Min(1000 / drag.X, 1000 / drag.Y);
                var lower = Math.Min(upper, Math.Max(minX / drag.X, minY / drag.Y));
                factor = Math.Clamp(factor, lower, upper);
                sx *= factor; sy *= factor;
            }
            else
            {
                if (Math.Abs(delta.X) > 1e-8) sx = Math.Clamp(oriented.X / delta.X, minX, 1000);
                if (Math.Abs(delta.Y) > 1e-8) sy = Math.Clamp(oriented.Y / delta.Y, minY, 1000);
            }
            var offset = drag.Anchor * (Matrix.CreateScale(sx, sy) * Matrix.CreateRotation(drag.Angle * Math.PI / 180));
            SetStrokeTransform(drag.AnchorWorld - new Vector(offset.X, offset.Y), sx, sy, drag.Angle);
        }

        internal override void MoveHandleTo(Point point, int handleNumber)
        {
            var dpi = new DpiScale(1, 1);
            MoveTransformTo(point, BeginTransformDrag(handleNumber, GetHandle(handleNumber, dpi), dpi), KeyModifiers.None);
        }

        // ---- hit testing ----------------------------------------------------------------------

        private Point ToLocal(Point point) => HasStrokeTransform
            ? point * StrokeTransform.Invert() : new Point(point.X - _origin.X, point.Y - _origin.Y);

        internal override bool Contains(Point point) => GetOutline().FillContains(ToLocal(point));

        // The ink itself, plus the same canvas-sized margin so shrinking or stretching the
        // object doesn't make a huge or unclickably narrow selection tolerance.
        internal override int MakeHitTest(Point point, DpiScale uiscale)
        {
            if (TransformEditing)
                for (int i = 1; i <= HandleCount; i++)
                    if (GetHandleRectangle(i, uiscale).Contains(point)) return i;
            var local = ToLocal(point);
            var stroke = GetOutline();
            var hitPen = RenderResources.GetPen(Colors.Black, 8 * uiscale.DpiScaleX);
            if (stroke.FillContains(local) || (HasStrokeTransform
                ? WorldOutline().StrokeContains(hitPen, point) : stroke.StrokeContains(hitPen, local)))
                return 0;
            return -1;
        }

        // PORT NOTE (_translating fast path): pure translation offsets the cached bounds once and
        // — because the outline is local to the origin — clears nothing (TranslationAspects).
        internal override void Move(double deltaX, double deltaY)
        {
            _translating = true;
            try
            {
                _origin = new Point(_origin.X + deltaX, _origin.Y + deltaY);
                RenderCache.TranslateCachedBounds(deltaX, deltaY);
                OnPropertyChanged();
            }
            finally
            {
                _translating = false;
            }
        }

        internal override void OnFieldsRestored(IReadOnlyCollection<string> changedJsonNames)
        {
            base.OnFieldsRestored(changedJsonNames);
            if (changedJsonNames.Contains("samples"))
            {
                _building = null;
                _stroke = null;
            }
        }

        internal override void TrimTransientCaches()
        {
            base.TrimTransientCaches();
            _stroke = null;
            _worldOutline = _worldOutlineLocal = null;
        }

        // ---- geometry / rendering -------------------------------------------------------------

        /// <summary>
        /// The outline, current for the samples: the builder is fed what was appended since it
        /// last looked (everything, cold), and a stroke width change or a samples replacement
        /// starts a new one. Fills the cache slots as a side effect, like any lazy geometry.
        /// </summary>
        internal IInkOutline GetOutline()
        {
            if (RenderCache.Geometry != null && _stroke != null)
                return _stroke;

            var samples = GetSamples();
            if (_stroke == null || _stroke.Size != Size || !_stroke.CanAppend(samples.Length))
                _stroke = CreateOutline();

            _stroke.Update(samples);
            RenderCache.Geometry = _stroke.Tail;
            RenderCache.SecondaryGeometry = _stroke.Settled;
            return _stroke;
        }

        /// <summary><see cref="GetOutline"/> as the brush's own builder, for what needs its
        /// incremental internals (tests). Only for a plain brush stroke.</summary>
        internal FreehandStrokeBuilder GetStroke() => (FreehandStrokeBuilder)GetOutline();

        protected override Rect ComputeBounds()
        {
            if (SampleCount == 0)
            {
                // nothing to outline (a damaged document): the nominal footprint around the origin
                var size = Size;
                return new Rect(_origin.X - size / 2, _origin.Y - size / 2, size, size);
            }

            if (HasStrokeTransform) return WorldOutline().Bounds;
            return GetOutline().Bounds.Translate(new Vector(_origin.X, _origin.Y));
        }

        internal override void DrawObject(DrawingContext ctx)
        {
            if (SampleCount == 0)
                return;

            var stroke = GetOutline();
            using (ctx.PushTransform(StrokeTransform))
            {
                if (stroke.Settled == null)
                {
                    ctx.DrawGeometry(RenderResources.GetBrush(ObjectColor), null, stroke.Tail);
                }
                else if (ObjectColor.A == 255)
                {
                    ctx.DrawGeometry(RenderResources.GetBrush(ObjectColor), null, stroke.Settled);
                    ctx.DrawGeometry(RenderResources.GetBrush(ObjectColor), null, stroke.Tail);
                }
                else
                {
                    // the tail overlaps the settled chunks (see FreehandStrokeBuilder): translucent
                    // ink is painted opaque into one layer over the stroke's bounds, masked to the
                    // ink's alpha, so the overlap does not show through darker. (PushOpacity is
                    // not a layer by default — it scales each draw's paint — and its layer form
                    // has no bounds; the mask form is a bounded layer.)
                    var opaque = RenderResources.GetBrush(Color.FromRgb(ObjectColor.R, ObjectColor.G, ObjectColor.B));
                    var mask = RenderResources.GetBrush(Color.FromArgb(ObjectColor.A, 255, 255, 255));
                    using (ctx.PushOpacityMask(mask, stroke.Bounds.Inflate(1)))
                    {
                        ctx.DrawGeometry(opaque, null, stroke.Settled);
                        ctx.DrawGeometry(opaque, null, stroke.Tail);
                    }
                }
            }
        }

        private Geometry LocalOutline()
        {
            var stroke = GetOutline();
            if (_hoverOutline == null || _hoverOutlineStroke != stroke || _hoverOutlineSamples != stroke.SampleCount)
            {
                _hoverOutline = new CombinedGeometry(GeometryCombineMode.Union, stroke.Settled ?? stroke.Tail, stroke.Tail);
                _hoverOutlineStroke = stroke;
                _hoverOutlineSamples = stroke.SampleCount;
            }

            return _hoverOutline;
        }

        private Geometry WorldOutline()
        {
            var local = LocalOutline();
            var matrix = StrokeTransform;
            if (_worldOutline == null || !ReferenceEquals(_worldOutlineLocal, local) || _worldOutlineTransform != matrix)
            {
                _worldOutline = local.Clone();
                _worldOutline.Transform = new MatrixTransform(matrix);
                _worldOutlineLocal = local;
                _worldOutlineTransform = matrix;
            }
            return _worldOutline;
        }

        internal override void DrawHoverOutline(DrawingContext ctx, IPen pen)
        {
            if (SampleCount == 0) return;
            if (HasStrokeTransform) ctx.DrawGeometry(null, pen, WorldOutline());
            else using (ctx.PushTransform(Matrix.CreateTranslation(_origin.X, _origin.Y)))
                ctx.DrawGeometry(null, pen, LocalOutline());
        }

        internal override void Draw(DrawingContext ctx, DpiScale uiscale)
        {
            if (HasEraseMask) DrawMasked(ctx, () => DrawObject(ctx));
            else DrawObject(ctx);

            if (TransformEditing)
            {
                var r = LocalInkBounds;
                // Scale the frame coordinates, not its chrome pen or the knob sizes.
                var scaled = new Rect(r.Left * StrokeScaleX, r.Top * StrokeScaleY,
                    r.Width * StrokeScaleX, r.Height * StrokeScaleY);
                using (ctx.PushTransform(StrokeOrientation))
                    DrawDashedBorder(ctx, scaled, uiscale.DpiScaleX);
                DrawTrackers(ctx, uiscale);
            }
            else if (ShowsHandles)
                DrawDashedBorder(ctx, Bounds.Inflate(2 * uiscale.DpiScaleX), uiscale.DpiScaleX);
        }
    }
}
