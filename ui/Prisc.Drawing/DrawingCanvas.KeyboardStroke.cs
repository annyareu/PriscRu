using System;
using Avalonia;
using Prisc.Config;
using Avalonia.Input;
using Prisc.Drawing.Tools;

namespace Prisc.Drawing
{
    public partial class DrawingCanvas
    {
        private Point? _keyboardPoint;
        private bool _keyboardOwnsShift;
        private Vector? _lastMouseDirection, _lockedHeading;
        private bool _keyboardSequence;
        // A Shift edge by itself is a preview, not a physical input sample. Preserve the
        // freehand tip for "mouse, Shift, arrow" even if Shift-alone previews a square/15° line.
        private Point? _beforeShiftTip;
        private Vector? _beforeShiftDirection;
        private Point? _mouseHeadingAnchor;
        public bool CancelKeyboardStroke()
        {
            if (_keyboardPoint == null) return false;
            CancelCurrentOperation(preserveTool: true);
            return true;
        }

        // If a real stroke already has a direction, a single arrow along its dominant
        // screen axis follows the exact tangent. At 45° both adjacent arrows work alone.
        // Deliberately consume the other axis during the drag: it must never move a
        // selected rectangle through the editor's normal nudge fallback.
        internal static Vector StrokeDirection(Vector axis, Vector? heading)
        {
            if (heading is not { } v || !(v.Length > 0.00001)) return axis;
            v /= v.Length;
            const double epsilon = 0.0000001;
            if ((axis.X != 0 && Math.Abs(v.X) + epsilon < Math.Abs(v.Y)) ||
                (axis.Y != 0 && Math.Abs(v.Y) + epsilon < Math.Abs(v.X))) return default;
            return (v.X*axis.X + v.Y*axis.Y >= 0 ? 1 : -1) * v;
        }

        private void StartStrokeTracking(Point p)
        {
            _lastMouseDirection = _lockedHeading = null;
            _keyboardSequence = false;
            _mouseHeadingAnchor = p;
            _beforeShiftTip = null;
        }

        private void TrackPhysicalStroke(PointerState s, bool physicallyMoved)
        {
            if (!_isToolMouseDown || !s.LeftPressed || !physicallyMoved ||
                CurrentTool.Instance.KeyboardStrokeTip is not { } tip) return;
            _beforeShiftTip = null;
            if (CurrentTool.Instance == ToolEraser) tip = s.Position;
            var original = _mouseHeadingAnchor ?? tip;
            var delta = (Vector)(tip - original);
            if (delta.Length > 0.00001) {
                _lastMouseDirection = delta;
                if (delta.Length >= 4) _mouseHeadingAnchor = tip;
            }
            _keyboardSequence = false;
        }

        internal Point? KeyboardStrokeIndicator => _keyboardPoint;

        // Only a captured, *drawing* tool can supply a live tip. Keyboard input can move a
        // stroke but cannot initiate it or convert selection, panning or text input into drawing.
        public bool TryStepStroke(Key key, KeyModifiers modifiers)
        {
            if (modifiers != KeyModifiers.Shift || !_isToolMouseDown || IsTextEditing ||
                _capturedPointer?.Captured != this ||
                _lastPointerState is not { LeftPressed: true, MiddlePressed: false, RightPressed: false } last ||
                CurrentTool.Instance.KeyboardStrokeTip is not { } tip)
                return false;
            var direction = key switch {
                Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0),
                Key.Up => new Vector(0, -1), Key.Down => new Vector(0, 1), _ => default };
            if (direction == default) return false;

            // Image editor: one unit in document pixels at every zoom. The overlay's document
            // is measured in screen DIPs; there one physical pixel is 1 / monitor scale.
            if (!_keyboardSequence) {
                _lockedHeading = _beforeShiftTip.HasValue ? _beforeShiftDirection :
                    CurrentTool.Instance.DrawnDirection ?? _lastMouseDirection;
                _keyboardSequence = true;
            }
            direction = StrokeDirection(direction, _lockedHeading);
            if (direction == default) return true;
            var requestedStep = SettingsRoot.Current?.Editor?.KeyboardStrokeStep ?? 1;
            var step = IsOverlayMode ? requestedStep / DpiZoom : requestedStep;
            if (CurrentTool.Instance == ToolEraser)
                tip = _keyboardPoint ?? (_lastPointerRoot is { } raw ? RootToCanvas(raw) : last.Position);
            if (_beforeShiftTip.HasValue && _keyboardPoint == null) tip = _beforeShiftTip.Value;
            _beforeShiftTip = null;
            var point = BoundedStrokePoint(tip, direction * step);
            // The held-key autorepeat at an edge costs no sample, no mask and no history.
            if (((Vector)(point-tip)).Length < 0.00001) return true;
            bool first = !_keyboardPoint.HasValue;
            _keyboardPoint = point;
            _mouseHeadingAnchor = point;
            if (first) RequeryCommands();
            _keyboardOwnsShift = true;
            var input = last with { Position = point, Modifiers = KeyModifiers.None,
                Pointer = _capturedPointer, Args = null };
            CurrentTool.Instance.StepStroke(this, input);
            _artworkView.InvalidateVisual();
            RefreshEraserFootprint();
            return true;
        }

        private PointerState MapKeyboardPointer(PointerState s)
        {
            if (_keyboardPoint is not { } point || _lastPointerRoot is not { } raw) return s;
            // Relative continuation avoids jumping back to the parked hardware cursor. Rebase
            // through the current transform so a view zoom alone cannot create a stroke.
            point = BoundedStrokePoint(point, s.Position - RootToCanvas(raw));
            _keyboardPoint = point;
            if (!s.Modifiers.HasFlag(KeyModifiers.Shift)) _keyboardOwnsShift = false;
            _artworkView.InvalidateVisual();
            RefreshEraserFootprint();
            return s with { Position = point, Args = null,
                Modifiers = _keyboardOwnsShift ? s.Modifiers & ~KeyModifiers.Shift : s.Modifiers };
        }

        // Treat the virtual tip like a physical pointer: it stops at the last pixel of
        // this viewport, preserving the ray's angle. A held key cannot grow an invisible
        // canvas outside the monitor. Mirror exactly the zoom/pan of UpdateClickableSurface.
        private Point BoundedStrokePoint(Point start, Vector move)
        {
            var sx = _scaleTransform2.ScaleX; var sy = _scaleTransform2.ScaleY;
            if (!(sx > 0) || !(sy > 0) || !double.IsFinite(sx+sy+move.X+move.Y+start.X+start.Y))
                return start;
            if (move == default || Bounds.Width <= 0 || Bounds.Height <= 0) return start;
            var pixel = IsOverlayMode ? 1/DpiZoom : 1;
            var left = -_translateTransform.X/sx; var top = -_translateTransform.Y/sy;
            var right = Math.Max(left, (Bounds.Width-_translateTransform.X)/sx - pixel);
            var bottom = Math.Max(top, (Bounds.Height-_translateTransform.Y)/sy - pixel);
            double f = 1;
            if (move.X != 0) f = Math.Min(f, (move.X>0 ? Math.Max(0,right-start.X) : Math.Min(0,left-start.X))/move.X);
            if (move.Y != 0) f = Math.Min(f, (move.Y>0 ? Math.Max(0,bottom-start.Y) : Math.Min(0,top-start.Y))/move.Y);
            if (f <= 0) return start;

            // At deep zoom-out even a small screen spans a very large number of document
            // pixels. Limit *growth created by this gesture* to the project's existing
            // raster working bounds. Other tools and export retain their existing contract.
            var bounds = GraphicsList.GetContentBoundsForRender();
            var pad = Math.Max(16, 16 + 16*Math.Abs(LineWidth));
            var available = LimitRasterGrowth(start, move*f, bounds, pad);
            return start + move*(f*available);
        }

        internal static double LimitRasterGrowth(Point p, Vector delta, Rect b, double pad)
        {
            if (!double.IsFinite(p.X+p.Y+delta.X+delta.Y+b.Width+b.Height+pad)) return 0;
            // Do not impose blanket restrictions on edits inside existing large documents:
            // a previously oversized raster may retain its extent but cannot expand through
            // the keyboard. Leave a safety margin for stroke width, head, ink and shadow.
            double width = Math.Max(RegionCapture.MaxDimension, Math.Ceiling(b.Right)-Math.Floor(b.Left));
            double height = Math.Max(RegionCapture.MaxDimension, Math.Ceiling(b.Bottom)-Math.Floor(b.Top));
            double area = Math.Max(RegionCapture.MaxPixels,
                (Math.Ceiling(b.Right)-Math.Floor(b.Left))*(Math.Ceiling(b.Bottom)-Math.Floor(b.Top)));
            bool Fits(double t) {
                var q=p+delta*t;
                var w=Math.Ceiling(Math.Max(b.Right,q.X+pad))-Math.Floor(Math.Min(b.Left,q.X-pad));
                var h=Math.Ceiling(Math.Max(b.Bottom,q.Y+pad))-Math.Floor(Math.Min(b.Top,q.Y-pad));
                return w<=width && h<=height && w*h<=area;
            }
            if (Fits(1)) return 1;
            if (!Fits(0)) return 0;
            // Keep the accepted side of the bracket: every returned point passes the
            // side and area checks. Bisection runs only on a step exceeding a limit.
            double lo=0, hi=1;
            for (int i=0;i<42;i++) { double mid=(lo+hi)*.5; if(Fits(mid)) lo=mid; else hi=mid; }
            return lo;
        }

        private bool EndKeyboardStroke()
        {
            if (!_keyboardPoint.HasValue) return false;
            _keyboardPoint = null;
            _keyboardSequence = false;
            _lastMouseDirection = _lockedHeading = null;
            RequeryCommands();
            _keyboardOwnsShift = false;
            _artworkView.InvalidateVisual();
            RefreshEraserFootprint();
            return true;
        }
    }
}
