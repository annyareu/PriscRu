using System;
using Avalonia;
using Avalonia.Input;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    /// <summary>A repeat-mode editor tool may draw on free space and delegate a gesture on an
    /// existing eligible annotation to the ordinary pointer. The toolbar tool never changes;
    /// the delegated press is latched through moves, Shift replay, release and cancellation.
    /// The overlay's explicitly locked geometry mode opts in; one-shot and its other tools
    /// keep the original drawing semantics.</summary>
    internal abstract class ToolDrawOrSelect : ToolBase
    {
        private bool _pointerGesture;
        private bool _activatedExisting;
        private bool _completedByCommit;
        private readonly Func<GraphicBase, bool> _eligible;

        internal virtual bool HasDelegatedPress => _pointerGesture || _completedByCommit || _activatedExisting;

        protected ToolDrawOrSelect(Func<Cursor> cursorFn, SnapMode snapMode) : base(cursorFn, snapMode)
        {
            _eligible = IsEligible;
        }

        protected virtual bool CanDelegate(DrawingCanvas canvas) =>
            !canvas.IsOverlayMode && canvas.RepeatsDrawingTool;

        protected abstract bool AcceptsGraphic(GraphicBase graphic);

        private bool IsEligible(GraphicBase graphic) =>
            graphic is { Hidden: false, Locked: false } && AcceptsGraphic(graphic);

        // The text/note tool has one extra action: double-click opens the existing editor.
        protected virtual bool TryActivateExisting(DrawingCanvas canvas, GraphicBase graphic) => false;

        protected virtual bool CanDelegateGraphic(DrawingCanvas canvas, GraphicBase graphic) => true;

        protected virtual int RefineExistingHandle(DrawingCanvas canvas, GraphicBase graphic, Point point, int handle) => handle;

        protected GraphicBase ExistingAt(DrawingCanvas canvas, Point point, out int handle)
        {
            // Do not search through an ineligible topmost body (e.g. image or locked object).
            // Only eligible selected handles may trump an overlapping body for this gesture.
            var hit = canvas.ToolPointer.MakeHitTest(canvas, point, out handle, includeLocked: true,
                handleFilter: _eligible);
            if (!IsEligible(hit) || !CanDelegateGraphic(canvas, hit))
                return null;
            handle = RefineExistingHandle(canvas, hit, point, handle);
            return hit;
        }

        protected virtual void RefreshHover(DrawingCanvas canvas, Point point)
        {
            var graphic = ExistingAt(canvas, point, out var handle);
            if (graphic != null)
                canvas.ToolPointer.SetHitCursor(canvas, graphic, handle);
            else
            {
                canvas.SetHoveredGraphic(null);
                SetCursor(canvas);
            }
        }

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            if (!TryDelegateMouseDown(canvas, s, clickCount))
                base.OnMouseDown(canvas, s, clickCount);
        }

        // Freehand tools decide whether to attempt delegation from the modifiers at press.
        // Single-selection delegation intentionally strips any earlier group before movement.
        protected bool TryDelegateMouseDown(DrawingCanvas canvas, PointerState s, int clickCount,
            bool singleSelection = false, bool attemptDelegation = true)
        {
            _activatedExisting = false;
            _completedByCommit = false;
            if (attemptDelegation && s.LeftPressed && CanDelegate(canvas) && ExistingAt(canvas, s.Position, out var handle) is { } graphic)
            {
                // A pointer move applies to every selected unlocked object. Strip ineligible
                // selections first so Ctrl/Shift or a previous mixed selection cannot drag the
                // screenshot, freehand ink, or other annotation families by accident.
                if (singleSelection)
                    canvas.UnselectAllExcept(graphic);
                else
                    foreach (var existing in canvas.GraphicsList.SelectedItems)
                        if (!IsEligible(existing))
                            existing.IsSelected = false;

                if (clickCount == 2 && handle == 0 && TryActivateExisting(canvas, graphic))
                    _activatedExisting = true;
                else
                {
                    _pointerGesture = true;
                    // Use the very hit that the delegated tool chose. A fresh unfiltered hit test
                    // would let an old selected bitmap handle steal a real geometry gesture.
                    canvas.ToolPointer.BeginExistingGesture(canvas, s, graphic, handle);
                }
                return true;
            }
            return false;
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            if (_pointerGesture)
            {
                canvas.ToolPointer.OnMouseMove(canvas, s);
                return;
            }
            if (_completedByCommit)
                return;
            // ToolBase replays the final release position while the mouse is still captured.
            // In the hybrid overlay that is the last drawing sample, not a hover update.
            if (!s.LeftPressed && !s.RightPressed && !s.MiddlePressed && !canvas.IsTextEditing
                && (!canvas.IsOverlayMode || !canvas.IsMouseCaptured) && CanDelegate(canvas))
            {
                RefreshHover(canvas, s.Position);
                return;
            }
            base.OnMouseMove(canvas, s);
        }

        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            if (_pointerGesture)
            {
                _pointerGesture = false;
                canvas.ToolPointer.OnMouseUp(canvas, s);
                // The normal pointer's mouse-up hit test is deliberately unfiltered. Restore
                // this drawing tool's hover/cursor when the gesture ends over a creation surface.
                RefreshHover(canvas, s.Position);
                return;
            }
            if (_completedByCommit)
            {
                _completedByCommit = false;
                canvas.ReleaseMouseCapture();
                RefreshHover(canvas, s.Position);
                return;
            }
            if (_activatedExisting)
            {
                _activatedExisting = false;
                return; // the double-click already opened the editor; do not abort it
            }
            base.OnMouseUp(canvas, s);
        }

        public override void OnMouseLeave(DrawingCanvas canvas) => canvas.SetHoveredGraphic(null);

        public override void AbortOperation(DrawingCanvas canvas)
        {
            if (_pointerGesture)
            {
                _pointerGesture = false;
                canvas.ToolPointer.EndDelegatedGesture(canvas);
            }
            _activatedExisting = false;
            _completedByCommit = false;
        }

        public override void CommitPending(DrawingCanvas canvas)
        {
            if (_pointerGesture)
            {
                // Ctrl+Z and other commands may arrive before the release. Commit the actual
                // move/resize first so Undo reverses it, and consume the eventual release.
                _pointerGesture = false;
                _completedByCommit = true;
                canvas.ToolPointer.EndDelegatedGesture(canvas);
            }
        }
    }
}
