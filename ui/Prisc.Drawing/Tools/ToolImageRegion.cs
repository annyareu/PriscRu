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
        private readonly PolygonDraft _polygonDraft = new();
        private RegionShape _polygonOriginal;
        private Point _polygonPress;
        private bool _polygonClick;
        internal override bool HasPendingSelection => _polygonDraft.HasPending || _polygonOriginal != null || _polygonClick;
        internal bool IsAdjusting => (_pressed && _original.HasValue) || _polygonOriginal != null;

        public ToolImageRegion() : base(() => CursorResources.Rect, SnapMode.Diagonal) { }

        private static Point ClampToArtwork(DrawingCanvas canvas, Point point)
        {
            var r = canvas.GraphicsList.ContentBounds;
            return new Point(Math.Clamp(Math.Round(point.X), Math.Floor(r.Left), Math.Ceiling(r.Right)),
                Math.Clamp(Math.Round(point.Y), Math.Floor(r.Top), Math.Ceiling(r.Bottom)));
        }

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            if (!canvas.UsePolygonRegions) { base.OnMouseDown(canvas,s,clickCount); return; }
            if (!s.LeftPressed || canvas.GraphicsList.ContentBounds.Width < 1 ||
                canvas.GraphicsList.ContentBounds.Height < 1) return;
            _part = Hit(canvas, s.Position);
            if (!_polygonDraft.HasPending && _part != ImageRegionMarquee.Outside &&
                canvas.ImageRegionShape is { IsPolygon: true } ready)
            {
                _polygonOriginal = ready;
                _polygonPress = s.Position;
                canvas.CaptureMouse(s.Pointer);
                SetCursor(canvas);
                return;
            }

            // New contour: the previous completed region is transient and discarded.
            if (!_polygonDraft.HasPending)
            {
                canvas.UnselectAll();
                canvas.SetImageRegion(null,false);
            }
            _part = ImageRegionMarquee.Outside;
            _polygonClick = true;
            var pt = ClampToArtwork(canvas, s.Position);
            if (_polygonDraft.Click(pt, 9 * canvas.CanvasUiElementScale.DpiScaleX, clickCount, out var shape))
                canvas.SetImageRegionShape(shape, true);
            canvas.SetPolygonPreview(_polygonDraft);
            canvas.CaptureMouse(s.Pointer);
            SetCursor(canvas);
        }

        private void UpdatePolygon(DrawingCanvas canvas, Point pt)
        {
            if (_polygonOriginal is { } original && canvas.IsMouseCaptured)
            {
                var limits = canvas.GraphicsList.ContentBounds;
                var r = original.Bounds;
                var maxX = Math.Ceiling(limits.Right); var minX = Math.Floor(limits.Left);
                var maxY = Math.Ceiling(limits.Bottom); var minY = Math.Floor(limits.Top);
                if (r.Width > maxX - minX || r.Height > maxY - minY)
                    return; // document changed under a still-transient contour
                var delta = pt - _polygonPress;
                var dx = Math.Round(delta.X); var dy = Math.Round(delta.Y);
                var points = System.Linq.Enumerable.ToArray(original.Vertices);
                if (_part == ImageRegionMarquee.Body)
                {
                    dx = Math.Clamp(dx, minX-r.Left, maxX-r.Right);
                    dy = Math.Clamp(dy, minY-r.Top, maxY-r.Bottom);
                    for (int i = 0; i < points.Length; i++) points[i] += new Vector(dx,dy);
                }
                else if (_part > 0 && _part <= points.Length)
                {
                    points[_part-1] = ClampToArtwork(canvas, points[_part-1] + new Vector(dx,dy));
                }
                if (RegionShape.TryPolygon(points, out var changed))
                    canvas.SetImageRegionShape(changed,true); // invalid self-intersection leaves last valid contour
            }
            else if (_polygonDraft.HasPending)
            {
                _polygonDraft.Update(ClampToArtwork(canvas, pt));
                canvas.SetPolygonPreview(_polygonDraft);
            }
            else if (!_polygonClick)
            {
                _part = Hit(canvas,pt);
                SetCursor(canvas);
            }
        }

        public override bool OnKeyDown(DrawingCanvas canvas, Key key)
        {
            if (!canvas.UsePolygonRegions || !_polygonDraft.HasPending || _polygonOriginal != null || _polygonClick)
                return false;
            if (key == Key.Enter)
            {
                if (_polygonDraft.Close(out var shape)) canvas.SetImageRegionShape(shape,true);
                canvas.SetPolygonPreview(_polygonDraft);
                return true;
            }
            if (key == Key.Back)
            {
                _polygonDraft.StepBack();
                canvas.SetPolygonPreview(_polygonDraft);
                return true;
            }
            return false;
        }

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
            if (canvas.UsePolygonRegions) { UpdatePolygon(canvas,s.Position); return; }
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
            if (canvas.UsePolygonRegions)
            {
                if (_polygonOriginal == null && !_polygonClick) return;
                if (!canvas.IsMouseCaptured) { AbortOperation(canvas); SetCursor(canvas); return; }
                if (_polygonOriginal != null) UpdatePolygon(canvas,s.Position);
                _polygonOriginal = null;
                _polygonClick = false;
                canvas.ReleaseMouseCapture();
                _part = Hit(canvas,s.Position);
                SetCursor(canvas);
                return;
            }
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
            if (canvas.UsePolygonRegions || _polygonOriginal != null || _polygonDraft.HasPending || _polygonClick)
            {
                var previous = _polygonOriginal;
                _polygonOriginal = null; _polygonClick = false;
                _polygonDraft.Cancel(); canvas.SetPolygonPreview(null);
                _part = ImageRegionMarquee.Outside;
                canvas.SetImageRegionShape(previous, previous != null);
                return;
            }
            var restore = _original;
            _pressed = false;
            _original = null;
            _part = ImageRegionMarquee.Outside;
            canvas.SetImageRegion(restore, restore.HasValue);
        }

        public override void CommitPending(DrawingCanvas canvas)
        {
            if ((_pressed || _polygonOriginal != null || _polygonClick) && canvas.IsToolDragActive)
                canvas.EndPendingImageRegionDrag();
            _polygonOriginal = null;
            _original = null; // switching tools or undo/redo discards all transient chrome
            AbortOperation(canvas);
        }

        public override void OnMouseLeave(DrawingCanvas canvas)
        {
            if (!_pressed && _polygonOriginal == null && !_polygonClick) { _part = ImageRegionMarquee.Outside; SetCursor(canvas); }
        }

        public override void SetCursor(DrawingCanvas canvas) => canvas.Cursor = _part switch
        {
            ImageRegionMarquee.Body => CursorResources.Move,
            > 0 when canvas.ImageRegionOutline is { } outline => outline.GetHandleCursor(_part),
            _ => CursorFn()
        };
    }
}
