using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class BrushTransformTests
{
    static BrushTransformTests() => SettingsRoot.Current ??= new SettingsRoot();
    private static readonly DpiScale Dpi = new(1,1);

    private sealed class Fixture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public readonly SavedToolSettings Defaults;
        public readonly GraphicFilledRectangle Background;
        public Fixture(bool overlay, ToolType tool, bool artistic=false)
        {
            Defaults=SavedToolSettings.CreateDefault(tool);
            Defaults.ObjectColor=Colors.DarkBlue; Defaults.LineWidth=12;
            Canvas=new DrawingCanvas { IsOverlayMode=overlay, KeepDrawingToolSelected=true, ToolSettingsResolver=_=>Defaults, Tool=tool, NewBrushStyle=artistic?BrushInkStyle.Artistic:BrushInkStyle.Solid };
            Background=new GraphicFilledRectangle(Colors.White,new Rect(0,0,640,480)){Locked=true};
            Canvas.GraphicsList.Add(Background); Canvas.AddCommandToHistory(false);
            Window=new Window{Width=800,Height=600,Content=Canvas}; Window.Show(); Pump();
        }
        public static void Pump()=>Dispatcher.UIThread.RunJobs();
        private Control Source=>Canvas.Children[0];
        private Point Root(Point p)=>Canvas.TranslatePoint(p,Window)??p;
        public IPointer Down(Point p,KeyModifiers m=KeyModifiers.None,int clicks=1)
        {
            var pointer=new Pointer(42,PointerType.Mouse,true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source,pointer,Window,Root(p),0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),m,clicks));
            return pointer;
        }
        public void Move(IPointer pointer,Point p,KeyModifiers m=KeyModifiers.None,long time=16)=>
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,pointer,Window,Root(p),(ulong)time,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),m));
        public void Hover(Point p)
        {
            var pointer=new Pointer(43,PointerType.Mouse,true);
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,pointer,Window,Root(p),16,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None)); Pump();
        }
        public void Up(IPointer pointer,Point p,KeyModifiers m=KeyModifiers.None)
        {
            Source.RaiseEvent(new PointerReleasedEventArgs(Source,pointer,Window,Root(p),60,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),m,MouseButton.Left)); Pump();
        }
        public void Click(Point p,KeyModifiers m=KeyModifiers.None,int clicks=1)=>Up(Down(p,m,clicks),p,m);
        public void Drag(Point a,Point b,KeyModifiers m=KeyModifiers.None,bool releaseOnly=false)
        {
            var pointer=Down(a,m); if(!releaseOnly) Move(pointer,b,m); Up(pointer,b,m);
        }
        public GraphicBrush DrawStroke()
        {
            var p=Down(new Point(90,110)); Move(p,new Point(130,110),time:16); Move(p,new Point(170,110),time:32);
            Move(p,new Point(210,160),time:48); Up(p,new Point(245,180));
            return Assert.IsAssignableFrom<GraphicBrush>(Canvas.GraphicsList.Last());
        }
        public void Dispose()=>Window.Close();
    }

    private static byte[] Render(DrawingCanvas canvas)
    {
        using var bitmap=canvas.GraphicsList.DrawGraphicsToBitmap(Brushes.Transparent);
        using var stream=new MemoryStream(); bitmap.Save(stream,PngBitmapEncoderOptions.Default); return stream.ToArray();
    }
    private static SKColor Pixel(DrawingCanvas canvas,Point p)
    {
        using var raster=SKBitmap.Decode(Render(canvas));
        var bounds=canvas.GraphicsList.ContentBounds;
        return raster.GetPixel((int)Math.Round(p.X)- (int)Math.Floor(bounds.X), (int)Math.Round(p.Y)- (int)Math.Floor(bounds.Y));
    }
    private static void Close(Point a,Point b,double tol=1e-6)
        =>Assert.True(Math.Abs(a.X-b.X)<tol&&Math.Abs(a.Y-b.Y)<tol,$"{a} != {b}");

    [AvaloniaTheory] [InlineData(false,ToolType.Brush,false)] [InlineData(true,ToolType.Brush,false)]
    [InlineData(false,ToolType.Highlighter,false)] [InlineData(true,ToolType.Highlighter,false)]
    [InlineData(false,ToolType.Brush,true)]
    public void ActualDoubleClickFrameResizeAndRotatePreserveRawSamplesPixelsAndHistory(bool overlay,ToolType tool,bool artistic)
    {
        using var f=new Fixture(overlay,tool,artistic);
        var stroke=f.DrawStroke(); var original=stroke.Samples.ToArray();
        Assert.False(stroke.IsSelected); Assert.Equal(0,stroke.HandleCount);
        var before=Render(f.Canvas); var originalBounds=stroke.Bounds;
        f.Canvas.Tool=ToolType.Pointer;
        var body=new Point(150,110);
        f.Click(body); Assert.Same(stroke,Assert.Single(f.Canvas.GraphicsList.SelectedItems)); Assert.Equal(0,stroke.HandleCount);
        int appends=0; f.Canvas.HistoryAppended+=(_,_)=>appends++;
        f.Click(body,clicks:2); Assert.True(stroke.TransformEditing); Assert.Equal(9,stroke.HandleCount); Assert.Equal(0,appends);
        Assert.True(before.AsSpan().SequenceEqual(Render(f.Canvas))); // transform chrome never exported
        var left=stroke.GetHandle(8,Dpi); var right=stroke.GetHandle(4,Dpi);
        f.Drag(right,right+new Vector(90,0),releaseOnly:true);
        Assert.True(stroke.StrokeScaleX>1); Assert.Equal(1,stroke.StrokeScaleY,9);
        Close(left,stroke.GetHandle(8,Dpi)); Assert.True(stroke.Bounds.Width>originalBounds.Width);
        Assert.Equal(original,stroke.Samples); Assert.Equal(1,appends);
        var resized=Render(f.Canvas); Assert.False(before.AsSpan().SequenceEqual(resized));
        var center=(stroke.GetHandle(2,Dpi)+stroke.GetHandle(6,Dpi))/2; // local rectangle center after resize
        var rotation=stroke.GetHandle(9,Dpi); var v=rotation-center;
        f.Drag(rotation,center+new Vector(-v.Y,v.X),KeyModifiers.Shift);
        Assert.Equal(90,stroke.StrokeAngle,6); Assert.Equal(2,appends);
        Assert.Equal(original,stroke.Samples); Assert.True(stroke.Bounds.Height>originalBounds.Height);
        var newCenter=(stroke.GetHandle(2,Dpi)+stroke.GetHandle(6,Dpi))/2;
        Close(center,newCenter);
        var ink=original[1].P*stroke.StrokeTransform;
        Assert.True(stroke.Contains(ink));
        Assert.NotEqual(SKColors.White,Pixel(f.Canvas,ink));
        var transformed=Render(f.Canvas); Assert.False(resized.AsSpan().SequenceEqual(transformed));
        f.Canvas.Undo(); Assert.True(resized.AsSpan().SequenceEqual(Render(f.Canvas)));
        f.Canvas.Undo(); Assert.True(before.AsSpan().SequenceEqual(Render(f.Canvas)));
        f.Canvas.Redo(); Assert.True(resized.AsSpan().SequenceEqual(Render(f.Canvas)));
        f.Canvas.Redo(); Assert.True(transformed.AsSpan().SequenceEqual(Render(f.Canvas)));
        var saved=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.GetGraphicList(false));
        var reopened=new DrawingCanvas {Tool=ToolType.None};
        foreach(var graphic in GraphicsSerializer.DeserializeFromUtf8Bytes(saved)) reopened.GraphicsList.Add(graphic);
        var restored=Assert.IsAssignableFrom<GraphicBrush>(reopened.GraphicsList.Last());
        Assert.Equal(original,restored.Samples); Assert.False(restored.TransformEditing);
        Assert.True(transformed.AsSpan().SequenceEqual(Render(reopened)));
        Assert.Equal(stroke.StrokeScaleX,restored.StrokeScaleX,9); Assert.Equal(stroke.StrokeAngle,restored.StrokeAngle,9);
    }

    [AvaloniaFact]
    public void CtrlDoubleClickActiveBrushSelectsFrameAndShiftCornerScalesProportionallyThenPlainStrokeStillDraws()
    {
        using var f=new Fixture(false,ToolType.Brush);
        var stroke=f.DrawStroke(); var body=new Point(150,110); var raw=stroke.Samples.ToArray();
        f.Click(body,KeyModifiers.Control); Assert.True(stroke.IsSelected); Assert.False(stroke.TransformEditing);
        f.Click(body,KeyModifiers.Control,2); Assert.True(stroke.TransformEditing); Assert.Equal(ToolType.Brush,f.Canvas.Tool);
        var corner=stroke.GetHandle(5,Dpi); var anchor=stroke.GetHandle(1,Dpi);
        f.Hover(corner); Assert.Same(stroke.GetHandleCursor(5),f.Canvas.Cursor);
        var p=f.Down(corner); f.Move(p,anchor+(corner-anchor)*1.6,KeyModifiers.Shift); f.Up(p,anchor+(corner-anchor)*1.6,KeyModifiers.Shift);
        Assert.Equal(1.6,stroke.StrokeScaleX,6); Assert.Equal(1.6,stroke.StrokeScaleY,6); Close(anchor,stroke.GetHandle(1,Dpi));
        Assert.Equal(raw,stroke.Samples); Assert.Equal(2,f.Canvas.GraphicsList.Count);
        f.Drag(new Point(350,320),new Point(440,340));
        Assert.False(stroke.TransformEditing); Assert.Equal(3,f.Canvas.GraphicsList.Count);
        var fresh=Assert.IsType<GraphicBrush>(f.Canvas.GraphicsList.Last());
        Assert.False(fresh.HasStrokeTransform); Assert.False(fresh.IsSelected);
    }

    [AvaloniaFact]
    public void PointerTransformToolSwitchAndUndoDuringDragCommitExactlyOnceWithoutStaleRelease()
    {
        using var f=new Fixture(false,ToolType.Brush);
        var stroke=f.DrawStroke(); var body=new Point(150,110);
        f.Canvas.Tool=ToolType.Pointer; f.Click(body); f.Click(body,clicks:2);
        Assert.True(stroke.TransformEditing);
        var original=Render(f.Canvas); int appends=0; f.Canvas.HistoryAppended+=(_,_)=>appends++;
        var right=stroke.GetHandle(4,Dpi);
        var p=f.Down(right); f.Move(p,right+new Vector(60,0));
        Assert.True(stroke.HasStrokeTransform);
        f.Canvas.Undo(); Assert.True(original.AsSpan().SequenceEqual(Render(f.Canvas))); Assert.Equal(1,appends);
        f.Up(p,right+new Vector(60,0)); Assert.Equal(1,appends); Assert.Equal(2,f.Canvas.GraphicsList.Count);
        if(!stroke.TransformEditing) { f.Click(body); f.Click(body,clicks:2); }
        right=stroke.GetHandle(4,Dpi); p=f.Down(right); f.Move(p,right+new Vector(80,0));
        Assert.True(stroke.HasStrokeTransform,"second handle drag changed geometry");
        Assert.True(f.Canvas.ToolPointer.HasBrushTransformDrag,"second drag captured transform handle");
        Assert.True(f.Canvas.IsToolDragActive,"second drag active");
        f.Canvas.Tool=ToolType.Brush;
        f.Up(p,right+new Vector(80,0)); Assert.Equal(2,appends); Assert.Equal(2,f.Canvas.GraphicsList.Count);
        Assert.True(stroke.HasStrokeTransform); f.Canvas.Undo(); Assert.True(original.AsSpan().SequenceEqual(Render(f.Canvas)));
        f.Canvas.Tool=ToolType.Pointer; f.Click(body); if(!stroke.TransformEditing) f.Click(body,clicks:2);
        stroke.Locked=true; Assert.False(stroke.TransformEditing); Assert.Equal(0,stroke.HandleCount);
        f.Click(body,clicks:2); Assert.False(stroke.TransformEditing);
    }

    [AvaloniaFact]
    public void LegacyBrushPayloadWithoutTransformFieldsKeepsIdentityAndPixels()
    {
        using var f=new Fixture(false,ToolType.Brush,true); var stroke=f.DrawStroke();
        var before=Render(f.Canvas);
        var bytes=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.GetGraphicList(false));
        var json=System.Text.Json.Nodes.JsonNode.Parse(bytes).AsArray();
        var record=json.Last().AsObject();
        record.Remove("strokeScaleX"); record.Remove("strokeScaleY"); record.Remove("strokeAngle");
        var legacy=System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        var canvas=new DrawingCanvas{Tool=ToolType.None};
        foreach(var g in GraphicsSerializer.DeserializeFromUtf8Bytes(legacy)) canvas.GraphicsList.Add(g);
        var loaded=Assert.IsType<GraphicBrush>(canvas.GraphicsList.Last());
        Assert.False(loaded.HasStrokeTransform); Assert.Equal(stroke.Samples,loaded.Samples);
        Assert.True(before.AsSpan().SequenceEqual(Render(canvas)));
    }

    [AvaloniaFact]
    public void ErasedBrushHolesTransformWithNonuniformScaleAndNewErasureIsRoundAtCapture()
    {
        using var f=new Fixture(false,ToolType.Brush);
        var stroke=f.DrawStroke();
        f.Canvas.Tool=ToolType.Eraser; f.Canvas.ToolEraser.WholeObjectsForTest=false;
        var oldHole=new Point(150,110);
        Assert.NotEqual(SKColors.White,Pixel(f.Canvas,oldHole)); f.Drag(oldHole,oldHole);
        Assert.Equal(SKColors.White,Pixel(f.Canvas,oldHole));
        var oldLocal=oldHole*stroke.StrokeTransform.Invert(); var samples=stroke.Samples.ToArray();
        f.Canvas.Tool=ToolType.Pointer; var body=new Point(190,135);
        f.Click(body); f.Click(body,clicks:2); Assert.True(stroke.TransformEditing);
        var right=stroke.GetHandle(4,Dpi); var left=stroke.GetHandle(8,Dpi);
        f.Drag(right,left+(right-left)*2); Assert.Equal(2,stroke.StrokeScaleX,6);
        Assert.Equal(1,stroke.StrokeScaleY,6); Assert.Equal(samples,stroke.Samples);
        var movedHole=oldLocal*stroke.StrokeTransform;
        Assert.Equal(SKColors.White,Pixel(f.Canvas,movedHole));
        Assert.True(stroke.IsErasedAt(movedHole+new Vector(19,0))); Assert.False(stroke.IsErasedAt(movedHole+new Vector(0,19)));
        // First raw sample is well away from the old erased interval.
        var newHole=stroke.Samples[0].P*stroke.StrokeTransform;
        f.Canvas.Tool=ToolType.Eraser; f.Drag(newHole,newHole);
        Assert.Equal(2,stroke.EraseStrokes.Length);
        Assert.True(stroke.IsErasedAt(newHole+new Vector(10,0)));
        Assert.True(stroke.IsErasedAt(newHole+new Vector(0,10)));
        Assert.False(stroke.IsErasedAt(newHole+new Vector(18,0)));
        Assert.False(stroke.IsErasedAt(newHole+new Vector(0,18)));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,newHole));
        var newLocal=newHole*stroke.StrokeTransform.Invert();
        f.Canvas.Tool=ToolType.Pointer;
        var uncut=stroke.Samples[^1].P*stroke.StrokeTransform;
        f.Click(uncut); f.Click(uncut,clicks:2); Assert.True(stroke.TransformEditing);
        var center=(stroke.GetHandle(2,Dpi)+stroke.GetHandle(6,Dpi))/2;
        var rotation=stroke.GetHandle(9,Dpi); var v=rotation-center;
        f.Drag(rotation,center+new Vector(-v.Y,v.X),KeyModifiers.Shift);
        var rotatedOld=oldLocal*stroke.StrokeTransform; var rotatedNew=newLocal*stroke.StrokeTransform;
        foreach(var erased in new[]{rotatedOld,rotatedNew})
        {
            var pixel=Pixel(f.Canvas,erased);
            if(f.Background.Bounds.Contains(erased)) Assert.Equal(SKColors.White,pixel);
            else Assert.Equal(0,pixel.Alpha);
        }
        Assert.True(stroke.IsErasedAt(rotatedOld+new Vector(0,19))); Assert.False(stroke.IsErasedAt(rotatedOld+new Vector(19,0)));
        Assert.True(stroke.IsErasedAt(rotatedNew+new Vector(10,0))); Assert.True(stroke.IsErasedAt(rotatedNew+new Vector(0,10)));
        var encoded=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.GetGraphicList(false));
        var loaded=Assert.IsType<GraphicBrush>(GraphicsSerializer.DeserializeFromUtf8Bytes(encoded).Last());
        Assert.Equal(2,loaded.EraseStrokes.Length); Assert.True(loaded.IsErasedAt(rotatedNew)); Assert.True(loaded.IsErasedAt(rotatedOld));
    }
}
