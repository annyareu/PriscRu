using System;
using Avalonia;
using Avalonia.Input;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    /// <summary>A rectangular region of visible artwork, not a selection of document objects.</summary>
    internal sealed class ToolImageRegion : ToolBase
    {
        private Rect? _original;
        private int _part = ImageRegionMarquee.Outside;
        private bool _pressed;
        internal bool IsAdjusting => _pressed && _original.HasValue;

        public ToolImageRegion() : base(() => CursorResources.Rect, SnapMode.Diagonal) { }

        protected override void OnMouseDownImpl(DrawingCanvas canvas, Point pt)
        {
            _pressed = true;
            _part = Hit(canvas, pt);
            _original = _part == ImageRegionMarquee.Outside ? null : canvas.ImageRegion;
            if (!_original.HasValue)
                canvas.SetImageRegion(null, false);
            SetCursor(canvas);
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            if (!_pressed)
            {
                _part = Hit(canvas, s.Position);
                SetCursor(canvas);
            }
            else if (canvas.IsMouseCaptured)
            {
                if (_original is { } original)
                {
                    var artwork = canvas.GraphicsList.ContentBounds;
                    if (RegionCapture.ClipToArtwork(original, artwork) is { } clipped
                        && RegionCapture.ClipToArtwork(artwork, artwork) is { } limits)
                        canvas.SetImageRegion(Edit(clipped, limits, s.Position - LastMouseDownPt, _part), true);
                }
                else
                    base.OnMouseMove(canvas, s); // Shift constrains a new rectangle, not a move or handle drag.
            }
        }

        protected override void OnMouseMoveImpl(DrawingCanvas canvas, Point pt) =>
            canvas.SetImageRegion(RegionCapture.ClipToArtwork(
                HelperFunctions.CreateRectSafe(LastMouseDownPt.X, LastMouseDownPt.Y, pt.X, pt.Y),
                canvas.GraphicsList.ContentBounds), false);

        private static int Hit(DrawingCanvas canvas, Point pt) => canvas.ImageRegionReady
            ? canvas.ImageRegionOutline.HitPart(pt, canvas.CanvasUiElementScale) : ImageRegionMarquee.Outside;

        // Work from the press snapshot, never the previous rounded sample. Edges stop one pixel
        // before the opposite edge rather than flipping. Only whole pixels go into the PNG.
        private static Rect Edit(Rect r, Rect limits, Vector drag, int part)
        {
            double dx = Math.Round(drag.X), dy = Math.Round(drag.Y);
            if (part == ImageRegionMarquee.Body)
                return r.Translate(new Vector(Math.Clamp(dx, limits.Left - r.Left, limits.Right - r.Right),
                    Math.Clamp(dy, limits.Top - r.Top, limits.Bottom - r.Bottom)));
            double l = r.Left, t = r.Top, b = r.Bottom, right = r.Right;
            if (part is 1 or 7 or 8) l = Math.Clamp(l + dx, limits.Left, right - 1);
            if (part is 3 or 4 or 5) right = Math.Clamp(right + dx, l + 1, limits.Right);
            if (part is 1 or 2 or 3) t = Math.Clamp(t + dy, limits.Top, b - 1);
            if (part is 5 or 6 or 7) b = Math.Clamp(b + dy, t + 1, limits.Bottom);
            return new Rect(l, t, right - l, b - t);
        }

        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            if (!_pressed) return; // ignored release after Escape/capture loss
            if (!canvas.IsMouseCaptured) { AbortOperation(canvas); SetCursor(canvas); return; }
            OnMouseMove(canvas, s);
            _pressed = false;
            _original = null;
            canvas.ReleaseMouseCapture();
            canvas.SetImageRegion(canvas.ImageRegion, true);
            _part = Hit(canvas, s.Position);
            SetCursor(canvas);
        }

        public override void AbortOperation(DrawingCanvas canvas)
        {
            var restore = _original;
            _pressed = false;
            _original = null;
            _part = ImageRegionMarquee.Outside;
            canvas.SetImageRegion(restore, restore.HasValue);
        }

        public override void CommitPending(DrawingCanvas canvas)
        {
            if (_pressed && canvas.IsToolDragActive) canvas.EndPendingImageRegionDrag();
            _original = null; // switching tools or undo/redo discards all transient chrome
            AbortOperation(canvas);
        }

        public override void OnMouseLeave(DrawingCanvas canvas)
        {
            if (!_pressed) { _part = ImageRegionMarquee.Outside; SetCursor(canvas); }
        }

        public override void SetCursor(DrawingCanvas canvas) => canvas.Cursor = _part switch
        {
            ImageRegionMarquee.Body => CursorResources.Move,
            > 0 when canvas.ImageRegionOutline is { } outline => outline.GetHandleCursor(_part),
            _ => CursorFn()
        };
    }
}
