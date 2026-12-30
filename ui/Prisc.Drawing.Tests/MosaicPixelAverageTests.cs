using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class MosaicPixelAverageTests
{
    static MosaicPixelAverageTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static void Save(SKBitmap bitmap, string path)
    {
        using var img = SKImage.FromBitmap(bitmap);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static SKBitmap Decode(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    private static SKBitmap Export(DrawingCanvas canvas)
    {
        using var bitmap = canvas.GraphicsList.DrawGraphicsToBitmap(Brushes.Transparent);
        return Decode(bitmap);
    }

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

    private static SKColor Mean(SKBitmap original, int x, int y, int block)
    {
        int x0 = x / block * block, y0 = y / block * block;
        int right = Math.Min(x0 + block, original.Width), bottom = Math.Min(y0 + block, original.Height);
        long r=0, g=0, b=0, n=(right-x0)*(bottom-y0);
        for (int j=y0; j<bottom; j++) for (int i=x0; i<right; i++)
        { var p=original.GetPixel(i,j); r+=p.Red;g+=p.Green;b+=p.Blue; }
        return new SKColor((byte)((r+n/2)/n), (byte)((g+n/2)/n), (byte)((b+n/2)/n));
    }

    private static SKBitmap StripeFixture(int w, int h, int block)
    {
        var src = new SKBitmap(w,h);
        // Thin high-contrast color strokes (like subpixel-antialiased desktop labels) on a
        // subdued dark/neutral background. Two adjacent central columns maximize old sampler alias.
        for (int y=0;y<h;y++) for (int x=0;x<w;x++)
        {
            var baseColor = new SKColor((byte)(45+35*(x/block%4)), (byte)(50+28*(y/block%4)), 90);
            var stripe = ((x/block + y/block)%3) switch { 0 => SKColors.Red, 1 => SKColors.Lime, _ => SKColors.Blue };
            src.SetPixel(x,y, x%block is 3 or 4 && y%block is 3 or 4 ? stripe : baseColor);
        }
        return src;
    }

    [AvaloniaFact]
    public void ActualLegacyLowQualitySamplingVsAllPixelMeanSameEightPixelBlocks()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var file=Path.Combine(dir.FullName,"source.png");
            using var src=StripeFixture(128,96,8); Save(src,file);
            var canvas=new DrawingCanvas { Tool=ToolType.None };
            var img=new GraphicImage(file,new Rect(0,0,128,96),default);
            canvas.GraphicsList.Add(img);
            img.AddObscuredArea(new Rect(0,0,128,96),8,ObscureMode.Mosaic);
            using var actual=Export(canvas);
            using var decoded=new Bitmap(file);
            using var scaled=decoded.CreateScaledBitmap(new PixelSize(16,12),BitmapInterpolationMode.LowQuality);
            using var previous=new RenderTargetBitmap(new PixelSize(128,96),new Vector(96,96));
            using (var ctx=previous.CreateDrawingContext())
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode=BitmapInterpolationMode.None }))
                ctx.DrawImage(scaled,new Rect(0,0,128,96));
            using var old=Decode(previous);
            long oldError=0,newError=0;
            static int Error(SKColor a,SKColor b) => Math.Abs(a.Red-b.Red)+Math.Abs(a.Green-b.Green)+Math.Abs(a.Blue-b.Blue);
            for(int y=0;y<src.Height;y++) for(int x=0;x<src.Width;x++)
            {
                var expected=Mean(src,x,y,8);
                oldError+=Error(old.GetPixel(x,y),expected);
                newError+=Error(actual.GetPixel(x,y),expected);
            }
            Assert.Equal(0,newError);
            Assert.True(oldError>1000,$"old absolute channel error {oldError}; new {newError}");
            if(Environment.GetEnvironmentVariable("PRISC_MOSAIC_TEST_OUTPUT") is { Length: >0 } output)
            {
                Directory.CreateDirectory(output);
                Save(src,Path.Combine(output,"synthetic-original.png"));
                Save(old,Path.Combine(output,"legacy-lowquality.png"));
                Save(actual,Path.Combine(output,"true-eight-pixel-average.png"));
                File.WriteAllText(Path.Combine(output,"measurement.txt"),$"pixels={src.Width*src.Height}; block=8; old_abs_RGB_error={oldError}; new_abs_RGB_error={newError}; old mean absolute error per channel={(double)oldError/(src.Width*src.Height*3):F3}\n");
            }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData(3)] [InlineData(8)] [InlineData(16)]
    public void RoutedInsertedImageMosaicExactCellMeanIncludingPartialEdgeAndHistory(int block)
    {
        var dir=Directory.CreateTempSubdirectory();
        var file=Path.Combine(dir.FullName,"source.png");
        using var src=StripeFixture(43,31,8); Save(src,file);
        var settings=SavedToolSettings.CreateDefault(ToolType.Pixelate);
        settings.BlurRadius=block; settings.ObscureMode=ObscureMode.Mosaic;
        var canvas=new DrawingCanvas { ToolSettingsResolver=_=>settings, KeepDrawingToolSelected=true, Tool=ToolType.Pixelate };
        var img=new GraphicImage(file,new Rect(10,10,43,31),default);
        // A pasted/inserted image with a different scale and position keeps own source-pixel grid.
        canvas.GraphicsList.Add(img); canvas.AddCommandToHistory(false);
        var win=new Window { Width=400,Height=300,Content=canvas }; win.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Drag(canvas,win,new Point(10,10),new Point(53,41));
            Assert.Single(img.ObscuredShapes);
            using(var actual=Export(canvas))
                for(int y=0;y<src.Height;y++) for(int x=0;x<src.Width;x++)
                    Assert.Equal(Mean(src,x,y,block),actual.GetPixel(x,y));
            canvas.Undo(); Assert.Empty(img.ObscuredShapes);
            using(var original=Export(canvas)) Assert.Equal(src.GetPixel(7,7),original.GetPixel(7,7));
            canvas.Redo(); Assert.Equal(block,Assert.Single(img.ObscuredShapes).BlurRadius);
            using(var after=Export(canvas)) Assert.Equal(Mean(src,42,30,block),after.GetPixel(42,30));
            var copy=Assert.IsType<GraphicImage>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{img}))));
            Assert.Equal(block,Assert.Single(copy.ObscuredShapes).BlurRadius);
        }
        finally { win.Close(); dir.Delete(true); }
    }

    [Fact]
    public void PremultAverageUsesAllPixelsAndPartialBlocksWithoutTransparentColorHalo()
    {
        // First 2-pixel cell is opaque red + hidden green. Result alpha=128 and premul red=128;
        // partial final cell is half-transparent blue, kept exactly. RGBA layout.
        byte[] source={255,0,0,255,0,255,0,0,0,0,255,128};
        Assert.True(MosaicPixelAverage.AverageInPlace(source,3,1,2,AlphaFormat.Unpremul));
        Assert.Equal(new byte[]{128,0,0,128,128,0,0,128,0,0,128,128},source);
    }

    private sealed class UnreadableBitmap : Bitmap
    {
        public UnreadableBitmap(string file) : base(file) { }
        public int Attempts { get; private set; }
        public override void CopyPixels(PixelRect sourceRect, IntPtr buffer, int bufferSize, int stride)
        {
            Attempts++;
            throw new NotSupportedException("synthetic platform copy unavailable");
        }
    }

    [AvaloniaFact]
    public void UnreadableNativeCopyNormalizesAtOneToOneBeforeExactPremultipliedMean()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var file=Path.Combine(dir.FullName,"alpha.png");
            using var src=new SKBitmap(new SKImageInfo(18,8,SKColorType.Bgra8888,SKAlphaType.Unpremul));
            for(int y=0;y<8;y++) for(int x=0;x<18;x++) src.SetPixel(x,y,
                x<8 ? SKColors.Green : x<16 ? (x%2==0?SKColors.Red:SKColors.Transparent) : SKColors.Blue);
            Save(src,file);
            using var unreadable=new UnreadableBitmap(file);
            Assert.True(MosaicPixelAverage.TryCreate(unreadable,new PixelRect(12,4,6,4),8,
                out var mosaic,out var region,out var transparent));
            using (mosaic)
            using (var actual=Decode(mosaic))
            {
                Assert.Equal(1,unreadable.Attempts);
                Assert.Equal(new PixelRect(8,0,10,8),region);
                Assert.True(transparent);
                Assert.InRange(actual.GetPixel(2,2).Alpha,127,129);
                Assert.InRange(actual.GetPixel(2,2).Red,253,255);
                Assert.Equal(SKColors.Blue,actual.GetPixel(9,7));
            }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void NonstandardNativeRgb565OrGray8RemainsExactAfterNormalization(bool rgb565)
    {
        var format=rgb565?PixelFormat.Rgb565:PixelFormats.Gray8;
        int stride=rgb565?8:4;
        var data=new byte[stride*4];
        for(int y=0;y<4;y++) for(int x=0;x<4;x++)
        {
            int i=y*stride+x*(rgb565?2:1);
            if(rgb565)
            {
                ushort pixel=x<2?(ushort)0xf800:(ushort)0x001f; // red, blue
                data[i]=(byte)pixel; data[i+1]=(byte)(pixel>>8);
            }
            else data[i]=x<2?(byte)0:(byte)200;
        }
        var pin=System.Runtime.InteropServices.GCHandle.Alloc(data,System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            using var bitmap=new Bitmap(format,AlphaFormat.Opaque,pin.AddrOfPinnedObject(),new PixelSize(4,4),new Vector(96,96),stride);
            using var normalized=new RenderTargetBitmap(new PixelSize(4,4),new Vector(96,96));
            using(var ctx=normalized.CreateDrawingContext()) ctx.DrawImage(bitmap,new Rect(0,0,4,4));
            using var before=Decode(normalized);
            Assert.True(MosaicPixelAverage.TryCreate(bitmap,new PixelRect(0,0,4,4),4,
                out var mosaic,out _,out var transparent));
            using(mosaic) using(var actual=Decode(mosaic))
            {
                Assert.False(transparent);
                for(int y=0;y<4;y++) for(int x=0;x<4;x++) Assert.Equal(Mean(before,x,y,4),actual.GetPixel(x,y));
            }
        }
        finally { pin.Free(); }
    }

    [AvaloniaFact]
    public void MosaicCellSamplesEarlierConcealedNeighborEvenWhenClippedShapesAreAdjacent()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var file=Path.Combine(dir.FullName,"white.png");
            using var src=new SKBitmap(16,16); src.Erase(SKColors.White); Save(src,file);
            var canvas=new DrawingCanvas { Tool=ToolType.None };
            var img=new GraphicImage(file,new Rect(0,0,16,16),default); canvas.GraphicsList.Add(img);
            img.AddObscuredArea(new Rect(0,0,4,8),8,ObscureMode.Solid);
            img.AddObscuredArea(new Rect(4,0,4,8),8,ObscureMode.Mosaic);
            using var actual=Export(canvas);
            Assert.Equal(SKColors.Black,actual.GetPixel(2,2));
            Assert.Equal(new SKColor(128,128,128),actual.GetPixel(6,2)); // half black, half white
            Assert.Equal(SKColors.White,actual.GetPixel(10,2));
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void TranslucentMosaicReplacesRawPixelsAndPreservesNeighborAlphaWithBlurAndSolid()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var file=Path.Combine(dir.FullName,"alpha.png");
            using var src=new SKBitmap(new SKImageInfo(32,16,SKColorType.Bgra8888,SKAlphaType.Unpremul));
            for(int y=0;y<16;y++) for(int x=0;x<32;x++) src.SetPixel(x,y,
                x<8 ? (x%2==0?SKColors.Red:SKColors.Transparent) : new SKColor(20,40,180,120));
            Save(src,file);
            var canvas=new DrawingCanvas { Tool=ToolType.None };
            var img=new GraphicImage(file,new Rect(0,0,32,16),default); canvas.GraphicsList.Add(img);
            img.AddObscuredArea(new Rect(0,0,8,8),8,ObscureMode.Mosaic);
            using(var actual=Export(canvas))
            {
                for(int y=0;y<8;y++) for(int x=0;x<8;x++)
                {
                    var p=actual.GetPixel(x,y);
                    Assert.InRange(p.Alpha,127,129); Assert.InRange(p.Red,253,255);
                    Assert.Equal(0,p.Green); Assert.Equal(0,p.Blue);
                }
                Assert.InRange(actual.GetPixel(10,10).Alpha,119,121);
                Assert.Equal(0,actual.GetPixel(1,10).Alpha); // untouched transparent raw pixel
            }
            img.AddObscuredArea(new Rect(4,4,8,8),4,ObscureMode.Solid);
            img.AddObscuredArea(new Rect(6,5,10,9),3,ObscureMode.Blur);
            img.AddObscuredArea(new Rect(6,5,14,9),4,ObscureMode.Mosaic);
            using var after=Export(canvas);
            Assert.Equal(SKColors.Black,after.GetPixel(8,8)); // prior solid absolute through later effects
            Assert.InRange(after.GetPixel(27,10).Alpha,119,121); // untouched neighbor
        }
        finally { dir.Delete(true); }
    }
}
