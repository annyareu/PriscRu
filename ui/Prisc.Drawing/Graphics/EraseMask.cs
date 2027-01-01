using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    // One immutable, object-local erase stroke. Width is the brush diameter in units at
    // capture; RefWidth/Height define the object's local coordinate frame at capture.
    public sealed record EraseStroke(Point[] Points, double Width, double RefWidth, double RefHeight,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool Square = false,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] double BrushAngle = 0);

    internal static class EraseMask
    {
        internal readonly record struct Frame(Matrix FromLocal, double Width, double Height)
        {
            public Point ToLocal(Point point) => point * FromLocal.Invert();
            public double SquareAngle
            {
                get
                {
                    var x = ToLocal(new Point(1,0)) - ToLocal(default);
                    return Math.Atan2(x.Y,x.X);
                }
            }
            public Matrix ForStroke(EraseStroke stroke) =>
                Matrix.CreateScale(Width / stroke.RefWidth, Height / stroke.RefHeight) * FromLocal;
        }

        // Intentionally explicit allow-list. A screenshot, inserted bitmap, embedded redaction,
        // cut-region cover, text, note, number and other special objects are NOT partial targets.
        internal static bool SupportsOriginalPartial(GraphicBase g) => g is GraphicBrush ||
            g.GetType() == typeof(GraphicLine) || g.GetType() == typeof(GraphicArrow) || g is GraphicPolyline ||
            g.GetType() == typeof(GraphicRectangle) || g.GetType() == typeof(GraphicEllipse) ||
            g is GraphicFilledRectangle { IsRegionCover: false };

        internal static bool CanDeleteAnnotation(GraphicBase g) => SupportsOriginalPartial(g) ||
            g.GetType() == typeof(GraphicPath) || g.GetType() == typeof(GraphicText) ||
            g.GetType() == typeof(GraphicStickyNote) || g.GetType() == typeof(GraphicCount) ||
            g.GetType() == typeof(GraphicMeasure);

        // A mask in a saved file remains renderable independently of the currently chosen tool mode.
        internal static bool Supports(GraphicBase g) => SupportsOriginalPartial(g) ||
            g is GraphicImage { IsOriginalSessionImage: false } ||
            g is GraphicText || g is GraphicPath || g is GraphicMeasure;

        internal static bool CanMaskOverlay(GraphicBase g) => g != null && !g.Hidden && !g.Locked &&
            Supports(g) && g is not GraphicSelectionRectangle &&
            g is not GraphicImage { ObscuredShapes.Length: > 0 }; // effect-local mask module is separate

        internal static Frame GetFrame(GraphicBase g)
        {
            if (g is GraphicBrush brush)
                return new Frame(brush.StrokeOrientation, brush.StrokeScaleX, brush.StrokeScaleY);
            if (g is GraphicLine line)
            {
                var delta = line.LineEnd - line.LineStart;
                var len = Math.Max(0.01, Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y));
                return new Frame(Matrix.CreateRotation(Math.Atan2(delta.Y, delta.X)) *
                    Matrix.CreateTranslation(line.LineStart.X, line.LineStart.Y), len, len);
            }
            if (g is GraphicPath or GraphicPolyline)
            {
                var bounds = g.Bounds;
                return new Frame(Matrix.CreateTranslation(bounds.Left, bounds.Top),
                    Math.Max(0.01, bounds.Width), Math.Max(0.01, bounds.Height));
            }
            if (g is GraphicRectangle rectangle)
            {
                var b = rectangle.UnrotatedBounds;
                var transform = Matrix.CreateTranslation(b.Left, b.Top);
                if (g is GraphicImage image)
                    transform *= MatrixHelper.ScaleAt(image.FlipX, image.FlipY, rectangle.CenterOfRotation);
                return new Frame(transform * MatrixHelper.Rotation(rectangle.Angle, rectangle.CenterOfRotation),
                    Math.Max(0.01, b.Width), Math.Max(0.01, b.Height));
            }
            throw new InvalidOperationException("Unsupported erasure object");
        }

        internal static Geometry BuildHoles(Frame frame, EraseStroke[] strokes)
        {
            // Nonzero union: overlapping strokes stay erased, rather than punching a second
            // hole back into the first. Each path is widened once in its capture frame.
            Geometry result = null;
            foreach (var stroke in strokes)
            {
                if (stroke?.Points is not { Length: > 0 } points ||
                    !Double.IsFinite(stroke.Width) || stroke.Width <= 0 ||
                    !Double.IsFinite(stroke.RefWidth) || !Double.IsFinite(stroke.RefHeight) ||
                    stroke.RefWidth <= 0 || stroke.RefHeight <= 0)
                    continue;
                Geometry local;
                if (stroke.Square)
                    local = SquareSweep(points, stroke.Width, stroke.BrushAngle);
                else if (points.Length == 1)
                    local = new EllipseGeometry(new Rect(points[0] - new Vector(stroke.Width/2, stroke.Width/2), new Size(stroke.Width, stroke.Width)));
                else
                {
                    var path = new StreamGeometry();
                    using (var context = path.Open())
                    {
                        context.BeginFigure(points[0], false);
                        for (int i = 1; i < points.Length; i++) context.LineTo(points[i]);
                        context.EndFigure(false);
                    }
                    var pen = RenderResources.GetPen(Colors.Black, stroke.Width,
                        lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                    local = path.GetWidenedGeometry(pen);
                }
                local.Transform = new MatrixTransform(frame.ForStroke(stroke));
                result = result == null ? local : new CombinedGeometry(GeometryCombineMode.Union, result, local);
            }
            return result;
        }

        // The swept area of an axis-aligned square over a segment is the convex hull of
        // its eight endpoint corners. A rotated object stores the inverse orientation at
        // the time of erasing, so the brush stays canvas-aligned during the gesture.
        private static Geometry SquareSweep(Point[] points, double width, double angle)
        {
            if (!Double.IsFinite(angle)) angle = 0;
            var rotate = Matrix.CreateRotation(angle);
            double half = width / 2;
            var offsets = new[] { new Point(-half,-half),new Point(half,-half),
                new Point(half,half),new Point(-half,half) }.Select(p => p * rotate).ToArray();
            var all = new StreamGeometry();
            using var ctx=all.Open();
            ctx.SetFillRule(FillRule.NonZero);
            for (int i=0; i<Math.Max(1,points.Length-1); i++)
            {
                var a = points[i];
                var b = points[Math.Min(i+1,points.Length-1)];
                var cloud = offsets.Select(o => a+new Vector(o.X,o.Y))
                    .Concat(offsets.Select(o => b+new Vector(o.X,o.Y)))
                    .Distinct().OrderBy(p=>p.X).ThenBy(p=>p.Y).ToArray();
                var lower = new List<Point>();
                var upper = new List<Point>();
                static double Cross(Point a,Point b,Point c) =>
                    (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
                foreach(var p in cloud)
                {
                    while(lower.Count>=2 && Cross(lower[^2],lower[^1],p)<=0) lower.RemoveAt(lower.Count-1);
                    lower.Add(p);
                }
                foreach(var p in cloud.Reverse())
                {
                    while(upper.Count>=2 && Cross(upper[^2],upper[^1],p)<=0) upper.RemoveAt(upper.Count-1);
                    upper.Add(p);
                }
                var corners=lower.Take(lower.Count-1).Concat(upper.Take(upper.Count-1)).ToArray();
                if (corners.Length<3) continue;
                ctx.BeginFigure(corners[0],true);
                foreach(var p in corners.Skip(1)) ctx.LineTo(p);
                ctx.EndFigure(true);
            }
            return all;
        }
    }
}
