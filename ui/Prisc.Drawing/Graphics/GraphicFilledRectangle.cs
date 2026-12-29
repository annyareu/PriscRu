using System;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    // no Stroke/DashStyle skills: this type has no stroke, only a fill (LineWidth is fixed at 0).
    [GraphicDesc("Filled Rectangle", Skills = Skill.Color | Skill.Angle | Skill.Radius)]
    public class GraphicFilledRectangle : GraphicRectangle
    {
        // The coverage painted when cutting a raster region is document content, not an
        // annotation. Retain it in the serialized rectangle for history/export and compatibility
        // with earlier builds, while never offering handles or a selectable layer row.
        private bool _regionCover;
        public bool IsRegionCover => _regionCover;

        public override bool IsSelected
        {
            get => !_regionCover && base.IsSelected;
            set => base.IsSelected = !_regionCover && value;
        }

        internal static GraphicFilledRectangle CreateRegionCover(Color color, Rect bounds) =>
            new GraphicFilledRectangle(color, bounds) { _regionCover = true };

        internal override int MakeHitTest(Point point, DpiScale uiscale) =>
            _regionCover ? -1 : base.MakeHitTest(point, uiscale);

        protected GraphicFilledRectangle()
        { }

        public GraphicFilledRectangle(Color objectColor, Rect unrotatedBounds, double angle = 0)
            : base(objectColor, 0, unrotatedBounds, angle, false)
        { }

        // PORT NOTE (RenderResources): fill brush only — bounds/hit-test inherit GraphicRectangle's
        // cached ComputeBounds unchanged.
        internal override void DrawRectangle(DrawingContext drawingContext)
        {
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
