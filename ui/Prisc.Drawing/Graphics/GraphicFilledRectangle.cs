using System;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    // no Stroke/DashStyle skills: this type has no stroke, only a fill (LineWidth is fixed at 0).
    [GraphicDesc("Filled Rectangle", Skills = Skill.Color | Skill.Angle | Skill.Radius | Skill.FillOpacity)]
    public class GraphicFilledRectangle : GraphicRectangle
    {
        // A cut creates ordinary document content with a special origin/coverage role.
        // Old projects never persisted an unlock for this formerly unselectable fill:
        // absent regionCoverUnlocked therefore means locked, without a destructive migration.
        private bool _regionCover;
        private bool _regionCoverUnlocked;
        private Point[] _regionCoverPolygon;
        private Rect? _regionCoverReferenceBounds;
        [Transient] private Point[] _regionCoverGeometryKey;
        [Transient] private Rect _regionCoverGeometryBoundsKey;
        [Transient] private Rect? _regionCoverGeometryFrameKey;
        [Transient] private Geometry _regionCoverGeometry;
        public bool IsRegionCover => _regionCover;
        public bool IsPolygonRegionCover => _regionCover && _regionCoverPolygon is { Length: >= 3 };

        public override bool Locked
        {
            get => _regionCover ? !_regionCoverUnlocked : base.Locked;
            set
            {
                if (!_regionCover) { base.Locked = value; return; }
                if (value && base.IsSelected) base.IsSelected = false;
                Set(ref _regionCoverUnlocked, !value, nameof(Locked));
            }
        }

        public override bool IsSelected
        {
            get => (!_regionCover || !Locked) && base.IsSelected;
            set => base.IsSelected = (!_regionCover || !Locked) && value;
        }

        internal static GraphicFilledRectangle CreateRegionCover(Color color, Rect bounds, RegionShape polygon = null)
        {
            var result = new GraphicFilledRectangle(color, bounds) { _regionCover = true,
                _regionCoverPolygon = polygon?.IsPolygon == true ? System.Linq.Enumerable.ToArray(polygon.Vertices) : null };
            // Capture the original bitmap's *pixel-aligned* rectangle, not just the polygon's
            // floating-point bounding box. Initial and legacy-unmodified renders stay exact.
            if (result.IsPolygonRegionCover) result._regionCoverReferenceBounds = result.UnrotatedBounds;
            return result;
        }

        // Lazily anchor a legacy polygon on its first explicit transform. The stored absolute
        // vertices are retained; they are mapped affinely into the current unrotated rectangle.
        private void EnsurePolygonFrame()
        {
            if (IsPolygonRegionCover && !_regionCoverReferenceBounds.HasValue)
                Set(ref _regionCoverReferenceBounds, UnrotatedBounds, nameof(IsPolygonRegionCover));
        }

        private Point[] PolygonInCurrentFrame()
        {
            Rect current = UnrotatedBounds;
            if (_regionCoverReferenceBounds is not { } original || original == current ||
                original.Width <= 0 || original.Height <= 0)
                return _regionCoverPolygon;
            var mapped = new Point[_regionCoverPolygon.Length];
            for (int i = 0; i < mapped.Length; i++)
            {
                Point p = _regionCoverPolygon[i];
                mapped[i] = new Point(current.X + (p.X - original.X) * current.Width / original.Width,
                    current.Y + (p.Y - original.Y) * current.Height / original.Height);
            }
            return mapped;
        }

        internal override bool Contains(Point point) =>
            IsPolygonRegionCover
                ? RegionShape.Contains(PolygonInCurrentFrame(), UnapplyRotation(point))
                : base.Contains(point);

        internal override int MakeHitTest(Point point, DpiScale uiscale) =>
            _regionCover && Locked ? -1 : base.MakeHitTest(point, uiscale);

        internal override void Move(double deltaX, double deltaY)
        {
            if (_regionCover && Locked) return;
            if (_regionCover && deltaX == 0 && deltaY == 0) return;
            EnsurePolygonFrame();
            base.Move(deltaX, deltaY);
        }

        internal override void MoveHandleTo(Point point, int handleNumber)
        {
            if (_regionCover && Locked) return;
            if (IsPolygonRegionCover)
            {
                EnsurePolygonFrame();
                if (handleNumber is >= 1 and <= 8)
                {
                    // Unlike an ordinary rectangle, a concave cut cannot be silently turned
                    // inside out by crossing the opposite handle. Keep a positive frame.
                    var local = UnapplyRotation(point);
                    if (handleNumber is 1 or 7 or 8) local = new Point(Math.Min(local.X, Right - 1), local.Y);
                    if (handleNumber is 3 or 4 or 5) local = new Point(Math.Max(local.X, Left + 1), local.Y);
                    if (handleNumber is 1 or 2 or 3) local = new Point(local.X, Math.Min(local.Y, Bottom - 1));
                    if (handleNumber is 5 or 6 or 7) local = new Point(local.X, Math.Max(local.Y, Top + 1));
                    point = ApplyRotation(local);
                }
            }
            base.MoveHandleTo(point, handleNumber);
        }

        /// <summary>A direct view of the existing fill alpha, not another opacity multiplier.</summary>
        public double FillOpacityPercent
        {
            get => Math.Round(ObjectColor.A * 100d / 255d);
            set
            {
                if (!Double.IsFinite(value))
                    return;
                var c = ObjectColor;
                ObjectColor = Color.FromArgb((byte)Math.Round(Math.Clamp(value, 0, 100) * 255 / 100), c.R, c.G, c.B);
            }
        }

        public override Color ObjectColor
        {
            get => base.ObjectColor;
            set
            {
                if (_regionCover && Locked) return;
                var oldAlpha = base.ObjectColor.A;
                base.ObjectColor = value;
                if (oldAlpha != value.A)
                    OnPropertyChanged(nameof(FillOpacityPercent));
            }
        }

        protected GraphicFilledRectangle()
        { }

        public GraphicFilledRectangle(Color objectColor, Rect unrotatedBounds, double angle = 0)
            : base(objectColor, 0, unrotatedBounds, angle, false)
        { }

        // PORT NOTE (RenderResources): fill brush only — bounds/hit-test inherit GraphicRectangle's
        // cached ComputeBounds unchanged.
        internal override void DrawRectangle(DrawingContext drawingContext)
        {
            if (IsPolygonRegionCover)
            {
                // Coverage uses the same pixel-centre rasterization as extraction. Regenerate
                // only when the vertices or transformed frame actually change.
                Rect bounds = UnrotatedBounds;
                if (!ReferenceEquals(_regionCoverGeometryKey, _regionCoverPolygon) ||
                    _regionCoverGeometryBoundsKey != bounds ||
                    _regionCoverGeometryFrameKey != _regionCoverReferenceBounds)
                {
                    _regionCoverGeometryKey = _regionCoverPolygon;
                    _regionCoverGeometryBoundsKey = bounds;
                    _regionCoverGeometryFrameKey = _regionCoverReferenceBounds;
                    _regionCoverGeometry = RegionShape.TryPolygon(PolygonInCurrentFrame(), out var shape)
                        ? RegionCapture.PolygonPixelGeometry(shape, bounds) : null;
                }
                if (_regionCoverGeometry != null)
                    drawingContext.DrawGeometry(RenderResources.GetBrush(ObjectColor), null, _regionCoverGeometry);
                return;
            }
            var rect = new Rect(UnrotatedBounds.Left,
                                UnrotatedBounds.Top,
                                Math.Max(1, UnrotatedBounds.Right - UnrotatedBounds.Left),
                                Math.Max(1, UnrotatedBounds.Bottom - UnrotatedBounds.Top));
            var radius = ClampCornerRadius(rect);

            drawingContext.DrawRectangle(
                RenderResources.GetBrush(ObjectColor),
                null,
                rect,
                radius, radius);
        }
    }
}
