using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Tools;

/// <summary>Existing line drag, or an explicitly chosen click-to-click polyline. Pending points
/// are UI chrome only; Enter, a close click or an explicit tool switch creates one graphic.</summary>
internal sealed class ToolLine : ToolDraggable<GraphicLine>
{
    private readonly List<Point> _points = new();
    private Point? _preview;
    private bool _press;
    private bool _firstPress;
    private Point _pressStart;
    private bool _ignoreRelease;
    private bool _closing;
    private bool _singlePress; // latched so a mode toggle can't reinterpret a release
    private const double CloseRadius = 10;
    private const double MinDistance = 1e-6;

    internal ToolLine(DrawingCanvas canvas) : base(() => CursorResources.Line,
        point => new GraphicLine(canvas.ObjectColor, canvas.LineWidth, point, point)
        {
            DashStyle = canvas.DashStyle,
            ShadowRadius = canvas.IsOverlayMode ? AnnotationShadow.LegacyRadius : canvas.ShapeShadowRadius,
        }, (point, graphic) => graphic.MoveHandleTo(point, 2), snapMode: SnapMode.All) { }

    private static bool PolylineMode(DrawingCanvas c) => !c.IsOverlayMode && c.UseContinuousLine;
    internal override bool HasPendingSelection => _points.Count > 0;
    internal override Point? KeyboardStrokeTip => _press ? _preview : base.KeyboardStrokeTip;
    internal override Vector? DrawnDirection => _press && _preview is { } tip && _points.Count > 0
        ? tip - _points[^1] : base.DrawnDirection;

    public override void OnMouseDown(DrawingCanvas canvas, PointerState s, int clickCount)
    {
        if (!PolylineMode(canvas))
        {
            _singlePress = s.LeftPressed;
            base.OnMouseDown(canvas, s, clickCount);
            return;
        }
        if (!s.LeftPressed || clickCount > 1)
        {
            _ignoreRelease = true;
            return;
        }
        _ignoreRelease = false;
        if (_points.Count == 0)
        {
            if (TryDelegateMouseDown(canvas, s, clickCount))
                return;
            canvas.UnselectAll();
            canvas.ResyncToolSettings();
            canvas.SetHoveredGraphic(null);
            SetCursor(canvas);
            _points.Add(s.Position);
            _firstPress = true;
        }
        else _firstPress = false;

        _pressStart = s.Position;
        _press = true;
        canvas.CaptureMouse(s.Pointer);
        Update(canvas, s);
    }

    private void Update(DrawingCanvas canvas, PointerState s)
    {
        if (_points.Count == 0) return;
        var pt = s.Position;
        _closing = _points.Count >= 3 &&
            GraphicLine.Distance(pt, _points[0]) <= CloseRadius * canvas.CanvasUiElementScale.DpiScaleX;
        if (_closing)
            pt = _points[0];
        else if (s.Modifiers.HasFlag(KeyModifiers.Shift))
            pt = HelperFunctions.SnapPointToCommonAngle(_points[^1], pt, false);
        _preview = pt;
        canvas.InvalidateArtwork();
    }

    public override void OnMouseMove(DrawingCanvas canvas, PointerState s)
    {
        if (!PolylineMode(canvas) || _singlePress || HasDelegatedPress)
        {
            base.OnMouseMove(canvas, s);
            return;
        }
        if (_points.Count == 0)
            base.OnMouseMove(canvas, s);
        else
            Update(canvas, s);
    }

    public override void OnMouseUp(DrawingCanvas canvas, PointerState s)
    {
        if (_singlePress || HasDelegatedPress || !PolylineMode(canvas))
        {
            _singlePress = false;
            base.OnMouseUp(canvas, s);
            return;
        }
        if (_ignoreRelease) { _ignoreRelease = false; return; }
        if (!_press) return;
        if (!s.RightPressed) Update(canvas, s);
        _press = false;
        canvas.ReleaseMouseCapture();
        if (s.RightPressed) return; // right-click/context menus finish only earlier clicked points
        if (_closing)
        {
            canvas.RememberPolygonCloseClick(s.Position);
            Finish(canvas, true, true);
            return;
        }
        // A click sets the first point. A drag from it also sets the first endpoint, just as
        // ordinary Line does; later presses each confirm one endpoint.
        if (_preview is { } tip && GraphicLine.Distance(tip, _points[^1]) > MinDistance &&
            (!_firstPress || GraphicLine.Distance(tip, _pressStart) >= GraphicPath.ClickThreshold * canvas.CanvasUiElementScale.DpiScaleX))
            _points.Add(tip);
        _preview = _points[^1];
        _closing = false;
        canvas.InvalidateArtwork();
    }

    private void Finish(DrawingCanvas canvas, bool close, bool returnToToolPolicy)
    {
        if (_points.Count == 0) return;
        var points = _points.ToArray();
        var defaults = canvas.ResolveToolSettings(ToolType.Line);
        bool hasShape = points.Length >= 2;
        Clear(canvas);
        if (hasShape)
        {
            canvas.UnselectAll();
            var graphic = new GraphicPolyline(defaults.ObjectColor, defaults.LineWidth, points, close)
            {
                DashStyle = defaults.DashStyle,
                ShadowRadius = defaults.ShadowRadius,
                IsSelected = true,
            };
            canvas.GraphicsList.Add(graphic);
            canvas.AddCommandToHistory(false);
        }
        if (returnToToolPolicy) canvas.OnToolGestureEnded();
    }

    private void Clear(DrawingCanvas canvas)
    {
        _points.Clear();
        _preview = null;
        _closing = false;
        _press = false;
        if (canvas.IsToolDragActive) canvas.EndPendingPointerTransformDrag();
        canvas.InvalidateArtwork();
    }

    public override void AbortOperation(DrawingCanvas canvas)
    {
        base.AbortOperation(canvas);
        _singlePress = false;
        _ignoreRelease = false;
        if (_points.Count > 0) Clear(canvas);
    }

    public override void CommitPending(DrawingCanvas canvas)
    {
        base.CommitPending(canvas);
        Finish(canvas, false, false);
    }

    public override bool OnKeyDown(DrawingCanvas canvas, Key key)
    {
        if (_points.Count == 0) return base.OnKeyDown(canvas, key);
        if (key == Key.Enter)
        {
            Finish(canvas, false, true);
            return true;
        }
        if (key == Key.Escape)
        {
            canvas.CancelCurrentOperation();
            return true;
        }
        return false;
    }

    public override void OnMouseLeave(DrawingCanvas canvas)
    {
        base.OnMouseLeave(canvas);
        if (_points.Count > 0 && !_press)
        {
            _preview = null;
            _closing = false;
            canvas.InvalidateArtwork();
        }
    }

    internal void DrawPreview(DrawingCanvas canvas, DrawingContext ctx, DpiScale scale)
    {
        if (_points.Count == 0) return;
        var dpi = scale.DpiScaleX;
        var style = canvas.ResolveToolSettings(ToolType.Line);
        if (_points.Count > 1)
            ctx.DrawGeometry(null, RenderResources.GetPen(style.ObjectColor, style.LineWidth,
                RenderResources.GetDash(style.DashStyle), PenLineCap.Round, PenLineJoin.Round),
                GraphicPolyline.MakeGeometry(_points, false));
        if (_preview is { } point)
        {
            var c = style.ObjectColor;
            var ghost = Color.FromArgb((byte)(c.A / 2), c.R, c.G, c.B);
            ctx.DrawLine(RenderResources.GetPen(ghost, style.LineWidth, RenderResources.GetDash(style.DashStyle),
                PenLineCap.Round), _points[^1], point);
        }
        var anchor = _points[0];
        var accent = GraphicBase.HandleColor;
        if (_closing)
            ctx.DrawEllipse(RenderResources.GetBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B)),
                RenderResources.GetPen(accent, dpi), anchor, CloseRadius * dpi, CloseRadius * dpi);
        // Keep a small, distinct closing target visible; the large halo appears only on hover.
        ctx.DrawEllipse(_closing ? RenderResources.GetBrush(accent) : Brushes.White,
            RenderResources.GetPen(accent, dpi), anchor, 3 * dpi, 3 * dpi);
    }
}
