using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    /// <summary>
    /// A tapered arrow; the look lives in <see cref="ArrowShape"/>, shared with the numeric step
    /// badge's pointer.
    ///
    /// Cache slots: SecondaryGeometry = head (the fill sentinel), TertiaryGeometry = shaft (null
    /// when the arrow is too short to have one). Both clear with the Geometry aspect.
    /// RenderCache.Geometry stays reserved for the inherited full-line Contains corridor.
    /// </summary>
    [GraphicDesc("Arrow", Skills = Skill.Stroke | Skill.Color | Skill.DashStyle | Skill.Shadow | Skill.ArrowHead | Skill.ArrowHeadSize)]
    public class GraphicArrow : GraphicLine
    {
        private ArrowHeadStyle _headStyle;
        private double _headSizePercent = ArrowHeadSizing.DefaultPercent;
        [Transient] private double _straightShaftWidth;

        public double HeadSizePercent
        {
            // The field deserializer bypasses setters. Normalize on read too.
            get => ArrowHeadSizing.Normalize(_headSizePercent);
            set => Set(ref _headSizePercent, ArrowHeadSizing.Normalize(value));
        }

        public ArrowHeadStyle HeadStyle
        {
            get => _headStyle;
            set => Set(ref _headStyle, value);
        }

        protected GraphicArrow()
        { }

        public GraphicArrow(Color objectColor, double lineWidth, Point start, Point end)
            : base(objectColor, lineWidth, start, end)
        { }

        protected override Rect ComputeBounds()
        {
            GetParts(out var shaft, out var head);
            if (HeadStyle == ArrowHeadStyle.Open)
                return base.ComputeBounds().Union(head.GetRenderBounds(OpenHeadPen(default)));
            if (HeadStyle == ArrowHeadStyle.StraightFilled)
                return shaft == null ? head.Bounds : head.Bounds.Union(shaft.GetRenderBounds(StraightShaftPen(default)));
            return ArrowShape.GetBounds(shaft, head, LineWidth, StrokeDash);
        }

        internal override void DrawObject(DrawingContext ctx)
        {
            GetParts(out var shaft, out var head);
            if (HeadStyle == ArrowHeadStyle.Open)
            {
                base.DrawObject(ctx);
                ctx.DrawGeometry(null, OpenHeadPen(ObjectColor), head);
                return;
            }
            if (HeadStyle == ArrowHeadStyle.StraightFilled)
            {
                if (shaft != null) ctx.DrawGeometry(null, StraightShaftPen(ObjectColor), shaft);
                ctx.DrawGeometry(RenderResources.GetBrush(ObjectColor), null, head);
                return;
            }
            ArrowShape.Draw(ctx, shaft, head, ObjectColor, LineWidth, StrokeDash);
        }

        internal override void DrawHoverOutline(DrawingContext ctx, IPen pen)
        {
            GetParts(out var shaft, out var head);
            if (HeadStyle == ArrowHeadStyle.Open)
            {
                base.DrawHoverOutline(ctx, pen);
                ctx.DrawGeometry(null, pen, head);
                return;
            }
            if (HeadStyle == ArrowHeadStyle.StraightFilled)
            {
                if (shaft != null) ctx.DrawGeometry(null, pen, shaft);
                ctx.DrawGeometry(null, pen, head);
                return;
            }
            ArrowShape.DrawOutline(ctx, shaft, head, StrokeDash != null, pen);
        }

        // Preserve the historical single-arrow hit corridor. The new variants additionally
        // respond to clicks on their visible arrowhead, including the open head's two strokes.
        internal override bool Contains(Point point)
        {
            if (HeadStyle == ArrowHeadStyle.StraightFilled)
            {
                GetParts(out _, out var uniformHead);
                var pen = RenderResources.GetPen(Colors.Black, System.Math.Max(_straightShaftWidth, 8),
                    lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                // A very short arrow may have a deliberately capped shaft. Its pointer corridor
                // follows the actual width, not the much larger requested nominal stroke.
                return GetLineGeometry().StrokeContains(pen, point) || uniformHead.FillContains(point)
                    || uniformHead.StrokeContains(pen, point);
            }
            if (base.Contains(point)) return true;
            if (HeadStyle == ArrowHeadStyle.Tapered && HeadSizePercent == ArrowHeadSizing.DefaultPercent)
                return false; // exact historical single-arrow selection at its default
            GetParts(out _, out var head);
            var hitPen = RenderResources.GetPen(Colors.Black, System.Math.Max(LineWidth, 8),
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            return head.StrokeContains(hitPen, point) || (HeadStyle != ArrowHeadStyle.Open && head.FillContains(point));
        }

        private IPen OpenHeadPen(Color color) => RenderResources.GetPen(color, LineWidth,
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        private IPen StraightShaftPen(Color color) => RenderResources.GetPen(color, _straightShaftWidth, StrokeDash, PenLineCap.Round);

        private void GetParts(out Geometry shaft, out Geometry head)
        {
            shaft = RenderCache.TertiaryGeometry;
            head = RenderCache.SecondaryGeometry;
            if (head != null)
                return;

            Point? control = TryGetControlPoint(out var c) ? c : null;
            double scale = HeadSizePercent / 100;
            if (HeadStyle == ArrowHeadStyle.StraightFilled)
                ArrowShape.BuildStraightFilled(LineStart, LineEnd, control, LineWidth, StrokeDash, out shaft, out head, out _straightShaftWidth, scale);
            else if (HeadStyle == ArrowHeadStyle.DoubleEnded)
                ArrowShape.BuildDouble(LineStart, LineEnd, control, LineWidth, StrokeDash != null, out shaft, out head, scale);
            else if (HeadStyle == ArrowHeadStyle.Open)
                ArrowShape.BuildOpen(LineStart, LineEnd, control, LineWidth, out shaft, out head, scale);
            else
                ArrowShape.Build(LineStart, LineEnd, control, LineWidth, StrokeDash != null, out shaft, out head, headScale: scale);

            RenderCache.TertiaryGeometry = shaft;
            RenderCache.SecondaryGeometry = head;
        }
    }
}
