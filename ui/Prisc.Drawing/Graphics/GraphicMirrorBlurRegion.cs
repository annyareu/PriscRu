using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics;

// Only the share helper can see the live frame. This thin outline is the presenter's
// locator. It never pretends that the local desktop pixels have been filtered.
[GraphicDesc("Share blur region", Skills = Skill.None)]
public sealed class GraphicMirrorBlurRegion : GraphicRectangle
{
    private GraphicMirrorBlurRegion() { }
    public GraphicMirrorBlurRegion(Rect bounds) : base(Colors.Gray, 1, bounds, 0, false) { }
    internal override int HandleCount => 8; // native mirror scissor is axis aligned
    internal override void DrawRectangle(DrawingContext ctx)
    {
        ctx.DrawRectangle(null, new Pen(Brushes.Gray, 1, Avalonia.Media.DashStyle.Dash), UnrotatedBounds);
    }
}
