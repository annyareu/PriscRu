using System.Collections.Generic;
using System.Linq;
using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Prisc.Config;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Rendering;

/// <summary>Inward smoothstep opacity, measured against the actual four sides of a
/// blur selection, not the source bitmap or its clipped intersection with the image.
/// The x metric converts source pixels into the relative canvas aspect; translation,
/// rotation, mirroring and uniform scaling need no new cache.</summary>
internal readonly struct BlurFeather
{
    private readonly Edge _a, _b, _c, _d;
    private readonly double _band;
    private readonly Point[] _polygon;
    private readonly double _aspect;

    private BlurFeather(Edge a, Edge b, Edge c, Edge d, double band)
        => (_a, _b, _c, _d, _band, _polygon, _aspect) = (a, b, c, d, band, null, 1);

    private BlurFeather(Point[] polygon, double aspect, double band)
        => (_a, _b, _c, _d, _band, _polygon, _aspect) = (default, default, default, default, band, polygon, aspect);

    internal static double Normalize(double value)
        => double.IsFinite(value) ? Math.Clamp(value, 0, SavedToolSettings.MaxBlurFeatherPercent) : 0;

    internal static bool SameAspect(double a, double b)
        => a > 0 && b > 0 && Math.Abs(a / b - 1) < 1e-9;

    // Signed perpendicular distance in relative canvas units (positive inside).
    private readonly record struct Edge(double A, double B, double C)
    {
        internal double At(double x, double y) => A * x + B * y + C;

        internal static bool TryCreate(Point p, Point q, Point interior, double xScale, out Edge edge)
        {
            double dx = (q.X - p.X) * xScale, dy = q.Y - p.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            edge = default;
            if (!Double.IsFinite(length) || length < 1e-9) return false;
            double a = -dy / length * xScale, b = dx / length, c = -a * p.X - b * p.Y;
            edge = new Edge(a, b, c);
            double distance = edge.At(interior.X, interior.Y);
            if (!Double.IsFinite(distance) || Math.Abs(distance) < 1e-9) return false;
            if (distance < 0) edge = new Edge(-a, -b, -c);
            return true;
        }
    }

    internal static bool TryCreate(GraphicImage.ObscuredShape shape, double aspect, out BlurFeather feather)
    {
        feather = default;
        var fraction = Normalize(shape.FeatherPercent) / 100;
        if (fraction <= 0 || !Double.IsFinite(aspect) || aspect <= 0) return false;
        if (GraphicImage.HasPolygon(shape))
        {
            // Concave regions have no intersection of four half-planes. Measure inside
            // distance to actual finite edges. A rotation-invariant minimum enclosing
            // width in canvas metric gives the polygon analogue of the rectangle's short side.
            var points = GraphicImage.ShapePoints(shape).Select(p => new Point(p.X * aspect, p.Y)).ToArray();
            double width = MinimumWidth(points);
            double polygonBand = width * fraction;
            if (!double.IsFinite(polygonBand) || polygonBand <= 0) return false;
            feather = new BlurFeather(points, aspect, polygonBand);
            return true;
        }
        // A selected rectangle in canvas coordinates becomes a parallelogram in image pixels.
        // Its short side is the shorter perpendicular altitude in the canvas metric, also
        // meaningful after a later nonuniform stretch. Do not truncate to the image bounds.
        if (!Edge.TryCreate(shape.P0, shape.P1, shape.P3, aspect, out var a) ||
            !Edge.TryCreate(shape.P1, shape.P2, shape.P0, aspect, out var b) ||
            !Edge.TryCreate(shape.P2, shape.P3, shape.P1, aspect, out var c) ||
            !Edge.TryCreate(shape.P3, shape.P0, shape.P2, aspect, out var d))
            return false;
        var band = Math.Min(Math.Min(a.At(shape.P3.X, shape.P3.Y), b.At(shape.P0.X, shape.P0.Y)),
                            Math.Min(c.At(shape.P1.X, shape.P1.Y), d.At(shape.P2.X, shape.P2.Y))) * fraction;
        if (!Double.IsFinite(band) || band <= 0) return false;
        feather = new BlurFeather(a, b, c, d, band);
        return true;
    }

    private static double MinimumWidth(Point[] points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        static double Cross(Point a, Point b, Point c)
        {
            var ab = b - a; var ac = c - a;
            return ab.X * ac.Y - ab.Y * ac.X;
        }
        var hull = new List<Point>();
        foreach (var p in sorted)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        int lower = hull.Count;
        for (int i = sorted.Length - 2; i >= 0; i--)
        {
            var p = sorted[i];
            while (hull.Count > lower && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        if (hull.Count < 4) return 0;
        hull.RemoveAt(hull.Count - 1); // duplicated start
        double width = double.PositiveInfinity;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i]; var edge = hull[(i + 1) % hull.Count] - a;
            var len = Math.Sqrt(edge.X * edge.X + edge.Y * edge.Y);
            if (len <= 1e-12) continue;
            double far = 0;
            foreach (var p in hull)
            {
                var v = p - a;
                far = Math.Max(far, Math.Abs(edge.X * v.Y - edge.Y * v.X) / len);
            }
            width = Math.Min(width, far);
        }
        return width;
    }

    private double PolygonDistance(Point p)
    {
        if (!RegionShape.Contains(_polygon, p)) return 0;
        double squared = double.PositiveInfinity;
        for (int i = 0; i < _polygon.Length; i++)
        {
            var a = _polygon[i]; var b = _polygon[(i + 1) % _polygon.Length];
            var edge = b - a; var v = p - a;
            double denom = edge.X * edge.X + edge.Y * edge.Y;
            if (denom <= 1e-20) continue;
            double t = Math.Clamp((v.X * edge.X + v.Y * edge.Y) / denom, 0, 1);
            var d = v - edge * t;
            squared = Math.Min(squared, d.X * d.X + d.Y * d.Y);
        }
        return Math.Sqrt(squared);
    }

    internal double Weight(double x, double y)
    {
        double distance = _polygon != null ? PolygonDistance(new Point(x * _aspect, y)) :
            Math.Min(Math.Min(_a.At(x, y), _b.At(x, y)),
                     Math.Min(_c.At(x, y), _d.At(x, y)));
        if (distance <= 0) return 0;
        if (distance >= _band) return 1;
        var t = distance / _band;
        return t * t * (3 - 2 * t);
    }

    internal void Apply(byte[] premultiplied, PixelRect region)
    {
        for (int y = 0; y < region.Height; y++)
        for (int x = 0; x < region.Width; x++)
        {
            double weight = Weight(region.X + x + 0.5, region.Y + y + 0.5);
            if (weight >= 1) continue; // full-strength Gaussian core is byte-identical.
            int at = (y * region.Width + x) * 4;
            // Color AND alpha must be scaled together. Scaling only alpha corrupts premul
            // and produces bright edges; this interpolates towards the prior composite.
            for (int channel = 0; channel < 4; channel++)
                premultiplied[at + channel] = (byte)Math.Round(premultiplied[at + channel] * weight);
        }
    }

    internal Bitmap CreateOpacityMask(PixelRect region)
    {
        int stride = checked(region.Width * 4);
        var bytes = new byte[checked(stride * region.Height)];
        for (int y = 0; y < region.Height; y++)
        for (int x = 0; x < region.Width; x++)
        {
            var a = (byte)Math.Round(255 * Weight(region.X + x + 0.5, region.Y + y + 0.5));
            int at = y * stride + x * 4;
            bytes[at] = bytes[at + 1] = bytes[at + 2] = bytes[at + 3] = a;
        }
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pin.AddrOfPinnedObject(),
                                region.Size, new Vector(96, 96), stride); }
        finally { pin.Free(); }
    }
}
