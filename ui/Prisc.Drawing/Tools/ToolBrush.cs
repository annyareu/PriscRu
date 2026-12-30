using System;
using Avalonia;
using Avalonia.Input;
using Prisc.Config;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    /// <summary>
    /// The brush: press to start a stroke, every pointer sample goes into it as it arrives, and
    /// the release commits it as one step and reverts to the pointer like the other one-shot
    /// drawing tools. No smoothing happens here — the look of the stroke is entirely
    /// <see cref="Ink.FreehandStroke"/>'s business, so the samples are stored raw with their
    /// timing and the stroke's tip is always the real cursor. Between two events the platform's
    /// coalesced points (GetIntermediatePoints) are read too, so a fast flick keeps its shape
    /// instead of becoming a polygon of event positions.
    /// </summary>
    internal class ToolBrush : ToolDrawOrSelect
    {
        /// <summary>Samples closer than this (screen px) to the previous one are dropped.</summary>
        internal const double DedupeDistance = 0.5;

        /// <summary>The longest gap (ms) one event may add to the stroke's clock: a hitch or a
        /// context menu must not turn into one two-second sample. The algorithm clamps the same
        /// way; this keeps the stored times honest.</summary>
        internal const double MaxEventGapMs = 50;

        private GraphicBrush _stroke;
        private ulong _lastTimestamp;  // the previous event, in the pointer's clock
        private double _elapsedMs;     // the stroke's own clock (sum of clamped gaps)

        // A constrained interval owns one mutable tip; preceding samples are never rewritten.
        private int _snapPrefix;
        private Point _snapAnchor, _snapPointer, _lastRaw;
        private Vector _resumeOffset;
        private Point _resumePrevious;
        private double _resumeDistance;

        public ToolBrush() : base(() => HelperFunctions.DefaultCursor, SnapMode.None)
        { }

        /// <summary>The simulated pressure the cursor ring is sized at. A click leaves a dot at 0.5
        /// (1·size across) but an unhurried stroke settles nearer 1 (up to 1.5·size), so the ring
        /// shows the width of an ordinary stroke (1.25·size) rather than the click's.</summary>
        internal const double CursorPressure = 0.75;

        // a ring the width of an ordinary stroke; DrawingCanvas re-applies it when the stroke
        // width or the zoom changes (one canvas unit is BrushCursor.PixelsPerUnit cursor pixels)
        public override void SetCursor(DrawingCanvas canvas)
        {
            double size = Math.Max(1, GraphicBrush.SizePerLineWidth * canvas.LineWidth);
            canvas.Cursor = BrushCursor.Get(2 * Ink.FreehandStroke.Radius(size, canvas.NewBrushStyle == BrushInkStyle.Solid ? 0.5 : CursorPressure) * BrushCursor.PixelsPerUnit(canvas));
        }

        /// <summary>The stroke a press starts, at <paramref name="origin"/>.</summary>
        protected virtual GraphicBrush CreateStroke(DrawingCanvas canvas, Point origin) => new GraphicBrush(canvas, origin);

        protected override bool AcceptsGraphic(GraphicBase graphic) => graphic is GraphicBrush;

        internal override bool EditsExistingStyle(GraphicBase graphic) =>
            graphic is GraphicBrush { Hidden: false, Locked: false };

        protected override bool TryActivateExisting(DrawingCanvas canvas, GraphicBase graphic)
        {
            if (graphic is not GraphicBrush brush) return false;
            brush.Activate(canvas);
            return true;
        }

        // Plain freehand gestures are still drawing, not geometry-style hit selection.
        protected override void RefreshHover(DrawingCanvas canvas, Point point)
        {
            if (canvas.SelectedCount == 1 && canvas.GraphicsList.SelectedItems[0] is GraphicBrush { TransformEditing: true } brush &&
                brush.MakeHitTest(point, canvas.CanvasUiElementScale) is var handle && handle > 0)
            {
                canvas.ToolPointer.SetHitCursor(canvas, brush, handle);
                return;
            }
            canvas.SetHoveredGraphic(null);
            SetCursor(canvas);
        }

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            if (!s.LeftPressed)
                return;

            // Reset the prior press latch on every physical press, even when Ctrl is not held.
            bool selectedHandle = !canvas.IsOverlayMode && _stroke == null && canvas.SelectedCount == 1 &&
                canvas.GraphicsList.SelectedItems[0] is GraphicBrush { TransformEditing: true } editing &&
                editing.MakeHitTest(s.Position, canvas.CanvasUiElementScale) > 0;
            bool selectExisting = _stroke == null && (s.Modifiers == KeyModifiers.Control || selectedHandle) && !canvas.IsTextEditing;
            if (TryDelegateMouseDown(canvas, s with { Modifiers = KeyModifiers.None }, clickCount,
                singleSelection: true, attemptDelegation: selectExisting))
                return;

            canvas.CaptureMouse(s.Pointer);
            // After a Ctrl selection the bar is bound to the old stroke. Restore creation
            // settings before CreateStroke reads them, even on an immediate next press.
            var hadSelection = canvas.GraphicsList.SelectedItems.Length != 0;
            canvas.UnselectAll();
            if (hadSelection && CanDelegate(canvas))
                canvas.ResyncToolSettings();

            // unselected while drawing so no selection border follows the tip; the release selects it
            _stroke = CreateStroke(canvas, s.Position);
            _lastRaw = s.Position;
            _snapPrefix = 0;
            _resumeOffset = default;
            if ((s.Modifiers & KeyModifiers.Shift) != 0)
                BeginSegment(s.Position);
            _lastTimestamp = s.Timestamp;
            _elapsedMs = 0;
            canvas.GraphicsList.Add(_stroke);
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            if (HasDelegatedPress)
            {
                base.OnMouseMove(canvas, s);
                return;
            }

            if (_stroke == null)
            {
                if (!s.LeftPressed && !s.RightPressed && !s.MiddlePressed && CanDelegate(canvas) &&
                    canvas.SelectedCount == 1 && canvas.GraphicsList.SelectedItems[0] is GraphicBrush { TransformEditing: true })
                    RefreshHover(canvas, s.Position);
                return;
            }

            bool shift = (s.Modifiers & KeyModifiers.Shift) != 0;
            if (shift && _snapPrefix == 0)
                BeginSegment(s.Pointer == null ? s.Position : _lastRaw);
            else if (!shift && _snapPrefix != 0)
            {
                _snapPrefix = 0;
                // The projected tip is normally a little off the physical pointer. Never add
                // a diagonal spur on key-up/button-up at that same point. As the pointer moves,
                // steadily return to 1:1 tracking instead of teleporting the tip on the first px.
                var tip = _stroke.Origin + _stroke.GetSamples()[^1].P;
                _resumeOffset = new Vector(tip.X - _lastRaw.X, tip.Y - _lastRaw.Y);
                _resumePrevious = _lastRaw;
                _resumeDistance = 0;
            }

            // A key edge starts/freezes an interval but carries no sample or elapsed time.
            if (s.Pointer == null)
                return;

            double dedupe = DedupeDistance * canvas.CanvasUiElementScale.DpiScaleX;
            double gap = Math.Clamp(s.Timestamp > _lastTimestamp ? s.Timestamp - _lastTimestamp : 0, 1, MaxEventGapMs);

            // one raise per event however many samples it carries (see GraphicBrush.AddSample)
            var points = shift ? null : s.Args?.GetIntermediatePoints(canvas);
            int count = points?.Count ?? 0;
            bool added;
            if (shift)
            {
                var target = _snapAnchor + (s.Position - _snapPointer);
                var projected = HelperFunctions.SnapPointToCommonAngle(_snapAnchor, target, false);
                added = _stroke.SetSegmentTip(_snapPrefix, projected, _elapsedMs + gap, dedupe);
            }
            else if (count <= 1)
            {
                added = _stroke.AddSample(ResumePoint(s.Position), _elapsedMs + gap, dedupe, notify: false);
            }
            else
            {
                // the coalesced points have no times of their own: spread them evenly over the gap
                added = false;
                for (int j = 0; j < count; j++)
                    added |= _stroke.AddSample(ResumePoint(points[j].Position), _elapsedMs + gap * (j + 1) / count, dedupe, notify: false);

                var tail = points[count - 1].Position;
                if (Math.Abs(tail.X - s.Position.X) > 0.01 || Math.Abs(tail.Y - s.Position.Y) > 0.01)
                    added |= _stroke.AddSample(ResumePoint(s.Position), _elapsedMs + gap, dedupe, notify: false);
            }

            if (added)
                _stroke.NotifySamplesChanged();

            _lastRaw = s.Position;
            _elapsedMs += gap;
            _lastTimestamp = s.Timestamp;
        }

        internal override Point? KeyboardStrokeTip => _stroke != null && !HasDelegatedPress
            ? _stroke.Origin + _stroke.GetSamples()[^1].P : null;

        internal override Vector? DrawnDirection
        {
            get
            {
                if (_stroke == null) return null;
                var samples = _stroke.GetSamples();
                var end = samples[^1].P;
                // The live snapped segment has a precise tangent. Otherwise use a short
                // tail (up to 4 document px) so a stationary or noisy final sample cannot
                // turn a user's drawn stroke through an unrelated angle.
                for (int i = samples.Length - 2; i >= 0; i--)
                {
                    Vector v = end - samples[i].P;
                    if (v.Length >= 4 || i == 0 || samples[^1].StraightEnd)
                        return v.Length > 0.00001 ? v : null;
                }
                return null;
            }
        }

        internal override void StepStroke(DrawingCanvas canvas, PointerState s)
        {
            // Commit the current snapped preview exactly where it is. Each key adds a new
            // actual sample; the next perpendicular key must leave the preceding corner intact.
            _snapPrefix = 0;
            _resumeOffset = default;
            _elapsedMs += 16;
            _stroke.AddSample(s.Position, _elapsedMs, 0.00001);
            _lastRaw = s.Position;
        }

        private void BeginSegment(Point pointer)
        {
            _snapPrefix = _stroke.SampleCount;
            _snapAnchor = _stroke.Origin + _stroke.GetSamples()[^1].P;
            _snapPointer = pointer;
            _resumeOffset = default;
        }

        private Point ResumePoint(Point raw)
        {
            if (_resumeOffset == default)
                return raw;
            _resumeDistance += GraphicLine.Distance(_resumePrevious, raw);
            _resumePrevious = raw;
            double remaining = 1 - _resumeDistance / (2 * _resumeOffset.Length);
            if (remaining > 0)
                return raw + _resumeOffset * remaining;
            _resumeOffset = default;
            return raw;
        }

        // ToolBase.OnMouseUp replays the final move with the real pointer (the release position
        // becomes the last sample), releases capture and reverts to the pointer tool
        protected override void OnMouseUpImpl(DrawingCanvas canvas)
        {
            if (_stroke == null)
                return;

            _stroke.EndStroke();
            _stroke.IsSelected = true;
            canvas.AddCommandToHistory(false);
            _stroke = null;
        }

        public override void AbortOperation(DrawingCanvas canvas)
        {
            base.AbortOperation(canvas);
            if (_stroke != null)
            {
                canvas.GraphicsList.Remove(_stroke);
                _stroke = null;
            }
        }
    }
}
