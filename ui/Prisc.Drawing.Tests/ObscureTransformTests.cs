using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public class ObscureTransformTests
{
    static ObscureTransformTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static void Stripes(string path)
    {
        using var bitmap=new SKBitmap(200,160);
        for(int y=0;y<bitmap.Height;y++)
        for(int x=0;x<bitmap.Width;x++)
            bitmap.SetPixel(x,y,(x/8)%2==0?SKColors.White:SKColors.Black);
        using var image=SKImage.FromBitmap(bitmap);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        using var file=File.Create(path);
        encoded.SaveTo(file);
    }

    private static byte[] Render(DrawingCanvas canvas)
    {
        using var bitmap=canvas.GraphicsList.DrawGraphicsToBitmap(null);
        int stride=bitmap.PixelSize.Width*4;
        var pixels=new byte[bitmap.PixelSize.Height*stride];
        var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try {bitmap.CopyPixels(new PixelRect(bitmap.PixelSize),pin.AddrOfPinnedObject(),pixels.Length,stride);}
        finally {pin.Free();}
        return pixels;
    }

    private static void Drag(DrawingCanvas canvas,Window window,Point a,Point b,int clicks=1,KeyModifiers modifiers=KeyModifiers.None,
        params Point[] intermediate)
    {
        var pointer=new Pointer(42,PointerType.Mouse,true);
        var source=canvas.Children[0];
        Point Root(Point p)=>canvas.TranslatePoint(p,window)??p;
        source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,Root(a),0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),modifiers,clicks));
        if(clicks==1)
        {
            foreach(var p in intermediate.Append(b))
                source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,pointer,window,Root(p),1,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),modifiers));
        }
        source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,Root(b),2,
            new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),modifiers,MouseButton.Left));
        Dispatcher.UIThread.RunJobs();
    }

    private static Point[] World(GraphicImage i,int index=0)=>
        GraphicImage.ShapePoints(i.ObscuredShapes[index]).Select(i.ObscureToCanvas).ToArray();

    private static Vector Delta(Point a,Point b)=>new(a.X-b.X,a.Y-b.Y);

    private static void Near(Point expected,Point actual)
    {
        Assert.Equal(expected.X,actual.X,6);
        Assert.Equal(expected.Y,actual.Y,6);
    }

    [AvaloniaFact]
    public void ActualDoubleClickRotatesAndResizesGroupedEffectsWithUndoAndExactMetadata()
    {
        var dir=Directory.CreateTempSubdirectory();
        var path=Path.Combine(dir.FullName,"img.png");
        Stripes(path);
        var settings=SavedToolSettings.CreateDefault(ToolType.Pixelate);
        settings.ObscureMode=ObscureMode.Blur; settings.BlurRadius=8; settings.BlurFeatherPercent=25;
        var canvas=new DrawingCanvas{ToolSettingsResolver=_=>settings,KeepDrawingToolSelected=true,Tool=ToolType.Pixelate};
        var a=new GraphicImage(path,new Rect(0,0,600,430),default){Locked=true};
        var b=new GraphicImage(path,new Rect(175,110,260,200),default,0,-1,1){Angle=-9,Locked=true};
        canvas.GraphicsList.Add(a); canvas.GraphicsList.Add(b);
        canvas.AddCommandToHistory(false);
        var abounds=a.UnrotatedBounds; var bbounds=b.UnrotatedBounds;
        var window=new Window{Width=800,Height=600,Content=canvas};
        window.Show();Dispatcher.UIThread.RunJobs();
        try
        {
            Drag(canvas,window,new Point(160,150),new Point(400,250));
            Assert.Single(a.ObscuredShapes); Assert.Single(b.ObscuredShapes);
            Assert.Equal(a.ObscuredShapes[0].OperationId,b.ObscuredShapes[0].OperationId);
            // Independent, non-targeted redaction on the source image.
            a.AddObscuredArea(new Rect(30,30,50,45),8,ObscureMode.Solid,"independent");
            canvas.AddCommandToHistory(false);
            var independent=a.ObscuredShapes[1];
            var sa=a.ObscuredShapes[0];var sb=b.ObscuredShapes[0];
            var wa=World(a);var wb=World(b);
            var before=Render(canvas);

            canvas.Tool=ToolType.Pointer;
            var center=new Point(280,200);
            Drag(canvas,window,center,center);
            var handle=Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.Equal(8,handle.HandleCount);
            int steps=0; canvas.HistoryAppended+=(_,_)=>steps++;
            Drag(canvas,window,center,center,clicks:2);
            Assert.Same(handle,Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.True(handle.IsTransformEditing); Assert.Equal(9,handle.HandleCount);
            Assert.Equal(0,steps);
            Assert.Equal(sa,a.ObscuredShapes[0]); Assert.Equal(sb,b.ObscuredShapes[0]);
            Near(center,handle.CenterOfRotation);
            var dpi=canvas.CanvasUiElementScale;
            var grab=handle.ApplyRotation(handle.GetHandle(9,dpi));
            Point Rot(Point p,double angle)
            {
                var d=p-center; var r=angle*Math.PI/180;
                return center+new Vector(d.X*Math.Cos(r)-d.Y*Math.Sin(r),d.X*Math.Sin(r)+d.Y*Math.Cos(r));
            }
            var end=Rot(grab,60);
            // Actual routed drag, including intermediate and repeated positions.
            Drag(canvas,window,grab,end,1,KeyModifiers.None,Rot(grab,20),Rot(grab,35),Rot(grab,35));
            Assert.Equal(1,steps);
            Assert.Equal(60,handle.Angle,6);
            for(int i=0;i<4;i++){Near(Rot(wa[i],60),World(a)[i]);Near(Rot(wb[i],60),World(b)[i]);}
            Assert.Equal(sa with {P0=a.ObscuredShapes[0].P0,P1=a.ObscuredShapes[0].P1,P2=a.ObscuredShapes[0].P2,P3=a.ObscuredShapes[0].P3},a.ObscuredShapes[0]);
            Assert.Equal(sb with {P0=b.ObscuredShapes[0].P0,P1=b.ObscuredShapes[0].P1,P2=b.ObscuredShapes[0].P2,P3=b.ObscuredShapes[0].P3},b.ObscuredShapes[0]);
            Assert.Equal(independent,a.ObscuredShapes[1]);
            Assert.Equal(abounds,a.UnrotatedBounds); Assert.Equal(bbounds,b.UnrotatedBounds);
            Assert.True(a.Locked&&b.Locked); Assert.Equal(-9,b.Angle);
            var rotatedA=a.ObscuredShapes[0];var rotatedB=b.ObscuredShapes[0];
            var rotated=Render(canvas);
            Assert.False(before.SequenceEqual(rotated));
            canvas.Undo(); Assert.Equal(sa,a.ObscuredShapes[0]);Assert.Equal(sb,b.ObscuredShapes[0]);
            Assert.Equal(before,Render(canvas));
            canvas.Redo(); Assert.Equal(rotatedA,a.ObscuredShapes[0]);Assert.Equal(rotatedB,b.ObscuredShapes[0]);
            Assert.Equal(rotated,Render(canvas));

            // Session/reselection derives oriented frame from existing quad, not a new field.
            Drag(canvas,window,center,center);
            var reselected=Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.Equal(8,reselected.HandleCount);
            Drag(canvas,window,center,center,clicks:2);
            Assert.Equal(60,reselected.Angle,6); Assert.Equal(9,reselected.HandleCount);
            var leftAnchor=reselected.ApplyRotation(reselected.GetHandle(8,dpi));
            var rightGrab=reselected.ApplyRotation(reselected.GetHandle(4,dpi));
            var rightAxis=Delta(rightGrab,leftAnchor)/Delta(rightGrab,leftAnchor).Length;
            var oldW=Delta(rightGrab,leftAnchor).Length;
            var oldShape=World(a);
            Drag(canvas,window,rightGrab,rightGrab+rightAxis*60);
            Near(leftAnchor,reselected.ApplyRotation(reselected.GetHandle(8,dpi)));
            Assert.Equal(oldW+60,Delta(reselected.ApplyRotation(reselected.GetHandle(4,dpi)),leftAnchor).Length,6);
            for(int i=0;i<4;i++)
            {
                double d=Vector.Dot(Delta(oldShape[i],leftAnchor),rightAxis);
                Near(oldShape[i]+rightAxis*(d*60/oldW),World(a)[i]);
            }
            Assert.Equal(25d,a.ObscuredShapes[0].FeatherPercent);
            Assert.Equal(8d,a.ObscuredShapes[0].BlurRadius);
            var resizedA=a.ObscuredShapes[0]; var resizedB=b.ObscuredShapes[0];
            var resized=Render(canvas); Assert.False(rotated.SequenceEqual(resized));
            canvas.Undo();Assert.Equal(rotatedA,a.ObscuredShapes[0]);Assert.Equal(rotatedB,b.ObscuredShapes[0]);
            canvas.Redo();Assert.Equal(resizedA,a.ObscuredShapes[0]);Assert.Equal(resizedB,b.ObscuredShapes[0]);
            Assert.Equal(resized,Render(canvas));

            var restored=GraphicsSerializer.DeserializeFromUtf8Bytes(
                GraphicsSerializer.SerializeToUtf8Bytes(canvas.GraphicsList.GetGraphicList(false))).OfType<GraphicImage>().ToArray();
            Assert.Equal(2,restored.Length);
            Assert.Equal(a.ObscuredShapes,restored[0].ObscuredShapes);
            Assert.Equal(b.ObscuredShapes,restored[1].ObscuredShapes);

            // Lock belongs to effect, not to the underlying (already locked) image.
            Drag(canvas,window,center,center);
            canvas.SetSelectionLocked(true);
            var locked=Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.True(locked.Locked);
            var lockedShape=a.ObscuredShapes[0];
            Drag(canvas,window,center,center,clicks:2);
            Assert.False(locked.IsTransformEditing);
            Drag(canvas,window,center,center+new Vector(20,20));
            Assert.Equal(lockedShape,a.ObscuredShapes[0]);
        }
        finally {window.Close();dir.Delete(true);}
    }

    [AvaloniaFact]
    public void LegacyUngroupedEffectTransformsAloneAndEscapeFinishesExactlyOneGesture()
    {
        var dir=Directory.CreateTempSubdirectory();
        var path=Path.Combine(dir.FullName,"img.png");Stripes(path);
        var canvas=new DrawingCanvas{Tool=ToolType.Pointer};
        var a=new GraphicImage(path,new Rect(0,0,500,400),default){Locked=true};
        var b=new GraphicImage(path,new Rect(550,20,200,160),default){Locked=true};
        // Legacy file records have no operation id or edge softness.
        a.AddObscuredArea(new Rect(140,100,180,90),8,ObscureMode.Mosaic);
        b.AddObscuredArea(new Rect(600,50,80,40),8,ObscureMode.Mosaic);
        var original=a.ObscuredShapes[0];var other=b.ObscuredShapes[0];
        Assert.Null(original.OperationId);Assert.Equal(0d,original.FeatherPercent);
        canvas.GraphicsList.Add(a);canvas.GraphicsList.Add(b);canvas.AddCommandToHistory(false);
        var window=new Window{Width=850,Height=550,Content=canvas};
        window.Show();Dispatcher.UIThread.RunJobs();
        try
        {
            var point=new Point(230,145);
            Drag(canvas,window,point,point);
            Drag(canvas,window,point,point,clicks:2);
            var handle=Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.True(handle.IsTransformEditing);
            var grab=handle.ApplyRotation(handle.GetHandle(9,canvas.CanvasUiElementScale));
            var end=handle.CenterOfRotation+new Vector(0,Delta(grab,handle.CenterOfRotation).Length);
            var source=canvas.Children[0];var pointer=new Pointer(43,PointerType.Mouse,true);
            Point Root(Point p)=>canvas.TranslatePoint(p,window)??p;
            int steps=0;canvas.HistoryAppended+=(_,_)=>steps++;
            source.RaiseEvent(new PointerPressedEventArgs(source,pointer,window,Root(grab),0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,pointer,window,Root(end),1,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            var changed=a.ObscuredShapes[0];
            Assert.NotEqual(original,changed);Assert.Equal(other,b.ObscuredShapes[0]);
            canvas.CancelCurrentOperation(); // ordinary Pointer Escape finishes the drag
            Assert.Empty(canvas.GraphicsList.SelectedItems);Assert.Equal(1,steps);
            source.RaiseEvent(new PointerReleasedEventArgs(source,pointer,window,Root(end+new Vector(40,40)),2,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(changed,a.ObscuredShapes[0]);Assert.Equal(other,b.ObscuredShapes[0]);Assert.Equal(1,steps);
            Assert.Null(changed.OperationId);Assert.Equal(0d,changed.FeatherPercent);
            canvas.Undo();Assert.Equal(original,a.ObscuredShapes[0]);Assert.Equal(other,b.ObscuredShapes[0]);
            canvas.Redo();Assert.Equal(changed,a.ObscuredShapes[0]);Assert.Equal(other,b.ObscuredShapes[0]);
        }
        finally{window.Close();dir.Delete(true);}
    }

    [AvaloniaFact]
    public void LockedInsertedImageStillReceivesEnclosingAndContainedObscureGestures()
    {
        var dir=Directory.CreateTempSubdirectory();
        var path=Path.Combine(dir.FullName,"img.png");Stripes(path);
        var settings=SavedToolSettings.CreateDefault(ToolType.Pixelate);
        settings.ObscureMode=ObscureMode.Solid;
        var canvas=new DrawingCanvas{ToolSettingsResolver=_=>settings,KeepDrawingToolSelected=true,Tool=ToolType.Pixelate};
        var a=new GraphicImage(path,new Rect(0,0,600,430),default){Locked=true};
        var b=new GraphicImage(path,new Rect(200,120,160,100),default){Locked=true};
        canvas.GraphicsList.Add(a);canvas.GraphicsList.Add(b);canvas.AddCommandToHistory(false);
        var before=Render(canvas);
        var ab=a.UnrotatedBounds;var bb=b.UnrotatedBounds;
        var window=new Window{Width=800,Height=600,Content=canvas};
        window.Show();Dispatcher.UIThread.RunJobs();
        try
        {
            Drag(canvas,window,new Point(180,100),new Point(380,240)); // entirely encloses insertion
            Assert.Single(a.ObscuredShapes);Assert.Single(b.ObscuredShapes);
            Assert.Equal(a.ObscuredShapes[0].OperationId,b.ObscuredShapes[0].OperationId);
            var first=Render(canvas);
            int offset=(160*600+216)*4;
            Assert.NotEqual(before[offset],first[offset]);
            Assert.Equal(0,first[offset]);Assert.Equal(255,first[offset+3]);
            canvas.Undo();Assert.Empty(a.ObscuredShapes);Assert.Empty(b.ObscuredShapes);
            Assert.Equal(before,Render(canvas));
            Drag(canvas,window,new Point(215,135),new Point(340,205)); // strictly within insertion
            Assert.Single(a.ObscuredShapes);Assert.Single(b.ObscuredShapes);
            var second=Render(canvas);
            Assert.Equal(0,second[offset]);Assert.NotEqual(before[offset],second[offset]);
            Assert.Equal(ab,a.UnrotatedBounds);Assert.Equal(bb,b.UnrotatedBounds);
            Assert.True(a.Locked&&b.Locked);
            canvas.Tool=ToolType.Pointer;
            Drag(canvas,window,new Point(270,170),new Point(270,170));
            var effect=Assert.IsType<GraphicObscureHandle>(Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.False(effect.Locked);Assert.Equal(8,effect.HandleCount);
            Drag(canvas,window,new Point(270,170),new Point(270,170),clicks:2);
            Assert.True(effect.IsTransformEditing);Assert.Equal(9,effect.HandleCount);
            var priorA=a.ObscuredShapes[0];var priorB=b.ObscuredShapes[0];
            int commits=0;canvas.HistoryAppended+=(_,_)=>commits++;
            var dpi=canvas.CanvasUiElementScale;
            var pivot=effect.CenterOfRotation;
            var grab=effect.ApplyRotation(effect.GetHandle(9,dpi));
            Drag(canvas,window,grab,grab,1,KeyModifiers.None,pivot+new Vector(0,Delta(grab,pivot).Length));
            Assert.Equal(priorA,a.ObscuredShapes[0]);Assert.Equal(priorB,b.ObscuredShapes[0]);
            Assert.Equal(0,commits); // drag returned to initial position exactly

            // The author's ordinary Shift corner resize keeps a fixed aspect ratio.
            var opposite=effect.ApplyRotation(effect.GetHandle(1,dpi));
            var corner=effect.ApplyRotation(effect.GetHandle(5,dpi));
            var ratio=(effect.Right-effect.Left)/(effect.Bottom-effect.Top);
            Drag(canvas,window,corner,corner+new Vector(45,5),1,KeyModifiers.Shift);
            Near(opposite,effect.ApplyRotation(effect.GetHandle(1,dpi)));
            Assert.Equal(ratio,(effect.Right-effect.Left)/(effect.Bottom-effect.Top),6);
            Assert.Equal(1,commits);
        }
        finally{window.Close();dir.Delete(true);}
    }
}
