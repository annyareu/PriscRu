using System.Linq;
using System;
using System.Collections.Generic;
using Avalonia;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.History
{
    /// <summary>
    /// Per-field-type capture/compare/diff behavior for the history delta engine (final-design
    /// §B.1). A codec must satisfy two contracts:
    /// <list type="number">
    /// <item><b>Capture</b> deep-copies mutable reference values (List&lt;Point&gt;,
    /// ObscuredShape[]) so a stored record can never be mutated through the live graphic, and is
    /// also used when writing a record back into a live instance for the same reason.</item>
    /// <item><b>AreEqual/EmitPaths</b> must agree EXACTLY with what
    /// <see cref="UndoManager.GetChangedNodes"/> reports over the serialized JSON — the change-set
    /// grammar drives the undo merge decision, and the JSON diff remains the DEBUG parity oracle.
    /// That is why doubles compare bitwise (the serializer's shortest-round-trip text is injective
    /// on bit patterns, so 0.0 vs -0.0 is a JSON-visible change) and why list/array codecs emit
    /// the same positional "item.N" (and nested member) paths as DiffChildren.</item>
    /// </list>
    /// </summary>
    internal interface IFieldCodec
    {
        /// <summary>Snapshot of a field value; deep-copies mutable reference types.</summary>
        object Capture(object value);

        /// <summary>True when the serialized JSON of both values would be identical.</summary>
        bool AreEqual(object before, object after);

        /// <summary>
        /// Adds the changed-path set for this field, rooted at <paramref name="prefix"/>
        /// ("root/Graphics/&lt;id&gt;/&lt;jsonName&gt;"), matching DiffChildren's grammar.
        /// </summary>
        void EmitPaths(string prefix, object before, object after, SortedSet<string> changes);
    }

    internal static class FieldCodec
    {
        private static readonly IFieldCodec _scalar = new ScalarCodec();
        private static readonly IFieldCodec _double = new DoubleCodec();
        private static readonly IFieldCodec _point = new PointCodec();
        private static readonly IFieldCodec _size = new SizeCodec();
        private static readonly IFieldCodec _rect = new RectCodec();
        private static readonly IFieldCodec _obscuredShapes = new ObscuredShapeArrayCodec();
        private static readonly IFieldCodec _pathAnchors = new PathAnchorArrayCodec();
        private static readonly IFieldCodec _brushSamples = new BrushSampleArrayCodec();
        private static readonly IFieldCodec _eraseStrokes = new EraseStrokeArrayCodec();
        private static readonly IFieldCodec _points = new PointArrayCodec();

        public static IFieldCodec ForType(Type fieldType)
        {
            if (fieldType == typeof(double)) return _double;
            if (fieldType == typeof(Point)) return _point;
            if (fieldType == typeof(Size)) return _size;
            if (fieldType == typeof(Rect)) return _rect;
            if (fieldType == typeof(GraphicImage.ObscuredShape[])) return _obscuredShapes;
            if (fieldType == typeof(PathAnchor[])) return _pathAnchors;
            if (fieldType == typeof(GraphicBrush.Sample[])) return _brushSamples;
            if (fieldType == typeof(EraseStroke[])) return _eraseStrokes;
            if (fieldType == typeof(Point[])) return _points;

            // every remaining persisted field type today (string, bool, int, Color, PixelRect,
            // font enums) serializes to a single leaf and has value/ordinal equality semantics.
            // A new mutable container type needs its own codec or history records would alias the
            // live value — fail loudly at map construction rather than corrupt silently.
            if (fieldType.IsArray ||
                (fieldType.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(fieldType) && fieldType != typeof(string)))
            {
                throw new InvalidOperationException(
                    $"No history field codec is registered for '{fieldType}'. Add one to FieldCodec.ForType " +
                    "(it must deep-copy on capture and reproduce the GetChangedNodes path grammar).");
            }

            return _scalar;
        }

        // bitwise: shortest-round-trip formatting is injective on non-NaN bit patterns, so this is
        // exactly "the serialized text differs" (unlike ==, which treats 0.0 and -0.0 as equal)
        internal static bool DoubleEquals(double a, double b) =>
            BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        internal static bool PointEquals(Point a, Point b) =>
            DoubleEquals(a.X, b.X) && DoubleEquals(a.Y, b.Y);

        private sealed class ScalarCodec : IFieldCodec
        {
            public object Capture(object value) => value; // immutable (string/boxed value type)

            public bool AreEqual(object before, object after) => Equals(before, after);

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (!AreEqual(before, after))
                    changes.Add(prefix);
            }
        }

        private sealed class DoubleCodec : IFieldCodec
        {
            public object Capture(object value) => value;

            public bool AreEqual(object before, object after) => DoubleEquals((double)before, (double)after);

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (!AreEqual(before, after))
                    changes.Add(prefix);
            }
        }

        private sealed class PointCodec : IFieldCodec
        {
            public object Capture(object value) => value;

            public bool AreEqual(object before, object after) => PointEquals((Point)before, (Point)after);

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (!AreEqual(before, after))
                    changes.Add(prefix);
            }
        }

        private sealed class SizeCodec : IFieldCodec
        {
            public object Capture(object value) => value;

            public bool AreEqual(object before, object after)
            {
                var a = (Size)before;
                var b = (Size)after;
                return DoubleEquals(a.Width, b.Width) && DoubleEquals(a.Height, b.Height);
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (!AreEqual(before, after))
                    changes.Add(prefix);
            }
        }

        private sealed class RectCodec : IFieldCodec
        {
            public object Capture(object value) => value;

            public bool AreEqual(object before, object after)
            {
                var a = (Rect)before;
                var b = (Rect)after;
                return DoubleEquals(a.X, b.X) && DoubleEquals(a.Y, b.Y) &&
                       DoubleEquals(a.Width, b.Width) && DoubleEquals(a.Height, b.Height);
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (!AreEqual(before, after))
                    changes.Add(prefix);
            }
        }

        private sealed class PointArrayCodec : IFieldCodec
        {
            public object Capture(object value) => value == null ? null : ((Point[])value).Clone();
            public bool AreEqual(object before, object after)
            {
                var b = (Point[])before; var a = (Point[])after;
                if (b == null || a == null) return ReferenceEquals(b, a);
                if (b.Length != a.Length) return false;
                for (int i = 0; i < b.Length; i++) if (!PointEquals(b[i], a[i])) return false;
                return true;
            }
            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                var b = (Point[])before; var a = (Point[])after;
                if (b == null || a == null)
                {
                    if (!ReferenceEquals(b, a)) changes.Add(prefix);
                    return;
                }
                for (int i = 0; i < Math.Max(b.Length, a.Length); i++)
                    if (i >= b.Length || i >= a.Length || !PointEquals(b[i], a[i]))
                        changes.Add(prefix + "/item." + i);
            }
        }

        /// <summary>
        /// GraphicImage._obscuredShapes. Each element serializes as an object (no "id" property →
        /// positional "item.N" key), so DiffChildren recurses per element into the record's
        /// serialized properties: P0..P3 ("x,y" leaves), BlurRadius and Mode (an enum string leaf).
        /// </summary>
        private sealed class ObscuredShapeArrayCodec : IFieldCodec
        {
            public object Capture(object value) =>
                value == null ? null : ((GraphicImage.ObscuredShape[])value).Select(s => s with
                    { Vertices = s.Vertices == null ? null : (Point[])s.Vertices.Clone(),
                      EraseStrokes = s.EraseStrokes?.Select(stroke=>stroke == null ? null :
                          stroke with { Points=stroke.Points?.ToArray() }).ToArray() }).ToArray();

            public bool AreEqual(object before, object after)
            {
                var b = (GraphicImage.ObscuredShape[])before;
                var a = (GraphicImage.ObscuredShape[])after;
                if (b == null || a == null) return ReferenceEquals(b, a);
                if (b.Length != a.Length) return false;
                for (int i = 0; i < b.Length; i++)
                    if (!ShapeEquals(b[i], a[i]))
                        return false;
                return true;
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                var b = (GraphicImage.ObscuredShape[])before;
                var a = (GraphicImage.ObscuredShape[])after;
                if (b == null || a == null)
                {
                    if (!ReferenceEquals(b, a))
                        changes.Add(prefix);
                    return;
                }

                int min = Math.Min(b.Length, a.Length);
                int max = Math.Max(b.Length, a.Length);
                for (int i = 0; i < min; i++)
                {
                    var itemPrefix = prefix + "/item." + i;
                    if (!PointEquals(b[i].P0, a[i].P0)) changes.Add(itemPrefix + "/P0");
                    if (!PointEquals(b[i].P1, a[i].P1)) changes.Add(itemPrefix + "/P1");
                    if (!PointEquals(b[i].P2, a[i].P2)) changes.Add(itemPrefix + "/P2");
                    if (!PointEquals(b[i].P3, a[i].P3)) changes.Add(itemPrefix + "/P3");
                    if (!DoubleEquals(b[i].BlurRadius, a[i].BlurRadius)) changes.Add(itemPrefix + "/BlurRadius");
                    if (!DoubleEquals(b[i].FeatherPercent, a[i].FeatherPercent)) changes.Add(itemPrefix + "/FeatherPercent");
                    if (b[i].Mode != a[i].Mode) changes.Add(itemPrefix + "/Mode");
                    if (b[i].Locked != a[i].Locked) changes.Add(itemPrefix + "/Locked");
                    if (!String.Equals(b[i].OperationId, a[i].OperationId, StringComparison.Ordinal)) changes.Add(itemPrefix + "/OperationId");
                    EmitVertexPaths(itemPrefix + "/Vertices", b[i].Vertices, a[i].Vertices, changes);
                    EmitObscureErasePaths(itemPrefix + "/EraseStrokes", b[i].EraseStrokes, a[i].EraseStrokes, changes);
                }

                for (int i = min; i < max; i++)
                    changes.Add(prefix + "/item." + i);
            }

            private static bool VerticesEqual(Point[] before, Point[] after)
            {
                if (before == null || after == null) return ReferenceEquals(before, after);
                if (before.Length != after.Length) return false;
                for (int i = 0; i < before.Length; i++)
                    if (!PointEquals(before[i], after[i])) return false;
                return true;
            }

            private static void EmitVertexPaths(string prefix, Point[] before, Point[] after, SortedSet<string> changes)
            {
                if (before == null || after == null)
                {
                    if (!ReferenceEquals(before, after)) changes.Add(prefix);
                    return;
                }
                int min = Math.Min(before.Length, after.Length), max = Math.Max(before.Length, after.Length);
                for (int i = 0; i < min; i++)
                    if (!PointEquals(before[i], after[i])) changes.Add(prefix + "/item." + i);
                for (int i = min; i < max; i++) changes.Add(prefix + "/item." + i);
            }

            private static void EmitObscureErasePaths(string prefix,ObscureEraseStroke[] b,ObscureEraseStroke[] a,SortedSet<string> changes)
            {
                if(ReferenceEquals(b,a))return;
                if(b==null || a==null){changes.Add(prefix);return;}
                int min=Math.Min(b.Length,a.Length),max=Math.Max(b.Length,a.Length);
                for(int i=0;i<min;i++)
                {
                    if(ReferenceEquals(b[i],a[i]))continue;
                    var item=prefix+"/item."+i;
                    if(b[i]==null||a[i]==null){changes.Add(item);continue;}
                    if(!PointEquals(b[i].Origin,a[i].Origin))changes.Add(item+"/Origin");
                    if(!PointEquals(b[i].AxisX,a[i].AxisX))changes.Add(item+"/AxisX");
                    if(!PointEquals(b[i].AxisY,a[i].AxisY))changes.Add(item+"/AxisY");
                    if(!DoubleEquals(b[i].Width,a[i].Width))changes.Add(item+"/Width");
                    if(b[i].Square!=a[i].Square)changes.Add(item+"/Square");
                    EmitVertexPaths(item+"/Points",b[i].Points,a[i].Points,changes);
                    var bc=b[i].Clip;var ac=a[i].Clip;
                    if(!ReferenceEquals(bc,ac))
                    {
                        var clip=item+"/Clip";
                        if(bc==null||ac==null) changes.Add(clip);
                        else
                        {
                            if(!PointEquals(bc.Origin,ac.Origin))changes.Add(clip+"/Origin");
                            if(!PointEquals(bc.AxisX,ac.AxisX))changes.Add(clip+"/AxisX");
                            if(!PointEquals(bc.AxisY,ac.AxisY))changes.Add(clip+"/AxisY");
                            if(!DoubleEquals(bc.RadiusX,ac.RadiusX))changes.Add(clip+"/RadiusX");
                            if(!DoubleEquals(bc.RadiusY,ac.RadiusY))changes.Add(clip+"/RadiusY");
                        }
                    }
                }
                for(int i=min;i<max;i++)changes.Add(prefix+"/item."+i);
            }

            private static bool ObscureEraseEquals(ObscureEraseStroke[] a,ObscureEraseStroke[] b)
            {
                if(ReferenceEquals(a,b))return true;
                var differences=new SortedSet<string>(StringComparer.Ordinal);
                EmitObscureErasePaths("",a,b,differences);
                return differences.Count==0;
            }

            private static bool ShapeEquals(in GraphicImage.ObscuredShape x, in GraphicImage.ObscuredShape y) =>
                PointEquals(x.P0, y.P0) && PointEquals(x.P1, y.P1) && PointEquals(x.P2, y.P2) &&
                PointEquals(x.P3, y.P3) && DoubleEquals(x.BlurRadius, y.BlurRadius) && x.Mode == y.Mode
                && DoubleEquals(x.FeatherPercent, y.FeatherPercent) && x.Locked == y.Locked && String.Equals(x.OperationId, y.OperationId, StringComparison.Ordinal)
                && VerticesEqual(x.Vertices, y.Vertices) && ObscureEraseEquals(x.EraseStrokes,y.EraseStrokes);
        }

        /// <summary>
        /// GraphicPath._anchors. Same shape as the obscured shapes: each element is an object with
        /// no "id", so DiffChildren keys it positionally and recurses into P/In/Out ("x,y" leaves)
        /// and Smooth (a bool leaf).
        /// </summary>
        private sealed class PathAnchorArrayCodec : IFieldCodec
        {
            public object Capture(object value) =>
                value == null ? null : (PathAnchor[])((PathAnchor[])value).Clone();

            public bool AreEqual(object before, object after)
            {
                var b = (PathAnchor[])before;
                var a = (PathAnchor[])after;
                if (b == null || a == null) return ReferenceEquals(b, a);
                if (b.Length != a.Length) return false;
                for (int i = 0; i < b.Length; i++)
                    if (!AnchorEquals(b[i], a[i]))
                        return false;
                return true;
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                var b = (PathAnchor[])before;
                var a = (PathAnchor[])after;
                if (b == null || a == null)
                {
                    if (!ReferenceEquals(b, a))
                        changes.Add(prefix);
                    return;
                }

                int min = Math.Min(b.Length, a.Length);
                int max = Math.Max(b.Length, a.Length);
                for (int i = 0; i < min; i++)
                {
                    var itemPrefix = prefix + "/item." + i;
                    if (!PointEquals(b[i].P, a[i].P)) changes.Add(itemPrefix + "/P");
                    if (!PointEquals(b[i].In, a[i].In)) changes.Add(itemPrefix + "/In");
                    if (!PointEquals(b[i].Out, a[i].Out)) changes.Add(itemPrefix + "/Out");
                    if (b[i].Smooth != a[i].Smooth) changes.Add(itemPrefix + "/Smooth");
                }

                for (int i = min; i < max; i++)
                    changes.Add(prefix + "/item." + i);
            }

            private static bool AnchorEquals(in PathAnchor x, in PathAnchor y) =>
                PointEquals(x.P, y.P) && PointEquals(x.In, y.In) && PointEquals(x.Out, y.Out) && x.Smooth == y.Smooth;
        }

        /// <summary>
        /// GraphicBrush._samples. Each element is an object with no "id", keyed positionally,
        /// with P (an "x,y" leaf) and T (a double leaf).
        /// </summary>
        private sealed class BrushSampleArrayCodec : IFieldCodec
        {
            public object Capture(object value) =>
                value == null ? null : (GraphicBrush.Sample[])((GraphicBrush.Sample[])value).Clone();

            public bool AreEqual(object before, object after)
            {
                var b = (GraphicBrush.Sample[])before;
                var a = (GraphicBrush.Sample[])after;
                if (b == null || a == null) return ReferenceEquals(b, a);
                if (b.Length != a.Length) return false;
                for (int i = 0; i < b.Length; i++)
                    if (!SampleEquals(b[i], a[i]))
                        return false;
                return true;
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                var b = (GraphicBrush.Sample[])before;
                var a = (GraphicBrush.Sample[])after;
                if (b == null || a == null)
                {
                    if (!ReferenceEquals(b, a))
                        changes.Add(prefix);
                    return;
                }

                int min = Math.Min(b.Length, a.Length);
                int max = Math.Max(b.Length, a.Length);
                for (int i = 0; i < min; i++)
                {
                    var itemPrefix = prefix + "/item." + i;
                    if (!PointEquals(b[i].P, a[i].P)) changes.Add(itemPrefix + "/P");
                    if (!DoubleEquals(b[i].T, a[i].T)) changes.Add(itemPrefix + "/T");
                    if (b[i].StraightEnd != a[i].StraightEnd) changes.Add(itemPrefix + "/StraightEnd");
                }

                for (int i = min; i < max; i++)
                    changes.Add(prefix + "/item." + i);
            }

            private static bool SampleEquals(in GraphicBrush.Sample x, in GraphicBrush.Sample y) =>
                PointEquals(x.P, y.P) && DoubleEquals(x.T, y.T) && x.StraightEnd == y.StraightEnd;
        }

        private sealed class EraseStrokeArrayCodec : IFieldCodec
        {
            public object Capture(object value)
            {
                if (value is not EraseStroke[] strokes) return null;
                var copy = new EraseStroke[strokes.Length];
                for (int i = 0; i < strokes.Length; i++)
                    copy[i] = strokes[i] == null ? null : strokes[i] with
                    { Points = strokes[i].Points == null ? null : (Point[])strokes[i].Points.Clone() };
                return copy;
            }

            public bool AreEqual(object before, object after)
            {
                if (ReferenceEquals(before, after)) return true;
                if (before == null || after == null) return false;
                var changes = new SortedSet<string>(StringComparer.Ordinal);
                EmitPaths("", before, after, changes);
                return changes.Count == 0;
            }

            public void EmitPaths(string prefix, object before, object after, SortedSet<string> changes)
            {
                if (ReferenceEquals(before, after)) return;
                if (before is not EraseStroke[] b || after is not EraseStroke[] a)
                {
                    changes.Add(prefix);
                    return;
                }
                int min = Math.Min(b.Length, a.Length), max = Math.Max(b.Length, a.Length);
                for (int i=0; i<min; i++)
                {
                    string item = prefix + "/item." + i;
                    if (ReferenceEquals(b[i], a[i])) continue;
                    if (b[i] == null || a[i] == null) { changes.Add(item); continue; }
                    if (b[i].Square != a[i].Square) changes.Add(item + "/Square");
                    if (!DoubleEquals(b[i].BrushAngle,a[i].BrushAngle)) changes.Add(item + "/BrushAngle");
                    if (!DoubleEquals(b[i].Width, a[i].Width)) changes.Add(item + "/Width");
                    if (!DoubleEquals(b[i].RefWidth, a[i].RefWidth)) changes.Add(item + "/RefWidth");
                    if (!DoubleEquals(b[i].RefHeight, a[i].RefHeight)) changes.Add(item + "/RefHeight");
                    var bp = b[i].Points; var ap = a[i].Points;
                    if (ReferenceEquals(bp, ap)) continue;
                    if (bp == null || ap == null) { changes.Add(item + "/Points"); continue; }
                    int pmin = Math.Min(bp.Length, ap.Length), pmax = Math.Max(bp.Length, ap.Length);
                    for (int j=0; j<pmin; j++)
                        if (!PointEquals(bp[j], ap[j])) changes.Add(item + "/Points/item." + j);
                    for (int j=pmin; j<pmax; j++) changes.Add(item + "/Points/item." + j);
                }
                for (int i=min; i<max; i++) changes.Add(prefix + "/item." + i);
            }
        }
    }
}
