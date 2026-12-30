using System.Collections.Generic;
using Avalonia;

namespace Prisc.Drawing.Tools;

/// <summary>Click-to-click polygon input shared by region clipping and hiding. A draft is
/// transient UI state, never a document graphic, and only explicit closing commits it.</summary>
internal sealed class PolygonDraft
{
    private readonly List<Point> _points = new();
    internal IReadOnlyList<Point> Points => _points;
    internal bool HasPending => _points.Count != 0;
    internal Point? Preview { get; private set; }

    internal bool Click(Point p, double closeRadius, int clickCount, out RegionShape completed)
    {
        completed = null;
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) ||
            (_points.Count == 0 && clickCount > 1)) return false;
        if (_points.Count >= 3 && RegionShape.Distance(p, _points[0]) <= closeRadius)
            return Close(out completed);
        if (_points.Count == 2 && RegionShape.Near(p, _points[0])) return false;
        if (_points.Count > 0)
        {
            var a = _points[^1];
            if (RegionShape.Near(a, p))
                return clickCount > 1 && Close(out completed);
            if (_points.Count >= RegionShape.MaxVertices) return false;
            // Do not add a crossing edge. Closing is validated separately.
            for (int i = 0; i < _points.Count - 2; i++)
                if (RegionShape.SegmentsTouch(a, p, _points[i], _points[i + 1])) return false;
        }
        _points.Add(p);
        Preview = p;
        return clickCount > 1 && Close(out completed);
    }

    internal void Update(Point p) => Preview = p;

    internal void StepBack()
    {
        if (_points.Count > 0) _points.RemoveAt(_points.Count - 1);
        Preview = HasPending ? _points[^1] : null;
    }

    internal bool Close(out RegionShape shape)
    {
        if (!RegionShape.TryPolygon(_points, out shape)) return false;
        Cancel();
        return true;
    }

    internal void Cancel() { _points.Clear(); Preview = null; }
}
