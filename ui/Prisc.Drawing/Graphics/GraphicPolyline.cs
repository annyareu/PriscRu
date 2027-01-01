using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics;

/// <summary>A run of straight segments, with a single identity, stroke, history and edit handles.</summary>
[GraphicDesc("Polyline", Skills = Skill.Stroke | Skill.Color | Skill.DashStyle | Skill.Shadow)]
public sealed class GraphicPolyline : GraphicBase
{
    private Point[] _vertices = Array.Empty<Point>();
    private bool _closed;

    public Point[] Vertices { get => _vertices; set => Set(ref _vertices, value ?? Array.Empty<Point>()); }
    public bool Closed { get => _closed; set => Set(ref _closed, value); }

    private GraphicPolyline() { } // serializer
    public GraphicPolyline(Color color, double width, IEnumerable<Point> points, bool closed)
        : base(color, width)
    {
        _vertices = points.ToArray();
        _closed = closed && _vertices.Length >= 3;
    }

    internal override void DeclarePropertyEffects(Dictionary<string, InvalidationAspects> map)
    {
        base.DeclarePropertyEffects(map);
        map[nameof(Vertices)] = map[nameof(Closed)] = InvalidationAspects.Bounds | InvalidationAspects.Geometry;
    }

    internal static StreamGeometry MakeGeometry(IReadOnlyList<Point> points, bool closed)
    {
        var geometry = new StreamGeometry();
        if (points.Count == 0) return geometry;
        using var ctx = geometry.Open();
        ctx.BeginFigure(points[0], false);
        for (int i = 1; i < points.Count; i++) ctx.LineTo(points[i]);
        ctx.EndFigure(closed && points.Count >= 3);
        return geometry;
    }
    private Geometry Shape => RenderCache.Geometry ??= MakeGeometry(_vertices, _closed);
    private IPen SolidPen(double width) => RenderResources.GetPen(Colors.Black, width,
        lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    protected override Rect ComputeBounds() => _vertices.Length >= 2
        ? Shape.GetRenderBounds(SolidPen(LineWidth)) : default;
    internal override int HandleCount => _vertices.Length;
    internal override Point GetHandle(int number, DpiScale scale) => _vertices[number - 1];
    internal override Cursor GetHandleCursor(int number) => CursorResources.SizeAll;
    internal override bool Contains(Point point) => _vertices.Length >= 2 &&
        Shape.StrokeContains(SolidPen(Math.Max(LineWidth, 8)), point);
    internal override void Move(double dx, double dy) =>
        Vertices = _vertices.Select(p => p + new Vector(dx, dy)).ToArray();
    internal override void MoveHandleTo(Point point, int number)
    {
        if (number < 1 || number > _vertices.Length) return;
        var vertices = _vertices.ToArray();
        vertices[number - 1] = point;
        Vertices = vertices;
    }
    internal override void DrawObject(DrawingContext ctx)
    {
        if (_vertices.Length < 2) return;
        ctx.DrawGeometry(null, RenderResources.GetPen(ObjectColor, LineWidth, StrokeDash,
            PenLineCap.Round, PenLineJoin.Round), Shape);
    }
    internal override void DrawHoverOutline(DrawingContext ctx, IPen pen) => ctx.DrawGeometry(null, pen, Shape);
}
