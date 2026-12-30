using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace Prisc.Drawing;

/// <summary>One closed selection contour. Rectangles retain the legacy fast path; polygons
/// are simple (possibly concave), finite and immutable for the duration of a gesture.</summary>
internal sealed class RegionShape
{
    internal const int MaxVertices = 256;
    private readonly Point[] _points;
    internal bool IsPolygon { get; }
    internal Rect Bounds { get; }
    internal IReadOnlyList<Point> Vertices => _points;

    private RegionShape(Point[] points, bool polygon)
    {
        _points = points;
        IsPolygon = polygon;
        Bounds = BoundsOf(points);
    }

    internal static Rect BoundsOf(IReadOnlyList<Point> pts)
    {
        double left = pts.Min(p => p.X), top = pts.Min(p => p.Y);
        return new Rect(left, top, pts.Max(p => p.X) - left, pts.Max(p => p.Y) - top);
    }

    internal static RegionShape Rectangle(Rect bounds) => new(
        new[] { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft }, false);

    internal static bool TryPolygon(IEnumerable<Point> points, out RegionShape shape, double minimumArea = 0.5)
    {
        shape = null;
        var pts = points.Take(MaxVertices + 1).ToArray();
        if (pts.Length < 3 || pts.Length > MaxVertices ||
            pts.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) ||
            Math.Abs(SignedArea(pts)) < minimumArea)
            return false;
        for (int i = 0; i < pts.Length; i++)
        {
            if (Near(pts[i], pts[(i + 1) % pts.Length])) return false;
            var incoming = pts[i] - pts[(i + pts.Length - 1) % pts.Length];
            var outgoing = pts[(i + 1) % pts.Length] - pts[i];
            if (Math.Abs(Cross(incoming, outgoing)) < Epsilon &&
                incoming.X * outgoing.X + incoming.Y * outgoing.Y < 0) return false;
            for (int j = i + 1; j < pts.Length; j++)
            {
                if (j == i + 1 || (i == 0 && j == pts.Length - 1)) continue;
                if (SegmentsTouch(pts[i], pts[(i + 1) % pts.Length], pts[j], pts[(j + 1) % pts.Length]))
                    return false;
            }
        }
        shape = new RegionShape(pts, true);
        return true;
    }

    internal static double SignedArea(IReadOnlyList<Point> pts)
    {
        if (pts.Count < 3) return 0;
        var origin = pts[0]; double area = 0;
        for (int i = 1; i < pts.Count - 1; i++)
            area += Cross(pts[i] - origin, pts[i + 1] - origin);
        return area / 2;
    }

    private const double Epsilon = 1e-8;
    private static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
    internal static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    internal static bool Near(Point a, Point b) => Distance(a, b) < Epsilon;
    private static bool OnSegment(Point p, Point a, Point b)
    {
        if (Math.Abs(Cross(b - a, p - a)) > Epsilon * Math.Max(1, Distance(a, b))) return false;
        return p.X >= Math.Min(a.X, b.X) - Epsilon && p.X <= Math.Max(a.X, b.X) + Epsilon &&
            p.Y >= Math.Min(a.Y, b.Y) - Epsilon && p.Y <= Math.Max(a.Y, b.Y) + Epsilon;
    }

    internal static bool SegmentsTouch(Point a, Point b, Point c, Point d)
    {
        double abC = Cross(b - a, c - a), abD = Cross(b - a, d - a);
        double cdA = Cross(d - c, a - c), cdB = Cross(d - c, b - c);
        if (((abC > 0 && abD < 0) || (abC < 0 && abD > 0)) &&
            ((cdA > 0 && cdB < 0) || (cdA < 0 && cdB > 0))) return true;
        return OnSegment(c, a, b) || OnSegment(d, a, b) || OnSegment(a, c, d) || OnSegment(b, c, d);
    }

    internal static bool Contains(IReadOnlyList<Point> pts, Point p)
    {
        bool inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
        {
            var a = pts[j]; var b = pts[i];
            if (OnSegment(p, a, b)) return true;
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y))
                inside = !inside;
        }
        return inside;
    }

    internal bool Contains(Point p) => IsPolygon ? Contains(_points, p) : Bounds.Contains(p);

    internal static bool PolygonsIntersect(IReadOnlyList<Point> a, IReadOnlyList<Point> b)
    {
        if (a.Count < 3 || b.Count < 3 || !BoundsOf(a).Intersects(BoundsOf(b))) return false;
        if (Contains(a, b[0]) || Contains(b, a[0])) return true;
        for (int i = 0; i < a.Count; i++)
        for (int j = 0; j < b.Count; j++)
            if (SegmentsTouch(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count])) return true;
        return false;
    }

    internal StreamGeometry Geometry => GeometryOf(_points, true);

    internal static StreamGeometry GeometryOf(IReadOnlyList<Point> points, bool closed)
    {
        var g = new StreamGeometry();
        if (points.Count == 0) return g;
        using var c = g.Open();
        c.BeginFigure(points[0], closed);
        for (int i = 1; i < points.Count; i++) c.LineTo(points[i]);
        c.EndFigure(closed);
        return g;
    }
}
