using System;
using System.Collections.Generic;
using System.Linq;
using Prisc.Config;
using Avalonia;
using Avalonia.Input;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    /// <summary>
    /// Whole-object erasing uses the pointer tool's hover and marquee, but what it lands
    /// on is deleted rather than selected. Hovering outlines the graphic a click would remove; a
    /// drag draws the same marquee as the pointer and outlines every graphic it fully contains;
    /// the release deletes them as one history step. It reuses <see cref="ToolPointer.MakeHitTest"/>
    /// and <see cref="ToolPointer.GraphicsInMarquee"/>, so what it hits is exactly what the pointer
    /// would select. Nothing is ever selected, and the tool stays active after the release in
    /// every mode (there is no pointer to revert to on the overlay).
    /// </summary>
    internal sealed class ToolEraser : ToolBase
    {
        /// <summary>A press that moves less than this (screen px) is a click, not a marquee.</summary>
        internal const double DragThreshold = 3;

        private Point _downPt;
        private GraphicBase _downHit;
        private bool _dragging;

        // the marquee is kept by reference: the list's last item is not reliable while the
        // collection is being mutated under us
        private GraphicSelectionRectangle _marquee;
        private GraphicBase _partialTarget;
        private EraseStroke[] _originalStrokes;
        private EraseMask.Frame _frame;
        private readonly List<Point> _points = new();
        private double _width;
        private bool _square;
        private bool _partialGesture;
        private bool _gestureActive;
        private bool _allGesture;
        private ObscureEraseTarget _preferredEffect;
        private ObscureEraseGesture _effects;
        internal void PreferEffect(ObscureEraseTarget target) =>
            _preferredEffect = WholeObjects || AllOverlays ? null : target;
        private readonly List<Point> _worldPoints = new();
        private readonly Dictionary<GraphicBase, (EraseStroke[] Original, EraseMask.Frame Frame)> _allTargets = new();
        private readonly DrawingCanvas _canvas;
        private bool EditorAllOverlays => _canvas.EditorUsesAllOverlayEraser && !_canvas.IsOverlayMode;
        internal bool AllOverlays => EditorAllOverlays ||
            (!WholeObjects && SettingsRoot.Current?.Editor?.EraserAllOverlays == true);

        internal bool? WholeObjectsForTest { get; set; }
        private bool WholeObjects => !EditorAllOverlays &&
            (WholeObjectsForTest ?? SettingsRoot.Current?.Editor?.EraserWholeObjects == true);

        // Don't tunnel through visible locked, unsupported, or privacy-mask layers, even if an
        // annotation underneath would otherwise be eligible. A stroke owns its first target.
        private static GraphicBase VisibleTarget(DrawingCanvas canvas, Point point)
        {
            for (int i = canvas.GraphicsList.Count - 1; i >= 0; i--)
            {
                var g = canvas.GraphicsList[i];
                if (g is GraphicSelectionRectangle || g.Hidden || g.IsErasedAt(point)) continue;
                if (!g.Contains(point)) continue;
                // Transparent/cropped-away image pixels do not intercept a click on
                // what is actually visible below. Use the actual image compositing path.
                if (g is GraphicImage img && (img.OpacityPercent<=0 ||
                    !EraseCoverage.TouchesInk(img,point,point,1,true))) continue;
                return g;
            }
            return null;
        }

        private static bool WholeTarget(GraphicBase g) => g != null && !g.Locked && !g.Hidden &&
            EraseMask.CanDeleteAnnotation(g);

        private static bool PartialTarget(GraphicBase g) => WholeTarget(g) && EraseMask.SupportsOriginalPartial(g);

        private GraphicBase HoverTarget(DrawingCanvas canvas, Point point)
        {
            var target = VisibleTarget(canvas, point);
            if(_preferredEffect!=null && !WholeObjects) return null;
            return (WholeObjects ? WholeTarget(target) : PartialTarget(target)) ? target : null;
        }

        private void AddPartialPoint(DrawingCanvas canvas, Point world, bool force = false)
        {
            if (_partialTarget == null || !canvas.GraphicsList.Contains(_partialTarget) ||
                _partialTarget.Locked || _partialTarget.Hidden)
                return;
            var p = _frame.ToLocal(BrushPoint(world));
            if (!Double.IsFinite(p.X) || !Double.IsFinite(p.Y)) return;
            if (_points.Count > 0)
            {
                var d = p - _points[^1];
                var distance = Math.Sqrt(d.X*d.X + d.Y*d.Y);
                if (distance < (force ? 0.0001 : 0.75)) return;
            }
            _points.Add(p);
            var stroke = new EraseStroke(_points.ToArray(), _width, _frame.Width, _frame.Height, _square, _square ? _frame.SquareAngle : 0);
            _partialTarget.EraseStrokes = (_originalStrokes ?? Array.Empty<EraseStroke>()).Append(stroke).ToArray();
        }

        // The narrowest square nib is one artwork pixel, regardless of display zoom.
        // Center that nib on the pixel grid, so an integer pointer coordinate does not
        // spread an opaque one-pixel deletion across four neighboring pixels.
        private static double ConfiguredWidth {
            get {
                var value=SettingsRoot.Current?.Editor?.EraserWidth??24;
                return double.IsFinite(value)?Math.Clamp(value,1,512):24;
            }
        }
        internal (double Width,bool Square) FootprintNib => _gestureActive ? (_width,_square) :
            (ConfiguredWidth,SettingsRoot.Current?.Editor?.EraserSquare==true);
        private static readonly Lazy<Cursor> ScreenTipCursor = new(() => new Cursor(StandardCursorType.None));

        private Point BrushPoint(Point point) => NibCenter(point, _width, _square);
        internal static Point NibCenter(Point point, double width, bool square) => square && width == 1
            ? new Point(Math.Floor(point.X)+0.5,Math.Floor(point.Y)+0.5) : point;

        private void AddAllPoint(DrawingCanvas canvas, Point point)
        {
            point = BrushPoint(point);
            if (!Double.IsFinite(point.X) || !Double.IsFinite(point.Y)) return;
            var previous = _worldPoints.Count == 0 ? point : _worldPoints[^1];
            if (_worldPoints.Count > 0 && point == previous) return;
            _worldPoints.Add(point);
            _effects?.Update(canvas,_worldPoints,_width,_square);

            // All overlays are independent; a crossing hits each object's own opaque ink,
            // even if another eligible/locked overlay sits on top. Locked/hidden objects
            // keep their own ink and masks, as do the original image and cut covers.
            foreach (var graphic in canvas.GraphicsList)
            {
                if (!EraseMask.CanMaskOverlay(graphic)) continue;
                if (!_allTargets.TryGetValue(graphic, out var saved))
                {
                    if (!EraseCoverage.TouchesInk(graphic, previous, point, _width, _square)) continue;
                    saved = (graphic.EraseStrokes, EraseMask.GetFrame(graphic));
                    _allTargets.Add(graphic, saved);
                }
                var stroke = new EraseStroke(_worldPoints.Select(saved.Frame.ToLocal).ToArray(),
                    _width, saved.Frame.Width, saved.Frame.Height, _square, _square ? saved.Frame.SquareAngle : 0);
                graphic.EraseStrokes = (saved.Original ?? Array.Empty<EraseStroke>()).Append(stroke).ToArray();
            }
        }

        private void AddEffectPoint(DrawingCanvas canvas,Point point)
        {
            point=BrushPoint(point);
            if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)||
                (_worldPoints.Count>0&&_worldPoints[^1]==point))return;
            _worldPoints.Add(point);
            _effects.Update(canvas,_worldPoints,_width,_square);
        }

        private bool FinishEffects(DrawingCanvas canvas,bool commit)
        {
            bool changed=_effects?.Finish(canvas,commit)==true;
            _effects=null;
            _worldPoints.Clear();
            return changed;
        }

        private void FinishAll(DrawingCanvas canvas, bool commit)
        {
            bool changed = FinishEffects(canvas,commit);
            foreach (var (graphic, saved) in _allTargets)
            {
                if (!canvas.GraphicsList.Contains(graphic)) continue;
                if (!commit || !EraseMask.CanMaskOverlay(graphic)) graphic.EraseStrokes = saved.Original;
                else changed = true;
            }
            _allTargets.Clear();
            _worldPoints.Clear();
            _allGesture = _partialGesture = _gestureActive = false;
            if (changed) canvas.AddCommandToHistory(false);
        }

        private void FinishPartial(DrawingCanvas canvas, bool commit)
        {
            var target = _partialTarget;
            var original = _originalStrokes;
            var changed = _points.Count > 0 && target != null;
            _partialTarget = null;
            _originalStrokes = null;
            _partialGesture = false;
            _gestureActive = false;
            _points.Clear();

            bool changedEffects=FinishEffects(canvas,commit);
            if (target != null && canvas.GraphicsList.Contains(target))
            {
                if (!commit || target.Locked || target.Hidden) { target.EraseStrokes = original; changed=false; }
            }
            else changed=false;
            if(commit && (changed || changedEffects)) canvas.AddCommandToHistory(false);
        }


        public ToolEraser(DrawingCanvas canvas) : base(() => CursorResources.Eraser, SnapMode.None)
        {
            _canvas = canvas;
        }

        internal override Point? KeyboardStrokeTip => _gestureActive && _partialGesture
            ? _downPt : null;

        public override void SetCursor(DrawingCanvas canvas)
        {
            canvas.Cursor = EditorAllOverlays ? ScreenTipCursor.Value : CursorFn();
            if(WholeObjects || AllOverlays) _preferredEffect=null;
            // whatever the previous tool left selected would otherwise keep its handles while the
            // eraser hovers around it
            canvas.UnselectAll();
        }

        public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
        {
            if (!s.LeftPressed)
                return;

            if (_gestureActive || _marquee != null)
                AbortOperation(canvas); // a release that never arrived

            canvas.SetHoveredGraphic(null); // the hover cue is for the mouse-up state only
            canvas.UnselectAll();
            canvas.CaptureMouse(s.Pointer);

            _gestureActive = true;
            _partialGesture = !WholeObjects;
            _downPt = s.Position;
            _allGesture = AllOverlays;
            _square = SettingsRoot.Current?.Editor?.EraserSquare == true;
            _width=ConfiguredWidth;
            _worldPoints.Clear();
            if (_allGesture)
            {
                _preferredEffect=null;
                _effects=new ObscureEraseGesture();
                AddAllPoint(canvas,_downPt);
                return;
            }
            // Only legacy single-target modes need a topmost object at the press.
            var target = VisibleTarget(canvas, _downPt);
            if (_partialGesture)
            {
                var effect=_preferredEffect;
                if(effect==null && target is GraphicImage img && img.ObscuresAt(_downPt) is {Length:>0} hits)
                    foreach(var i in hits)
                    {
                        if(!EraseCoverage.TouchesEffect(img,img.ObscuredShapes,i,_downPt,_downPt,1,true))continue;
                        effect=ObscureEraseTarget.At(img,i);break;
                    }
                if(effect!=null)
                {
                    // A locked effect blocks the press, rather than silently tunnelling to
                    // its underlying image or a different redaction.
                    if(!effect.IsAvailable(canvas))return;
                    _effects=new ObscureEraseGesture(effect);
                    AddEffectPoint(canvas,_downPt);
                    return;
                }
                if (!PartialTarget(target)) return;
                _partialTarget = target;
                _originalStrokes = target.EraseStrokes;
                _frame = EraseMask.GetFrame(target);
                _points.Clear();
                AddPartialPoint(canvas, _downPt, true);
                return;
            }
            _preferredEffect=null;
            _downHit = WholeTarget(target) ? target : null;

            var rect = HelperFunctions.CreateRectSafe(_downPt.X, _downPt.Y, _downPt.X + 1, _downPt.Y + 1);
            _marquee = new GraphicSelectionRectangle(rect);
            canvas.GraphicsList.Add(_marquee);
            _dragging = false;
        }

        public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
        {
            // Exclude all cases except left button on/off.
            if (s.MiddlePressed || s.RightPressed)
            {
                canvas.SetHoveredGraphic(null);
                return;
            }

            var pt = s.Position;

            // left button up: only the hover outline — no Move or resize cursors, the eraser
            // never edits what it is over
            if (!s.LeftPressed)
            {
                canvas.SetHoveredGraphic(AllOverlays ? null : HoverTarget(canvas, pt));
                return;
            }

            if (_allGesture) { AddAllPoint(canvas, pt); return; }
            if (_partialGesture)
            {
                if(_effects!=null) AddEffectPoint(canvas,pt);
                else AddPartialPoint(canvas, pt);
                return;
            }
            if (_marquee == null) return;

            if (!_dragging)
            {
                var dx = pt.X - _downPt.X;
                var dy = pt.Y - _downPt.Y;
                if (Math.Sqrt(dx * dx + dy * dy) > DragThreshold * canvas.CanvasUiElementScale.DpiScaleX)
                    _dragging = true;
            }

            if (_dragging)
            {
                _marquee.MoveHandleTo(pt, 5);
                canvas.SetHoveredGraphics(ToolPointer.GraphicsInMarquee(canvas.GraphicsList, MarqueeBounds()).Where(WholeTarget).ToArray());
            }
        }

        // fully overridden: the base would replay the move, require a capture, and end the gesture
        // by reverting to the pointer
        public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
        {
            if (_allGesture)
            {
                AddAllPoint(canvas, s.Position);
                FinishAll(canvas, commit: true);
                canvas.ReleaseMouseCapture();
                canvas.SetHoveredGraphic(null);
                return;
            }
            if (_partialGesture)
            {
                if(_effects!=null) AddEffectPoint(canvas,s.Position);
                else AddPartialPoint(canvas, s.Position, true);
                FinishPartial(canvas, commit: true);
                canvas.ReleaseMouseCapture();
                canvas.SetHoveredGraphic(HoverTarget(canvas, s.Position));
                return;
            }
            if (_marquee == null)
            {
                AbortOperation(canvas);
                return;
            }

            Rect? marquee = _dragging ? MarqueeBounds() : null;
            canvas.GraphicsList.Remove(_marquee);
            _marquee = null;
            canvas.SetHoveredGraphics(null);

            var targets = ResolveTargets(canvas, _downHit, marquee);
            _downHit = null;
            _dragging = false;
            _gestureActive = false;

            canvas.ReleaseMouseCapture();
            canvas.DeleteGraphics(targets); // one step, or none

            // re-hover whatever is under the pointer now that the targets are gone
            canvas.SetHoveredGraphic(HoverTarget(canvas, s.Position));
        }

        /// <summary>
        /// What a release deletes: the graphics a marquee fully contains, or else the graphic the
        /// press landed on (if it is still in the list), or nothing.
        /// </summary>
        internal static IReadOnlyList<GraphicBase> ResolveTargets(DrawingCanvas canvas, GraphicBase downHit, Rect? marquee)
        {
            if (marquee is { } rect)
                return ToolPointer.GraphicsInMarquee(canvas.GraphicsList, rect).Where(WholeTarget).ToArray();

            if (WholeTarget(downHit) && canvas.GraphicsList.Contains(downHit))
                return new[] { downHit };

            return Array.Empty<GraphicBase>();
        }

        public override void CommitPending(DrawingCanvas canvas)
        {
            // Tool change, Undo/Redo, or save cannot silently commit a half-drawn mask.
            _preferredEffect=null;
            if (!_gestureActive) return;
            AbortOperation(canvas);
            canvas.ReleaseMouseCapture();
        }

        public override void AbortOperation(DrawingCanvas canvas)
        {
            if (_allGesture) FinishAll(canvas, commit: false);
            else if (_partialGesture) FinishPartial(canvas, commit: false);
            _gestureActive = false;
            if (_marquee != null)
            {
                canvas.GraphicsList.Remove(_marquee); // a no-op if the list was already cleared
                _marquee = null;
            }

            canvas.SetHoveredGraphics(null);
            _downHit = null;
            _dragging = false;
        }

        // the marquee is dragged by its bottom-right handle, so it is inverted whenever the pointer
        // is above or left of the press; the rule needs it the right way round
        private Rect MarqueeBounds() =>
            HelperFunctions.CreateRectSafe(_marquee.Left, _marquee.Top, _marquee.Right, _marquee.Bottom);
    }
}
