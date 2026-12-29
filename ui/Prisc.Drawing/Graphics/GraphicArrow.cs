using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    /// <summary>The head and shaft appearance of an arrow. Zero is the historical tapered arrow;
    /// sessions and clipboard payloads written before this enum existed keep their appearance.</summary>
    public enum ArrowHeadStyle
    {
        Tapered,
        Open,
        DoubleEnded,
    }

    /// <summary>
    /// A tapered arrow; the look lives in <see cref="ArrowShape"/>, shared with the numeric step
    /// badge's pointer.
    ///
    /// Cache slots: SecondaryGeometry = head (the fill sentinel), TertiaryGeometry = shaft (null
    /// when the arrow is too short to have one). Both clear with the Geometry aspect.
    /// RenderCache.Geometry stays reserved for the inherited full-line Contains corridor.
    /// </summary>
    [GraphicDesc("Arrow", Skills = Skill.Stroke | Skill.Color | Skill.DashStyle | Skill.Shadow)]
    public class GraphicArrow : GraphicLine
    {
        private ArrowHeadStyle _headStyle;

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
            ArrowShape.DrawOutline(ctx, shaft, head, StrokeDash != null, pen);
        }

        // Preserve the historical single-arrow hit corridor. The new variants additionally
        // respond to clicks on their visible arrowhead, including the open head's two strokes.
        internal override bool Contains(Point point)
        {
            if (base.Contains(point))
                return true;
            if (HeadStyle is not (ArrowHeadStyle.Open or ArrowHeadStyle.DoubleEnded))
                return false;

            GetParts(out _, out var head);
            var hitPen = RenderResources.GetPen(Colors.Black, System.Math.Max(LineWidth, 8),
                lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            return head.StrokeContains(hitPen, point)
                || (HeadStyle == ArrowHeadStyle.DoubleEnded && head.FillContains(point));
        }

        private IPen OpenHeadPen(Color color) => RenderResources.GetPen(color, LineWidth,
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        private void GetParts(out Geometry shaft, out Geometry head)
        {
            shaft = RenderCache.TertiaryGeometry;
            head = RenderCache.SecondaryGeometry;
            if (head != null)
                return;

            Point? control = TryGetControlPoint(out var c) ? c : null;
            if (HeadStyle == ArrowHeadStyle.DoubleEnded)
                ArrowShape.BuildDouble(LineStart, LineEnd, control, LineWidth, StrokeDash != null, out shaft, out head);
            else if (HeadStyle == ArrowHeadStyle.Open)
                ArrowShape.BuildOpen(LineStart, LineEnd, control, LineWidth, out shaft, out head);
            else
                ArrowShape.Build(LineStart, LineEnd, control, LineWidth, StrokeDash != null, out shaft, out head);

            RenderCache.TertiaryGeometry = shaft;
            RenderCache.SecondaryGeometry = head;
        }
    }
}
