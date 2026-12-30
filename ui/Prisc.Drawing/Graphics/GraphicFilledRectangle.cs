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
        // The coverage painted when cutting a raster region is document content, not an
        // annotation. Retain it in the serialized rectangle for history/export and compatibility
        // with earlier builds, while never offering handles or a selectable layer row.
        private bool _regionCover;
        private Point[] _regionCoverPolygon;
        [Transient] private Point[] _regionCoverGeometryKey;
        [Transient] private Geometry _regionCoverGeometry;
        public bool IsRegionCover => _regionCover;

        public override bool IsSelected
        {
            get => !_regionCover && base.IsSelected;
            set => base.IsSelected = !_regionCover && value;
        }

        internal static GraphicFilledRectangle CreateRegionCover(Color color, Rect bounds, RegionShape polygon = null) =>
            new GraphicFilledRectangle(color, bounds) { _regionCover = true,
                _regionCoverPolygon = polygon?.IsPolygon == true ? System.Linq.Enumerable.ToArray(polygon.Vertices) : null };


        internal override bool Contains(Point point) =>
            _regionCover && _regionCoverPolygon is { Length: >= 3 }
                ? RegionShape.Contains(_regionCoverPolygon, point)
                : base.Contains(point);

        internal override int MakeHitTest(Point point, DpiScale uiscale) =>
            _regionCover ? -1 : base.MakeHitTest(point, uiscale);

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
            if (_regionCover && _regionCoverPolygon is { Length: >= 3 })
            {
                // Coverage matches raster extraction's pixel-center selection, including a
                // concave boundary. The original source is never edited.
                if (!ReferenceEquals(_regionCoverGeometryKey, _regionCoverPolygon))
                {
                    _regionCoverGeometryKey = _regionCoverPolygon;
                    _regionCoverGeometry = RegionShape.TryPolygon(_regionCoverPolygon, out var shape)
                        ? RegionCapture.PolygonPixelGeometry(shape, UnrotatedBounds) : null;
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
