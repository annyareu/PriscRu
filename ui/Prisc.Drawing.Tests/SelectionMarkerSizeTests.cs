using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class SelectionMarkerSizeTests
{
    static SelectionMarkerSizeTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static SKBitmap Screen(DrawingCanvas canvas)
    {
        using var rtb = new RenderTargetBitmap(new PixelSize(220, 112), new Vector(96,96));
        using (var ctx = rtb.CreateDrawingContext()) new ArtworkView(canvas).Render(ctx);
        using var ms = new MemoryStream(); rtb.Save(ms, PngBitmapEncoderOptions.Default);
        return SKBitmap.Decode(ms.ToArray());
    }
    private static byte[] Export(DrawingCanvas c)
    {
        using var bmp = c.DrawGraphicsToBitmap();
        using var ms = new MemoryStream(); bmp.Save(ms, PngBitmapEncoderOptions.Default);
        return ms.ToArray();
    }

    [AvaloniaTheory] [InlineData("filled")] [InlineData("ellipse")] [InlineData("arrow")] [InlineData("outline")]
    public void ActualScreenHonoursZeroAndArbitraryDiameterWithoutChangingExportOrGeometry(string kind)
    {
        var canvas = new DrawingCanvas { Tool=ToolType.Pointer, HandleColor=Colors.Blue };
        canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.Black,new Rect(0,0,220,112)){ Locked=true,DropShadowEffect=false });
        var rect = new Rect(50,40,50,24);
        GraphicBase obj = kind switch {
            "filled"=>new GraphicFilledRectangle(Colors.DarkGray,rect),
            "ellipse"=>new GraphicEllipse(Colors.DarkGray,2,rect),
            "arrow"=>new GraphicArrow(Colors.DarkGray,2,rect.TopLeft,rect.BottomRight),
            _=>new GraphicRectangle(Colors.DarkGray,2,rect)
        };
        obj.DropShadowEffect=false; canvas.GraphicsList.Add(obj); obj.IsSelected=true;
        var target = obj.GetHandle(1, canvas.CanvasUiElementScale);
        var bytes = Export(canvas);
        int Ink(SKBitmap image)
        {
            int n=0;
            for(int y=(int)target.Y-12;y<=(int)target.Y+12;y++)
            for(int x=(int)target.X-12;x<=(int)target.X+12;x++)
            {var p=image.GetPixel(x,y); if(p.Blue>p.Red+15 && p.Blue>p.Green+15)n++;}
            return n;
        }
        int prior=0;
        foreach(int size in new[]{0,5,12,17})
        {
            canvas.SelectionMarkerSize=size;
            using var image=Screen(canvas);
            var count=Ink(image);
            if(size==0) Assert.Equal(0,count); else Assert.True(count>prior,$"{kind} {size}: {count} vs {prior}");
            prior=count;
            Assert.True(obj.IsSelected);
            Assert.Equal(1, obj.MakeHitTest(target, canvas.CanvasUiElementScale));
            Assert.Equal(bytes, Export(canvas));
            // Screen-only green rotation handle (rect/ellipse) stays visible at zero.
            if(size==0 && obj is GraphicRectangle r)
            {
                var g=r.GetHandle(9,canvas.CanvasUiElementScale);
                var p=image.GetPixel((int)g.X,(int)g.Y); Assert.True(p.Green>p.Red+40 && p.Green>p.Blue+40);
            }
        }
        canvas.SelectionMarkerSize=1; using var one=Screen(canvas); Assert.True(Ink(one)>0);
    }

    [AvaloniaTheory] [InlineData(ObscureMode.Blur)] [InlineData(ObscureMode.Mosaic)] [InlineData(ObscureMode.Solid)]
    public void EmbeddedConcealmentKeepsEffectAndHandleHitWhileHidingItsMarks(ObscureMode mode)
    {
        var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try {
            using(var src=new SKBitmap(140,90))
            {
                src.Erase(SKColors.White);
                for(int y=15;y<70;y++)for(int x=20;x<120;x++)if((x+y)%3==0)src.SetPixel(x,y,SKColors.Black);
                using var img=SKImage.FromBitmap(src); using var bytes=img.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(path,bytes.ToArray());
            }
            var c=new DrawingCanvas{Tool=ToolType.Pointer,HandleColor=Colors.Blue};
            var image=new GraphicImage(path,new Rect(0,0,140,90),default){Locked=true};
            c.GraphicsList.Add(image); image.AddObscuredArea(new Rect(30,25,55,30),7,mode,"mark-test");
            var chrome=new GraphicObscureHandle(c,image,0); c.GraphicsList.Add(chrome);
            var active=image.ObscuredShapes[0]; var before=Export(c);
            var corner=chrome.GetHandle(1,c.CanvasUiElementScale);
            foreach (int n in new[]{12,0})
            {
                c.SelectionMarkerSize=n;
                using var display=Screen(c);
                var p=display.GetPixel((int)corner.X,(int)corner.Y);
                Assert.Equal(n>0,p.Blue>p.Red+50 && p.Blue>p.Green+50);
                Assert.Same(chrome,c.ToolPointer.MakeHitTest(c,corner,out int handle,includeObscureHandle:true));
                Assert.Equal(1,handle);
                Assert.Equal(before,Export(c)); Assert.Equal(active,Assert.Single(image.ObscuredShapes));
            }
        }finally{File.Delete(path);}
    }

    [AvaloniaFact]
    public void ScreenshotSizedMaskShowsZeroOrSmallerMarkersAt125Percent()
    {
        var c=new DrawingCanvas{Tool=ToolType.Pointer,HandleColor=Colors.Blue};
        c.GraphicsList.Add(new GraphicFilledRectangle(Color.FromRgb(22,28,40),new Rect(0,0,180,90)){Locked=true,DropShadowEffect=false});
        var mask=new GraphicFilledRectangle(Colors.Gray,new Rect(38,28,12,25)){IsSelected=true,DropShadowEffect=false};
        c.GraphicsList.Add(mask);
        foreach (int n in new[]{12,4,0})
        {
            c.SelectionMarkerSize=n;
            using var rtb=new RenderTargetBitmap(new PixelSize(225,113),new Vector(120,120));
            using(var ctx=rtb.CreateDrawingContext())new ArtworkView(c).Render(ctx);
            using var stream=new MemoryStream();rtb.Save(stream,PngBitmapEncoderOptions.Default);
            using var image=SKBitmap.Decode(stream.ToArray());
            int count=0;
            for(int y=15;y<82;y++)for(int x=32;x<80;x++)
            {var p=image.GetPixel(x,y); if(p.Blue>p.Red+50 && p.Blue>p.Green+50)count++;}
            if(n==0)Assert.Equal(0,count); else Assert.True(count>0);
            if(Environment.GetEnvironmentVariable("PRISC_MARKER_PROOF_DIR") is {Length:>0} directory)
                File.WriteAllBytes(Path.Combine(directory,$"small-mask-{n}.png"),stream.ToArray());
        }
    }

    [AvaloniaTheory] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public void Tiny12By25MaskZero_HoverAndDragEachCornerAndSide(int handle)
    {
        var c = new DrawingCanvas { Tool=ToolType.Pointer, SelectionMarkerSize=0 };
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.White,new Rect(0,0,240,160)){ Locked=true });
        var shape = new GraphicFilledRectangle(Colors.Black,new Rect(70,50,12,25));
        c.GraphicsList.Add(shape); shape.IsSelected=true; c.AddCommandToHistory(false);
        var w=new Window{Width=300,Height=220,Content=c};
        w.Show();
        try {
            w.SetRenderScaling(1.25); Dispatcher.UIThread.RunJobs(); c.ContentScale=1.25; var dpi=c.CanvasUiElementScale;
            var old=shape.UnrotatedBounds; var from=shape.GetHandle(handle,dpi);
            var dx=handle is 1 or 7 or 8 ? -7 : handle is 3 or 4 or 5 ? 7 : 0;
            var dy=handle is 1 or 2 or 3 ? -9 : handle is 5 or 6 or 7 ? 9 : 0;
            var finish=from+new Vector(dx,dy);
            var ptr=new Pointer(19,PointerType.Mouse,true);
            var src=c.Children[0];
            Point Root(Point p)=>c.TranslatePoint(p,w)??p;
            src.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,src,ptr,w,Root(from),1,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None));
            Assert.Equal(handle,shape.MakeHitTest(from,dpi));
            Assert.Same(shape.GetHandleCursor(handle),c.Cursor);
            src.RaiseEvent(new PointerPressedEventArgs(src,ptr,w,Root(from),2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            src.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,src,ptr,w,Root(finish),18,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            src.RaiseEvent(new PointerReleasedEventArgs(src,ptr,w,Root(finish),19,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
            var now=shape.UnrotatedBounds;
            Assert.Equal(old.Width+Math.Abs(dx),now.Width,5); Assert.Equal(old.Height+Math.Abs(dy),now.Height,5);
            Assert.True(shape.IsSelected); Assert.Equal(2,c.Count);
        } finally {w.Close();}
    }

    [AvaloniaFact]
    public void HiddenMarkersLeaveFriendlyHitAreaAndExcludeLockedShapes()
    {
        var c=new DrawingCanvas{SelectionMarkerSize=0};
        var shape=new GraphicFilledRectangle(Colors.Black,new Rect(55,30,70,44)){IsSelected=true};
        c.GraphicsList.Add(shape);
        var dpi=c.CanvasUiElementScale;
        var p=shape.GetHandle(6,dpi) + new Vector(3,4); // outside a one-pixel marker
        Assert.Equal(6,shape.MakeHitTest(p,dpi)); shape.Locked=true;
        Assert.True(shape.MakeHitTest(p,dpi)<=0);
    }
}
