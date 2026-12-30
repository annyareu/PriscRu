using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;

namespace Prisc.Drawing.Graphics
{
    // One eraser gesture in the canvas units used at capture, plus an affine map into
    // this effect's image pixels. Keeping the map rather than image-sized PNG copies
    // preserves actual round/square footprints under a stretched, flipped or rotated
    // image, and lets the hole follow subsequent independent effect transforms.
    public sealed record ObscureEraseStroke(Point[] Points, double Width,
        Point Origin, Point AxisX, Point AxisY, bool Square = false,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        ObscureEraseClip Clip = null);

    // Where the source bitmap was actually visible at capture. In effect-local
    // image coordinates this rectangle may rotate/shear together with the hole.
    // Fractional radii are in its own unit rectangle, so rounded crop corners move too.
    public sealed record ObscureEraseClip(Point Origin,Point AxisX,Point AxisY,double RadiusX,double RadiusY);

    internal static class ObscureEraseMask
    {
        private static readonly ConditionalWeakTable<ObscureEraseStroke[], Geometry> Cache = new();
        private static bool Finite(Point p) => double.IsFinite(p.X) && double.IsFinite(p.Y);

        private static Geometry StrokeGeometry(ObscureEraseStroke stroke)
        {
            if (stroke?.Points is not { Length: > 0 } points ||
                points.Any(p => !Finite(p)) || !double.IsFinite(stroke.Width) || stroke.Width <= 0 ||
                !Finite(stroke.Origin) || !Finite(stroke.AxisX) || !Finite(stroke.AxisY))
                return null;
            var u = stroke.AxisX - stroke.Origin; var v = stroke.AxisY - stroke.Origin;
            double det = u.X * v.Y - u.Y * v.X;
            if (!double.IsFinite(det) || Math.Abs(det) < 1e-14) return null;
            var transform = new Matrix(u.X,u.Y,v.X,v.Y,stroke.Origin.X,stroke.Origin.Y);
            // Reuse the same round/square sweep as the complete R076 eraser.
            var hole=EraseMask.BuildHoles(new EraseMask.Frame(transform,1,1),
                [new EraseStroke(points,stroke.Width,1,1,stroke.Square,0)]);
            if(stroke.Clip is not {} clip || hole==null) return hole;
            if(!Finite(clip.Origin)||!Finite(clip.AxisX)||!Finite(clip.AxisY)||
               !double.IsFinite(clip.RadiusX)||!double.IsFinite(clip.RadiusY)) return null;
            var cu=clip.AxisX-clip.Origin;var cv=clip.AxisY-clip.Origin;
            var clipGeometry=new RectangleGeometry(new Rect(0,0,1,1),
                Math.Clamp(clip.RadiusX,0,.5),Math.Clamp(clip.RadiusY,0,.5))
            {Transform=new MatrixTransform(new Matrix(cu.X,cu.Y,cv.X,cv.Y,clip.Origin.X,clip.Origin.Y))};
            return new CombinedGeometry(GeometryCombineMode.Intersect,hole,clipGeometry);
        }

        private static Geometry Holes(ObscureEraseStroke[] strokes)
        {
            if (strokes is not { Length: > 0 }) return null;
            return Cache.GetValue(strokes, keys =>
            {
                Geometry result = null;
                foreach (var stroke in keys)
                {
                    var g = StrokeGeometry(stroke);
                    if (g != null) result = result == null ? g : new CombinedGeometry(GeometryCombineMode.Union,result,g);
                }
                // Cache a non-null empty geometry for a malformed legacy/imported mask.
                // Invalid strokes must never erase additional artwork.
                return result ?? new StreamGeometry();
            });
        }

        internal static Geometry Visible(GraphicImage.ObscuredShape shape)
        {
            var outline=RegionShape.GeometryOf(GraphicImage.ShapePoints(shape),true);
            var holes=Holes(shape.EraseStrokes);
            return holes == null ? outline : new CombinedGeometry(GeometryCombineMode.Exclude,outline,holes);
        }

        internal static bool IsHole(GraphicImage.ObscuredShape shape, Point imagePixel) =>
            Holes(shape.EraseStrokes)?.FillContains(imagePixel) == true;

        // Transform from immutable snapshots for handle drags. No resampling or
        // repeated resizing of already transformed holes; a no-op returns the same array.
        internal static bool TryTransform(ObscureEraseStroke[] strokes, Func<Point,Point> map,
            out ObscureEraseStroke[] transformed)
        {
            transformed=strokes;
            if (strokes is not { Length: > 0 }) return true;
            var result = strokes.Select(s => s == null ? null : s with
            { Origin=map(s.Origin), AxisX=map(s.AxisX), AxisY=map(s.AxisY),
              Clip=s.Clip is {} clip ? clip with {Origin=map(clip.Origin),AxisX=map(clip.AxisX),AxisY=map(clip.AxisY)}:null }).ToArray();
            if (result.Any(s => s != null && (!Finite(s.Origin) || !Finite(s.AxisX) || !Finite(s.AxisY) ||
                 (s.Clip is {} c && (!Finite(c.Origin)||!Finite(c.AxisX)||!Finite(c.AxisY))))))
                return false;
            transformed=result.SequenceEqual(strokes) ? strokes : result;
            return true;
        }

        internal static bool TryAppend(GraphicImage image, GraphicImage.ObscuredShape shape,
            IReadOnlyList<Point> canvasPoints, double width, bool square, out GraphicImage.ObscuredShape updated)
        {
            updated=shape;
            // Locks on the underlying image protect its geometry, the original is commonly
            // locked by default. An independent effect has its own lock. Never edit hidden,
            // crop-editing or fully transparent images.
            if (shape.Locked || image.Hidden || image.Editing || image.OpacityPercent<=0 ||
                image.UnrotatedBounds.Width<=0 || image.UnrotatedBounds.Height<=0 ||
                !double.IsFinite(width) || width<1 || width>512 || canvasPoints == null || canvasPoints.Count==0)
                return false;

            var world=canvasPoints.Select(p=>square && width==1
                ? new Point(Math.Floor(p.X)+.5,Math.Floor(p.Y)+.5) : p).ToArray();
            if (world.Any(p=>!Finite(p))) return false;
            var a=world[0];
            Point Offset(Point p) => new(p.X-a.X,p.Y-a.Y);
            // Capture and retain the crop. A gesture crossing a clipped-out part of an
            // effect must not create a surprise hole there if that image is recropped later.
            var bitmapRect=new Rect(0,0,image.BitmapPixelWidth,image.BitmapPixelHeight);
            var crop=image.Crop.Width>0 && image.Crop.Height>0 ? image.Crop.ToRect() : bitmapRect;
            var drawn=image.UnrotatedBounds;
            double radius=image.DrawnCornerRadius(drawn,crop);
            var savedClip=new ObscureEraseClip(crop.TopLeft,crop.TopRight,crop.BottomLeft,
                radius/drawn.Width,radius/drawn.Height);
            var stroke=new ObscureEraseStroke(world.Select(Offset).ToArray(),width,
                image.CanvasToObscure(a),image.CanvasToObscure(a+new Vector(1,0)),
                image.CanvasToObscure(a+new Vector(0,1)),square,savedClip);
            var hole=StrokeGeometry(stroke);
            if(hole==null)return false;

            // Limit contact to the actual visible image crop, including rounded corners.
            // A mask outside the crop or an already erased area acquires no redundant
            // history record. The effect's defined region remains editable even on a flat
            // background whose blurred pixels happen to equal the raw pixels.
            var clip=new RectangleGeometry(crop,radius*crop.Width/drawn.Width,radius*crop.Height/drawn.Height);

            var visible=new CombinedGeometry(GeometryCombineMode.Intersect,Visible(shape),clip);
            if (crop!=bitmapRect)
                visible=new CombinedGeometry(GeometryCombineMode.Intersect,visible,new RectangleGeometry(bitmapRect));
            var covered=new CombinedGeometry(GeometryCombineMode.Intersect,visible,hole).Bounds;
            if(covered.Width<=1e-8 || covered.Height<=1e-8) return false;

            updated=shape with { EraseStrokes=(shape.EraseStrokes??[]).Append(stroke).ToArray() };
            return true;
        }
    }
}
