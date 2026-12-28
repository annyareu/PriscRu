using System;
using Avalonia;
using Avalonia.Input;

namespace Prisc.Drawing.Tools
{
    /// <summary>A rectangular region of visible artwork, not a selection of document objects.</summary>
    internal sealed class ToolImageRegion : ToolBase
    {
        public ToolImageRegion() : base(() => CursorResources.Rect, SnapMode.Diagonal) { }

        protected override void OnMouseDownImpl(DrawingCanvas canvas, Point pt) =>
            canvas.SetImageRegion(null, false);

        protected override void OnMouseMoveImpl(DrawingCanvas canvas, Point pt)
        {
            var drag = new Rect(Math.Min(LastMouseDownPt.X, pt.X), Math.Min(LastMouseDownPt.Y, pt.Y),
                Math.Abs(pt.X - LastMouseDownPt.X), Math.Abs(pt.Y - LastMouseDownPt.Y));
            canvas.SetImageRegion(RegionCapture.ClipToArtwork(drag, canvas.GraphicsList.ContentBounds), false);
        }

        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            // Unlike one-shot drawing tools, remain in this tool after release until the
            // user explicitly chooses Copy/Cut or cancels/replaces the region.
            if (canvas.IsMouseCaptured)
            {
                OnMouseMove(canvas, s);
                canvas.ReleaseMouseCapture();
                canvas.SetImageRegion(canvas.ImageRegion, true);
            }
            else
                AbortOperation(canvas);
        }

        public override void AbortOperation(DrawingCanvas canvas) => canvas.SetImageRegion(null, false);

        // A tool switch or Undo/Redo must not leave the transient marquee or its controls behind.
        public override void CommitPending(DrawingCanvas canvas) => AbortOperation(canvas);
    }
}
