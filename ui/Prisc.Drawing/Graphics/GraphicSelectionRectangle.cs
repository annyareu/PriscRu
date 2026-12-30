using System;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    /// <summary>
    /// Selection Rectangle graphics object, used for group selection.
    /// Instance of this class should be created only for group selection
    /// and removed immediately after group selection finished.
    /// </summary>
    internal class GraphicSelectionRectangle : GraphicRectangle
    {
        public GraphicSelectionRectangle(Rect rect)
            : base(Colors.Black, 0, rect, 0, false)
        { }

        // PORT NOTE (RenderResources): marquee pens come from the process-wide cache; the
        // half-pixel snap and DPI-only (not zoom) scaling are preserved bug-for-bug.
        internal override void Draw(DrawingContext drawingContext, DpiScale uiscale)
        {
            var lineWidth = 1 * uiscale.DpiScaleX;
            Rect rect = Bounds;
            if (lineWidth == 1)
            {
                // if dpi 100% lets try to make this line sharp.
                // TODO: make this work at other DPI's
                // TODO: make this scale with the canvas zoom, not with dpi
                rect = new Rect(
                    Math.Round(Bounds.Left) - 0.5,
                    Math.Round(Bounds.Top) - 0.5,
                    Math.Round(Bounds.Width),
                    Math.Round(Bounds.Height)
                );
            }

            drawingContext.DrawRectangle(
                null,
                RenderResources.GetPen(Colors.White, lineWidth),
                rect);

            drawingContext.DrawRectangle(
                null,
                RenderResources.GetPen(Colors.Black, lineWidth, RenderResources.Dash4x4),
                rect);
        }
    }

    /// <summary>Editor-only chrome. Reuse the rectangle's eight existing resize trackers and
    /// directional cursors, without the annotation-only ninth rotation tracker.</summary>
    internal sealed class ImageRegionMarquee : GraphicSelectionRectangle
    {
        internal const int Outside = -1, Body = 0;
        internal RegionShape Shape { get; }
        internal override int HandleCount => Shape?.IsPolygon == true ? Shape.Vertices.Count : 8;
        protected override bool IsRotationTracker(int handleNum) => false;

        internal ImageRegionMarquee(RegionShape shape) : base(shape.Bounds) { Shape = shape; }
        internal override Point GetHandle(int number, DpiScale scale) =>
            Shape?.IsPolygon == true ? Shape.Vertices[number - 1] : base.GetHandle(number, scale);
        internal override Avalonia.Input.Cursor GetHandleCursor(int number) =>
            Shape?.IsPolygon == true ? CursorResources.Move : base.GetHandleCursor(number);
        internal override void Draw(DrawingContext context, DpiScale scale)
        {
            if (!Shape.IsPolygon) { base.Draw(context, scale); return; }
            var geometry = Shape.Geometry;
            context.DrawGeometry(null, RenderResources.GetPen(Colors.White, scale.DpiScaleX), geometry);
            context.DrawGeometry(null, RenderResources.GetPen(Colors.Black, scale.DpiScaleX, RenderResources.Dash4x4), geometry);
        }

        internal ImageRegionMarquee(Rect rect) : this(RegionShape.Rectangle(rect)) { }

        internal void DrawHandles(DrawingContext context, DpiScale scale) => DrawTrackers(context, scale);

        internal int HitPart(Point pt, DpiScale scale)
        {
            var r = UnrotatedBounds;
            if (Shape.IsPolygon)
            {
                int hit = Shape.Contains(pt) ? Body : Outside;
                double best = double.PositiveInfinity;
                for (int i = 1; i <= HandleCount; i++)
                {
                    if (!GetHandleRectangle(i, scale).Contains(pt)) continue;
                    var d = pt - GetHandle(i, scale);
                    var distance = d.X * d.X + d.Y * d.Y;
                    if (distance < best) { best = distance; hit = i; }
                }
                return hit;
            }
            // Keep a movable centre even when a tiny region's handles overlap.
            if (Math.Abs(pt.X - r.Center.X) < r.Width / 4 && Math.Abs(pt.Y - r.Center.Y) < r.Height / 4)
                return Body;
            int part = r.Contains(pt) ? Body : Outside;
            double nearest = double.PositiveInfinity;
            for (int i = 1; i <= HandleCount; i++)
            {
                if (!GetHandleRectangle(i, scale).Contains(pt)) continue;
                var d = pt - GetHandle(i, scale);
                var distance = d.X * d.X + d.Y * d.Y;
                if (distance < nearest) { nearest = distance; part = i; }
            }
            return part;
        }
    }
}
