using System;
using System.Runtime.InteropServices;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Prisc.Drawing.Graphics
{
    // Test the actual alpha of an object's ink inside the swept brush; pointer hit boxes
    // are intentionally larger than the drawing, and would erase empty spaces of text,
    // paths, dashed lines and transparent images. Work in bounded 128px tiles, not a
    // full-document bitmap. Every bitmap is ephemeral and no pixel data is persisted.
    internal static class EraseCoverage
    {
        internal static bool TouchesInk(GraphicBase graphic, Point a, Point b, double width, bool square)
        {
            var frame = new EraseMask.Frame(Matrix.Identity, 1, 1);
            var brush = EraseMask.BuildHoles(frame,
                new[] { new EraseStroke(a == b ? new[] { a } : new[] { a, b }, width, 1, 1, square) });
            return TouchesInk(graphic,brush);
        }

        internal static bool TouchesEffect(GraphicImage image,GraphicImage.ObscuredShape[] baseline,int index,
            Point a,Point b,double width,bool square)
        {
            var shape=baseline[index];
            var brush=EraseMask.BuildHoles(new EraseMask.Frame(Matrix.Identity,1,1),
                [new EraseStroke(a==b?[a]:[a,b],width,1,1,square)]);
            if(brush==null)return false;
            var visible=ObscureEraseMask.Visible(shape);
            var zero=image.ObscureToCanvas(default);
            var x=image.ObscureToCanvas(new Point(1,0))-zero;
            var y=image.ObscureToCanvas(new Point(0,1))-zero;
            visible.Transform=new MatrixTransform(new Matrix(x.X,x.Y,y.X,y.Y,zero.X,zero.Y));
            var contact=new CombinedGeometry(GeometryCombineMode.Intersect,brush,visible);
            if(!TouchesInk(image,contact))return false;
            if(shape.Mode==ObscureMode.Solid ||
               (index==baseline.Length-1 && ReferenceEquals(baseline,image.ObscuredShapes)))return true;

            // Later masks can introduce alpha over a wholly transparent earlier mask
            // (e.g. Solid above a blur on an empty part of a PNG). Do not count the
            // later mask's alpha as the earlier effect's own. First test the inexpensive
            // raw image tile; only transparent ambiguous cases reconstruct the effect
            // prefix. The replica shares decoded source pixels and never joins a scene.
            var replica=image.CreateObscureCoverageReplica();
            try
            {
                if(TouchesInk(replica,contact))return true;
                replica.ObscuredShapes=baseline.Take(index+1).ToArray();
                return TouchesInk(replica,contact);
            }
            finally {replica.TrimTransientCaches();}
        }

        private static bool TouchesInk(GraphicBase graphic,Geometry brush)
        {
            if (brush == null) return false;
            // Do the subtraction before rasterization. Two coincident antialiased clip
            // boundaries otherwise multiply imperfect alpha and report phantom new ink
            // when the user clicks exactly the same round hole twice.
            if (graphic.ErasureHoles() is { } holes)
                brush = new CombinedGeometry(GeometryCombineMode.Exclude,brush,holes);
            var bounds = graphic.Bounds.Inflate(Math.Max(2, graphic.LineWidth + 2)).Intersect(brush.Bounds);
            if (bounds.Width <= 0 || bounds.Height <= 0 || !double.IsFinite(bounds.X) ||
                !double.IsFinite(bounds.Y) || !double.IsFinite(bounds.Right) || !double.IsFinite(bounds.Bottom) ||
                bounds.X<int.MinValue || bounds.Y<int.MinValue || bounds.Right>=int.MaxValue || bounds.Bottom>=int.MaxValue) return false;
            int x0 = (int)Math.Floor(bounds.Left), y0 = (int)Math.Floor(bounds.Top);
            int x1 = (int)Math.Ceiling(bounds.Right), y1 = (int)Math.Ceiling(bounds.Bottom);
            const int tileSize = 128;
            for (int y = y0; y < y1; y += tileSize)
                for (int x = x0; x < x1; x += tileSize)
                {
                    int w = Math.Min(tileSize, x1 - x), h = Math.Min(tileSize, y1 - y);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(w,h), new Vector(96,96));
                    using (var ctx = bitmap.CreateDrawingContext())
                    using (ctx.PushTransform(Matrix.CreateTranslation(-x,-y)))
                    using (ctx.PushGeometryClip(brush))
                        graphic.DrawObject(ctx);

                    var pixels = new byte[w*h*4];
                    var pin = GCHandle.Alloc(pixels,GCHandleType.Pinned);
                    try { bitmap.CopyPixels(new PixelRect(0,0,w,h),pin.AddrOfPinnedObject(),pixels.Length,w*4); }
                    finally { pin.Free(); }
                    // Both BGRA and RGBA 32-bit formats have alpha in byte 3.
                    for (int i = 3; i < pixels.Length; i += 4)
                        if (pixels[i] != 0) return true;
                }
            return false;
        }
    }
}
