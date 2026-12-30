using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public class BlurFeatherTests
{
    static BlurFeatherTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static void Stripes(string path, byte alpha = 255)
    {
        using var bitmap = new SKBitmap(140, 100);
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
            bitmap.SetPixel(x, y, (x / 8) % 2 == 0 ? new SKColor(0,0,0,alpha) : new SKColor(255,255,255,alpha));
        using var raster = SKImage.FromBitmap(bitmap);
        using var encoded = raster.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }

    private static byte[] Render(DrawingCanvas canvas)
    {
        using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(null);
        int stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[bitmap.PixelSize.Height * stride];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pin.AddrOfPinnedObject(), pixels.Length, stride); }
        finally { pin.Free(); }
        return pixels;
    }
    private static int At(int x, int y) => (y * 140 + x) * 4;

    private static void Drag(DrawingCanvas canvas, Window window, Point a, Point b)
    {
        var pointer = new Pointer(42, PointerType.Mouse, true);
        var source = canvas.Children[0];
        Point Root(Point p) => canvas.TranslatePoint(p, window) ?? p;
        source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, Root(a), 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
        source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, window, Root(b), 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, Root(b), 2,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ActualSelectedBlurEditingUpdatesPixelsImmediatelyAndHistoryAndLegacyZero()
    {
        using var temp = new TempImage(out var path);
        Stripes(path);
        var defaults = SavedToolSettings.CreateDefault(ToolType.Pixelate);
        defaults.ObscureMode = ObscureMode.Blur;
        var canvas = new DrawingCanvas { ToolSettingsResolver = _ => defaults, KeepDrawingToolSelected = true, Tool = ToolType.Pixelate };
        var image = new GraphicImage(path, new Rect(0, 0, 140, 100), default) { Locked = true };
        canvas.GraphicsList.Add(image);
        canvas.AddCommandToHistory(false);
        var raw = Render(canvas);
        var window = new Window { Width = 600, Height = 400, Content = canvas };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Drag(canvas, window, new Point(20, 20), new Point(100, 60));
            Assert.Equal(5d, Assert.Single(image.ObscuredShapes).FeatherPercent);
            var defaultPixels = Render(canvas);
            canvas.Tool = ToolType.Pointer;
            Drag(canvas, window, new Point(50,40), new Point(50,40));
            var selected = Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.Equal(5d, canvas.BlurFeatherPercent);
            byte[] LivePixels(Point p)
            {
                Dispatcher.UIThread.RunJobs();
                // Use the headless surface's actual settled screen frame, not an export
                // or a new document render. The selection chrome itself remains on-screen.
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                var point = canvas.TranslatePoint(p, window).Value;
                var pixel = new byte[4];
                var pin = GCHandle.Alloc(pixel, GCHandleType.Pinned);
                try { frame.CopyPixels(new PixelRect((int)point.X,(int)point.Y,1,1),pin.AddrOfPinnedObject(),4,4); }
                finally { pin.Free(); }
                return pixel;
            }
            var previewBefore = LivePixels(new Point(50,40));
            canvas.BlurRadius = 3;
            var previewRadius = LivePixels(new Point(50,40));
            Assert.False(previewBefore.SequenceEqual(previewRadius));
            Assert.Same(selected, Assert.Single(canvas.GraphicsList.SelectedItems));
            var weaker = Render(canvas);
            Assert.False(defaultPixels.SequenceEqual(weaker));
            var originalRadius = image.ObscuredShapes[0].BlurRadius;
            canvas.BlurFeatherPercent = 0;
            Assert.Same(selected, Assert.Single(canvas.GraphicsList.SelectedItems));
            var hard = Render(canvas);
            var previewHard = LivePixels(new Point(50,24));
            canvas.BlurFeatherPercent = 25;
            var previewSoft = LivePixels(new Point(50,24));
            Assert.False(previewHard.SequenceEqual(previewSoft));
            Assert.Same(selected, Assert.Single(canvas.GraphicsList.SelectedItems));
            var soft = Render(canvas);
            Assert.Equal(25d, image.ObscuredShapes[0].FeatherPercent);
            Assert.Equal(5d, defaults.BlurFeatherPercent);
            Assert.Equal(8d, defaults.BlurRadius);
            Assert.False(hard.SequenceEqual(soft));
            Assert.Equal(hard[At(50,40)], soft[At(50,40)]);
            Assert.Equal(raw[At(50,19)], soft[At(50,19)]);
            Assert.True(soft[At(50,20)] < soft[At(50,24)]);
            Assert.True(soft[At(50,24)] < soft[At(50,29)]);
            Assert.InRange(Math.Abs(soft[At(50,29)] - hard[At(50,29)]), 0, 3);
            Assert.Equal((byte)255, soft[At(50,24)+3]);

            var bytes = GraphicsSerializer.SerializeToUtf8Bytes([image]);
            var clone = Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(bytes)));
            Assert.Equal(25d, clone.ObscuredShapes[0].FeatherPercent);
            var json = System.Text.Json.Nodes.JsonNode.Parse(bytes).AsArray();
            json[0]["obscuredShapes"].AsArray()[0].AsObject().Remove("FeatherPercent");
            var legacy = Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
                System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()))));
            Assert.Equal(0d, legacy.ObscuredShapes[0].FeatherPercent);
            var legacyCanvas = new DrawingCanvas { Tool = ToolType.None };
            legacyCanvas.GraphicsList.Add(legacy);
            Assert.Equal(hard, Render(legacyCanvas));
            canvas.Undo();
            Assert.NotEqual(25d, image.ObscuredShapes[0].FeatherPercent);
            canvas.Redo();
            Assert.Equal(25d, image.ObscuredShapes[0].FeatherPercent);
            Assert.Equal(originalRadius, image.ObscuredShapes[0].BlurRadius);
            Assert.Equal(soft, Render(canvas));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FeatherUsesSameWorldRectAcrossScaledRotatedAndFlippedImagesAndClipsOnlyRealSides()
    {
        using var temp = new TempImage(out var path);
        Stripes(path);
        var a = new GraphicImage(path, new Rect(10, 10, 280, 100), default);
        var b = new GraphicImage(path, new Rect(30, 0, 220, 180), new PixelRect(10,5,120,90), 0, -1, 1) { Angle=33 };
        var selection = new Rect(50, 25, 100, 40);
        foreach (var img in new[] {a,b})
        {
            img.AddObscuredArea(selection, 8, ObscureMode.Blur, "both", 25);
            var shape = Assert.Single(img.ObscuredShapes);
            var crop = img.Crop.Width > 0 ? img.Crop : new PixelRect(0,0,140,100);
            double aspect = (img.UnrotatedBounds.Width/crop.Width)/(img.UnrotatedBounds.Height/crop.Height);
            Assert.True(BlurFeather.TryCreate(shape, aspect, out var feather));
            double Weight(Point p) { var q = img.CanvasToObscure(p); return feather.Weight(q.X,q.Y); }
            Assert.Equal(0d, Weight(new Point(80, 24)), 8);
            Assert.Equal(.5, Weight(new Point(80, 30)), 8);
            Assert.Equal(1d, Weight(new Point(80,35)), 8);
            Assert.Equal(.5, Weight(new Point(145,45)), 8);
        }

        // A selected operation shared across differently transformed images is one edit.
        a.AddObscuredArea(new Rect(180,75,60,30),6,ObscureMode.Blur,"independent",7);
        var independent=a.ObscuredShapes[1];
        var canvas = new DrawingCanvas { Tool=ToolType.Pointer };
        canvas.GraphicsList.Add(a); canvas.GraphicsList.Add(b);
        canvas.AddCommandToHistory(false);
        var selected=Assert.IsType<GraphicObscureHandle>(canvas.ResolveObscureSelection(a,new Point(80,45)));
        Assert.Same(selected,Assert.Single(canvas.GraphicsList.SelectedItems));
        canvas.ResyncToolSettings();
        Assert.Equal(25d,canvas.BlurFeatherPercent);
        canvas.BlurFeatherPercent=12;
        Assert.Same(selected,Assert.Single(canvas.GraphicsList.SelectedItems));
        Assert.Equal(12d, a.ObscuredShapes[0].FeatherPercent);
        Assert.Equal(12d, b.ObscuredShapes[0].FeatherPercent);
        Assert.Equal(independent,a.ObscuredShapes[1]);
        canvas.Undo();
        Assert.Equal(25d, a.ObscuredShapes[0].FeatherPercent);
        Assert.Equal(25d, b.ObscuredShapes[0].FeatherPercent);
        canvas.Redo();
        Assert.Equal(12d, a.ObscuredShapes[0].FeatherPercent);
        Assert.Equal(12d, b.ObscuredShapes[0].FeatherPercent);
        Assert.Equal(independent,a.ObscuredShapes[1]);
    }

    [AvaloniaFact]
    public void OverlappingScaledRotatedImagesRenderConsistentBandInCanvasCoordinates()
    {
        using var temp=new TempImage(out var path);
        Stripes(path);
        var canvas=new DrawingCanvas { Tool=ToolType.None };
        var a=new GraphicImage(path,new Rect(0,0,180,120),default);
        var b=new GraphicImage(path,new Rect(100,-10,200,140),default,0,-1,1) { Angle=20 };
        canvas.GraphicsList.Add(a); canvas.GraphicsList.Add(b);
        var bounds=canvas.GraphicsList.ContentBounds;
        var left=(int)Math.Floor(bounds.Left); var top=(int)Math.Floor(bounds.Top);
        var width=(int)Math.Ceiling(bounds.Right)-left;
        int Offset(int x,int y)=>((y-top)*width+x-left)*4;
        var raw=Render(canvas);
        foreach(var img in new[]{a,b})
            img.AddObscuredArea(new Rect(35,35,230,60),6,ObscureMode.Blur,"both",0);
        var hard=Render(canvas);
        foreach(var img in new[]{a,b})
            img.ObscuredShapes=[img.ObscuredShapes[0] with { FeatherPercent=25 }];
        var soft=Render(canvas);
        // Same 15px inward band across different pixel scales and the overlap. At its
        // midpoint, the visible contrast change should be about half the hard result.
        // Aggregate only nonzero contrast to avoid depending on an individual stripe phase.
        foreach(var interval in new[]{(60,85),(125,155),(205,235)})
        {
            double total=0, softened=0;
            for(int x=interval.Item1;x<interval.Item2;x++)
            for(int y=41;y<=43;y++)
            {
                var i=Offset(x,y);
                if(raw[i+3]<250 || hard[i+3]<250) continue;
                var diff=Math.Abs(hard[i]-raw[i]);
                if(diff<12) continue;
                total+=diff;
                softened+=Math.Abs(soft[i]-raw[i]);
            }
            Assert.True(total>250,$"No meaningful hard-blur contrast in {interval}");
            Assert.InRange(softened/total,.32,.68);
            // Outside the rectangle and well inside its core remain identical to old rendering.
            int outside=Offset(interval.Item1,20),inside=Offset(interval.Item1,65);
            Assert.Equal(raw.AsSpan(outside,4).ToArray(),soft.AsSpan(outside,4).ToArray());
            Assert.Equal(hard.AsSpan(inside,4).ToArray(),soft.AsSpan(inside,4).ToArray());
        }
    }

    [AvaloniaFact]
    public void CachedFeatherRecomputesOnNonuniformResizeAndMatchesFreshRender()
    {
        using var temp = new TempImage(out var path);
        Stripes(path);
        var canvas = new DrawingCanvas { Tool=ToolType.None };
        var img=new GraphicImage(path,new Rect(0,0,140,100),default);
        canvas.GraphicsList.Add(img);
        img.AddObscuredArea(new Rect(20,20,80,40),4,ObscureMode.Blur,"blur",25);
        var before=Render(canvas);
        img.Right=280;
        img.Normalize();
        var resized=Render(canvas);
        var restored=Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes([img]))));
        var fresh=new DrawingCanvas { Tool=ToolType.None };
        fresh.GraphicsList.Add(restored);
        Assert.Equal(resized,Render(fresh)); // old cached aspect would differ from fresh image
        Assert.NotEqual(before.Length,resized.Length);
    }

    [AvaloniaFact]
    public void TransparentImageFeatherInterpolatesPremultipliedLegacyEffectWithoutFringe()
    {
        using var temp = new TempImage(out var path);
        Stripes(path, 160);
        var canvas = new DrawingCanvas { Tool = ToolType.None };
        var img = new GraphicImage(path, new Rect(0,0,140,100), default) { OpacityPercent = 70 };
        canvas.GraphicsList.Add(img);
        var raw = Render(canvas);
        img.AddObscuredArea(new Rect(20,20,80,40),4,ObscureMode.Blur,"blur",0);
        var hard = Render(canvas);
        img.ObscuredShapes = [img.ObscuredShapes[0] with { FeatherPercent = 25 }];
        var soft = Render(canvas);
        foreach (var p in new[] { At(50,40), At(50,19) })
            Assert.Equal(hard.AsSpan(p,4).ToArray(), soft.AsSpan(p,4).ToArray());
        var band = At(50,24);
        for (int c=0;c<4;c++)
            Assert.InRange(soft[band+c], Math.Min(raw[band+c],hard[band+c]), Math.Max(raw[band+c],hard[band+c]));
        Assert.NotEqual(raw[band+3],soft[band+3]);
        Assert.NotEqual(hard[band+3],soft[band+3]);
        Assert.All(new[] {soft[band],soft[band+1],soft[band+2]}, c=>Assert.True(c<=soft[band+3]));
    }

    [AvaloniaFact]
    public void ReadbackFallbackOpacityMaskMapsToSelectionOffsetAndRetainsCore()
    {
        var shape = new GraphicImage.ObscuredShape(new Point(20,20),new Point(100,20),
            new Point(100,60),new Point(20,60),4,ObscureMode.Blur,FeatherPercent:25);
        Assert.True(BlurFeather.TryCreate(shape,1,out var feather));
        var region = new PixelRect(20,20,80,40);
        using var mask = feather.CreateOpacityMask(region);
        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(140,100), new Vector(96,96));
        using(var ctx=target.CreateDrawingContext())
        using(ctx.PushClip(region.ToRect()))
        using(ctx.PushOpacityMask(new Avalonia.Media.ImageBrush(mask){Stretch=Avalonia.Media.Stretch.Fill},region.ToRect()))
            ctx.FillRectangle(Avalonia.Media.Brushes.White,new Rect(0,0,140,100));
        byte Alpha(int x,int y)
        {
            var bytes=new byte[4];
            var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try {target.CopyPixels(new PixelRect(x,y,1,1),pin.AddrOfPinnedObject(),4,4);}
            finally {pin.Free();}
            return bytes[3];
        }
        Assert.Equal(0,Alpha(50,19));
        Assert.InRange(Alpha(50,20),0,4);
        Assert.InRange(Alpha(50,24),95,125);
        Assert.Equal(255,Alpha(50,40));
    }

    [AvaloniaFact]
    public void FeatherDoesNotChangeMosaicSolidAndNeverWeakensEarlierBlackout()
    {
        using var temp = new TempImage(out var path);
        Stripes(path, 160);
        var canvas = new DrawingCanvas { Tool = ToolType.None };
        var img = new GraphicImage(path, new Rect(0,0,140,100), default) { OpacityPercent = 70 };
        canvas.GraphicsList.Add(img);
        img.AddObscuredArea(new Rect(30,25,55,40),8,ObscureMode.Solid,"solid",25);
        var solid = Render(canvas);
        img.ObscuredShapes = [img.ObscuredShapes[0] with { FeatherPercent = 0 }];
        Assert.Equal(solid, Render(canvas));
        img.AddObscuredArea(new Rect(40,20,80,60),6,ObscureMode.Mosaic,"mosaic",25);
        var mosaic = Render(canvas);
        img.ObscuredShapes = [img.ObscuredShapes[0], img.ObscuredShapes[1] with { FeatherPercent = 0 }];
        Assert.Equal(mosaic, Render(canvas));
        img.AddObscuredArea(new Rect(25,10,95,80),6,ObscureMode.Blur,"blur",25);
        var blurred = Render(canvas);
        var insideSolid = At(50,40);
        Assert.Equal(solid.AsSpan(insideSolid,4).ToArray(), blurred.AsSpan(insideSolid,4).ToArray());
        var outside = At(10,10);
        Assert.Equal(solid.AsSpan(outside,4).ToArray(), blurred.AsSpan(outside,4).ToArray());
        for(int i=0;i<blurred.Length;i+=4)
            Assert.True(blurred[i] <= blurred[i+3] && blurred[i+1] <= blurred[i+3] && blurred[i+2] <= blurred[i+3]);
    }

    private sealed class TempImage : IDisposable
    {
        private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
        internal TempImage(out string path) => path = Path.Combine(_dir.FullName, "stripes.png");
        public void Dispose() => _dir.Delete(true);
    }
}
