using System;
using Avalonia;
using Avalonia.Input;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    internal abstract class ToolSelection : ToolBase
    {
        private GraphicSelectionRectangle _selection = new(new Rect(0, 0, 1, 1));
        private readonly PolygonDraft _polygon = new();
        private RegionShape _closing;
        private bool _polygonPress;
        internal override bool HasPendingSelection => _polygon.HasPending || _polygonPress || _closing != null;

        public ToolSelection(Func<Cursor> cursor) : base(cursor, SnapMode.Diagonal)
        { }

        private static bool PolygonMode(DrawingCanvas canvas) => canvas.UsePolygonRegions && !canvas.IsOverlayMode;

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            if (!PolygonMode(canvas)) { base.OnMouseDown(canvas, s, clickCount); return; }
            if (!s.LeftPressed) return;
            canvas.UnselectAll();
            _polygonPress = true;
            canvas.CaptureMouse(s.Pointer);
            _polygon.Click(s.Position, 7 * canvas.CanvasUiElementScale.DpiScaleX, clickCount, out _closing);
            canvas.SetPolygonPreview(_polygon);
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            if (!PolygonMode(canvas)) { base.OnMouseMove(canvas, s); return; }
            if (_polygon.HasPending)
            {
                _polygon.Update(s.Position);
                canvas.SetPolygonPreview(_polygon);
            }
        }

        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            if (!PolygonMode(canvas)) { base.OnMouseUp(canvas, s); return; }
            if (!_polygonPress) return;
            if (!canvas.IsMouseCaptured || s.RightPressed)
            {
                AbortOperation(canvas);
                canvas.ReleaseMouseCapture();
                return;
            }
            _polygonPress = false;
            canvas.ReleaseMouseCapture();
            if (_closing is { } closed)
            {
                _closing = null;
                canvas.RememberPolygonCloseClick(s.Position);
                Finish(canvas, closed);
            }
        }

        private void Finish(DrawingCanvas canvas, RegionShape shape)
        {
            canvas.SetPolygonPreview(null);
            MakeSelection(canvas, shape);
            canvas.OnToolGestureEnded();
        }

        public override bool OnKeyDown(DrawingCanvas canvas, Key key)
        {
            if (!PolygonMode(canvas) || !_polygon.HasPending || _polygonPress) return false;
            if (key == Key.Enter)
            {
                if (_polygon.Close(out var closed)) Finish(canvas, closed);
                return true; // invalid contour never falls through to another action
            }
            if (key is Key.Back or Key.Delete)
            {
                _polygon.StepBack();
                canvas.SetPolygonPreview(_polygon);
                return true;
            }
            return false;
        }

        protected override void OnMouseDownImpl(DrawingCanvas canvas, Point pt)
        {
            _selection.MoveHandleTo(pt, 1);
            _selection.MoveHandleTo(pt, 5);
            canvas.GraphicsList.Add(_selection);
        }

        protected override void OnMouseMoveImpl(DrawingCanvas canvas, Point pt)
        {
            _selection.MoveHandleTo(pt, 5);
        }

        protected override void OnMouseUpImpl(DrawingCanvas canvas)
        {
            canvas.GraphicsList.Remove(_selection);
            MakeSelection(canvas, RegionShape.Rectangle(_selection.UnrotatedBounds));
        }

        protected abstract void MakeSelection(DrawingCanvas canvas, RegionShape selectedArea);

        public override void AbortOperation(DrawingCanvas canvas)
        {
            canvas.GraphicsList.Remove(_selection);
            _polygon.Cancel();
            _closing = null;
            _polygonPress = false;
            canvas.SetPolygonPreview(null);
        }

        public override void CommitPending(DrawingCanvas canvas)
        {
            // An unfinished region must never become a committed redaction on a tool switch or Undo.
            if (!HasPendingSelection) return;
            if (_polygonPress && canvas.IsToolDragActive) canvas.EndPendingImageRegionDrag();
            AbortOperation(canvas);
        }
    }
}
