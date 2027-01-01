using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    [GraphicDesc("Ellipse", Skills = Skill.Stroke | Skill.Color | Skill.Angle | Skill.DashStyle | Skill.Shadow | Skill.EllipseShape)]
    public class GraphicEllipse : GraphicRectangle
    {
        private EllipseForm _form;
        public EllipseForm Form
        {
            get => _form;
            set => Set(ref _form, Enum.IsDefined(value) ? value : EllipseForm.Full);
        }

        internal override void DeclarePropertyEffects(Dictionary<string, InvalidationAspects> map)
        {
            base.DeclarePropertyEffects(map);
            map[nameof(Form)] = InvalidationAspects.Geometry;
        }

        // Open path, no fill, no chord and no sector radii. Use the same inset and pen as the
        // existing ellipse. The existing rotation/resize handles keep the full ellipse frame.
        private Geometry OpenArc()
        {
            if (RenderCache.SecondaryGeometry != null) return RenderCache.SecondaryGeometry;
            var center = new Point((Left + Right) / 2, (Top + Bottom) / 2);
            var rx = Math.Max(0, (Math.Abs(Right - Left) - LineWidth) / 2);
            var ry = Math.Max(0, (Math.Abs(Bottom - Top) - LineWidth) / 2);
            var path = new StreamGeometry();
            if (rx > 0 && ry > 0)
            {
                using var ctx = path.Open();
                var start = Form == EllipseForm.HalfArc ? new Point(center.X - rx, center.Y) : new Point(center.X, center.Y - ry);
                ctx.BeginFigure(start, false);
                ctx.ArcTo(new Point(center.X + rx, center.Y), new Size(rx, ry), 0, false, SweepDirection.Clockwise);
                ctx.EndFigure(false);
            }
            return RenderCache.SecondaryGeometry = path;
        }

        protected GraphicEllipse()
        { }

        public GraphicEllipse(Color objectColor, double lineWidth, Rect rect, double angle = 0)
            : base(objectColor, lineWidth, rect, angle)
        { }

        // PORT NOTE (RenderResources): draw path never allocates a brush/pen — the pen thickness
        // matches the old `new Pen(new SolidColorBrush(ObjectColor), LineWidth)`.
        internal override void DrawRectangle(DrawingContext drawingContext)
        {
            if (Form != EllipseForm.Full)
            {
                drawingContext.DrawGeometry(null, RenderResources.GetPen(ObjectColor, LineWidth, StrokeDash), OpenArc());
                return;
            }
            Point center = new Point((Left + Right) / 2.0, (Top + Bottom) / 2.0);
            double radiusX = (Right - Left) / 2.0 - LineWidth / 2;
            double radiusY = (Bottom - Top) / 2.0 - LineWidth / 2;

            drawingContext.DrawEllipse(
                null,
                RenderResources.GetPen(ObjectColor, LineWidth, StrokeDash),
                center,
                radiusX,
                radiusY);
        }

        internal override void DrawHoverOutline(DrawingContext ctx, IPen pen)
        {
            if (Form != EllipseForm.Full)
            {
                using (ctx.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation))) ctx.DrawGeometry(null, pen, OpenArc());
                return;
            }
            var center = new Point((Left + Right) / 2.0, (Top + Bottom) / 2.0);
            using (ctx.PushTransform(MatrixHelper.Rotation(Angle, CenterOfRotation)))
                ctx.DrawEllipse(null, pen, center, (Right - Left) / 2.0, (Bottom - Top) / 2.0);
        }

        // PORT NOTE (ComputeBounds): closed-form rotated-ellipse AABB, moved verbatim from the old
        // Bounds override; the base cached getter now serves reads.
        protected override Rect ComputeBounds()
        {
            var a = (Right - Left) / 2; // one axis’s radius
            var b = (Bottom - Top) / 2; // the other axis’s radius
            var cos = Math.Cos(Angle * Math.PI / 180);
            var sin = Math.Sin(Angle * Math.PI / 180);
            var x = Math.Sqrt(a * a * cos * cos + b * b * sin * sin);
            var y = Math.Sqrt(a * a * sin * sin + b * b * cos * cos);
            return new Rect(
                (Left + Right) / 2.0 - x,
                (Top + Bottom) / 2.0 - y,
                2 * x,
                2 * y);
        }

        internal override bool Contains(Point point)
        {
            point = UnapplyRotation(point);
            if (Form != EllipseForm.Full)
                return OpenArc().StrokeContains(RenderResources.GetPen(Colors.Black, Math.Max(LineWidth, 4)), point);
            if (IsSelected)
                return UnrotatedBounds.Contains(point); // bounding-box hit rule while selected

            // Cache the EllipseGeometry (Geometry aspect) so per-event hover hit-tests are
            // allocation-free; it is rebuilt only when the shape/bounds change.
            var g = (EllipseGeometry)(RenderCache.Geometry ??= new EllipseGeometry(UnrotatedBounds));
            return g.FillContains(point) || g.StrokeContains(RenderResources.GetPen(Colors.Black, LineWidth), point);
        }
    }
}
