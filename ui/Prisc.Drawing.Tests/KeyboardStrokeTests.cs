using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Xunit;

namespace Prisc.Drawing.Tests;

public class KeyboardStrokeTests
{
    static KeyboardStrokeTests() => SettingsRoot.Current ??= new SettingsRoot();
    private sealed class Gesture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public readonly IPointer Pointer = new Pointer(42, PointerType.Mouse, true);
        private ulong _time = 100;
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public Gesture(ToolType tool, BrushInkStyle style = BrushInkStyle.Solid, bool overlay = false)
        {
            Canvas = new DrawingCanvas { IsOverlayMode = overlay, KeepDrawingToolSelected = true, Tool = tool,
                NewBrushStyle = style, LineWidth = 2, ObjectColor = Color.FromRgb(20, 40, 100) };
            Window = new Window { Width = 400, Height = 300, Content = Canvas };
            Window.Show();
            // The editor normally centers an empty document. Use a known visible work area
            // for physical pointer tests, rather than injecting presses outside the window.
            Canvas.ContentOffset = default;
        }
        public void Down(Point p, bool shift = false) => Source.RaiseEvent(new PointerPressedEventArgs(Source, Pointer,
            Window, Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed), shift ? KeyModifiers.Shift : 0, 1));
        public void Move(Point p, bool shift = false) => Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
            Source, Pointer, Window, Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.Other), shift ? KeyModifiers.Shift : 0));
        public void Up(Point p, bool shift = false) => Source.RaiseEvent(new PointerReleasedEventArgs(Source, Pointer, Window,
            Root(p), _time += 16, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            shift ? KeyModifiers.Shift : 0, MouseButton.Left));
        public void KeyEdge(bool down, Key key = Key.LeftShift, bool otherHeld = false) =>
            Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
                Source = Canvas, Key = key, KeyModifiers = down || otherHeld ? KeyModifiers.Shift : 0 });
        public bool Step(Key key, KeyModifiers mods = KeyModifiers.Shift)
        {
            var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = mods };
            Canvas.RaiseEvent(e);
            return e.Handled;
        }
        public GraphicBrush Stroke => Assert.IsAssignableFrom<GraphicBrush>(Assert.Single(Canvas.GraphicsList));
        public void Dispose() => Window.Close();
    }

    private static byte[] Pixels(GraphicBrush g)
    {
        const int width = 300, height = 220;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White, new Rect(0, 0, width, height));
            g.DrawObject(ctx); // actual Skia ink, including chisel blending
        }
        var result = new byte[width * height * 4];
        var pinned = GCHandle.Alloc(result, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), pinned.AddrOfPinnedObject(), result.Length, width * 4); }
        finally { pinned.Free(); }
        return result;
    }


    // End-to-end combination of the accepted drawing, arrow, erasure and recovery paths.
    [AvaloniaFact]
    public void ConfirmedEditor_ContinueStraightFilledArrow_EraseThroughCrossing_RestoreOnlyArrow()
    {
        using var f = new Gesture(ToolType.Arrow);
        var settings = SettingsRoot.Current.Editor;
        var old = (settings.KeyboardStrokeStep, settings.EraserAllOverlays, settings.EraserSquare, settings.EraserWidth);
        try {
            settings.KeyboardStrokeStep=10; settings.EraserAllOverlays=true;
            settings.EraserSquare=true; settings.EraserWidth=3;
            f.Canvas.ObjectArrowHeadStyle=ArrowHeadStyle.StraightFilled;
            f.Canvas.ObjectArrowHeadSizePercent=150;
            f.Canvas.LineWidth=8;
            var a=new Point(30,60); var b=new Point(75,60);
            f.Down(a); f.Move(b); f.KeyEdge(true);
            Assert.True(f.Step(Key.Right)); Assert.True(f.Step(Key.Right)); f.Up(b,true);
            var arrow=Assert.IsType<GraphicArrow>(Assert.Single(f.Canvas.GraphicsList));
            Assert.Equal(new Point(95,60),arrow.LineEnd);
            Assert.Equal(ArrowHeadStyle.StraightFilled,arrow.HeadStyle);
            Assert.Equal(150,arrow.HeadSizePercent);
            var crossing=new GraphicFilledRectangle(Colors.Green,new Rect(48,50,5,20));
            f.Canvas.GraphicsList.Add(crossing); f.Canvas.AddCommandToHistory(false);
            f.Canvas.Tool=ToolType.Eraser; f.Canvas.ToolEraser.WholeObjectsForTest=false;
            var p=new Point(50,40); f.Down(p); f.KeyEdge(true);
            for(int i=0;i<4;i++) Assert.True(f.Step(Key.Down));
            f.Up(p,true); f.KeyEdge(false);
            Assert.True(arrow.IsErasedAt(new Point(50,60)));
            Assert.True(crossing.IsErasedAt(new Point(50,60)));
            f.Canvas.Tool=ToolType.Pointer; f.Canvas.SetPanelSelection(arrow,false);
            Assert.Equal(RestoreErasedAppearanceBlock.None,f.Canvas.RestoreErasedAppearance());
            Assert.False(arrow.IsErasedAt(new Point(50,60)));
            Assert.True(crossing.IsErasedAt(new Point(50,60)));
            f.Canvas.Undo();
            var restored=Assert.IsType<GraphicArrow>(f.Canvas.GraphicsList[0]);
            Assert.True(restored.IsErasedAt(new Point(50,60)));
            Assert.Equal(ArrowHeadStyle.StraightFilled,restored.HeadStyle);
            Assert.Equal(150,restored.HeadSizePercent); Assert.Equal(new Point(95,60),restored.LineEnd);
        } finally {
            (settings.KeyboardStrokeStep,settings.EraserAllOverlays,settings.EraserSquare,settings.EraserWidth)=old;
        }
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Brush, 0.125)]
    [InlineData(ToolType.Brush, 4)]
    [InlineData(ToolType.Highlighter, 1)]
    public void KeysPreserveCornersOneImagePixelAtEveryZoom(ToolType tool, double zoom)
    {
        using var f = new Gesture(tool);
        f.Canvas.ContentScale = zoom;
        var a = new Point(50,70);
        f.Down(a); f.KeyEdge(true);
        foreach (var k in new[] { Key.Right, Key.Right, Key.Down, Key.Left, Key.Up })
            Assert.True(f.Step(k));
        Assert.Equal(a + new Point(1,0), f.Canvas.KeyboardStrokeIndicator);
        f.Up(a,true);
        Assert.Null(f.Canvas.KeyboardStrokeIndicator);
        var g = f.Stroke;
        Assert.Equal(new[]{default(Point),new(1,0),new(2,0),new(2,1),new(1,1),new(1,0)},
            g.Samples.Select(s=>s.P));
        var pix=Pixels(g);
        var restored=Assert.IsAssignableFrom<GraphicBrush>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{g}))));
        Assert.Equal(pix,Pixels(restored));
        f.Canvas.Undo(); Assert.Empty(f.Canvas.GraphicsList); Assert.False(f.Canvas.CommandUndo.CanExecute(null));
        f.Canvas.Redo(); Assert.Equal(pix,Pixels(f.Stroke));
    }

    [AvaloniaFact]
    public void RelativeMouseContinuationAfterLargeKeyboardOffsetAndExistingSnappedTip()
    {
        using var f = new Gesture(ToolType.Brush);
        var p=new Point(50,80); f.Down(p,true); f.Move(p + new Point(50,4),true);
        var g=f.Stroke;
        var snapped = g.Origin + g.GetSamples()[^1].P;
        for(int i=0;i<32;i++) Assert.True(f.Step(Key.Right));
        f.Move(p + new Point(52,4),true); f.KeyEdge(false);
        f.Up(p + new Point(52,4));
        Assert.Equal(snapped + new Point(34,0),g.Origin + g.Samples[^1].P);
        Assert.Equal(0,g.Samples[1].P.Y);
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Rectangle)] [InlineData(ToolType.FilledRectangle)]
    public void KeyboardBuildsUnequalRectangleWithoutReapplyingSquareOnRelease(ToolType tool)
    {
        using var f=new Gesture(tool);
        var a=new Point(82,90); f.Down(a); f.KeyEdge(true);
        for(int i=0;i<10;i++) Assert.True(f.Step(Key.Right));
        for(int i=0;i<3;i++) Assert.True(f.Step(Key.Up));
        f.Up(a,true);
        var g=Assert.IsAssignableFrom<GraphicRectangle>(Assert.Single(f.Canvas.GraphicsList));
        Assert.Equal((82d,87d,92d,90d),(g.Left,g.Top,g.Right,g.Bottom));
        f.Canvas.Undo(); Assert.Empty(f.Canvas.GraphicsList); Assert.False(f.Canvas.CommandUndo.CanExecute(null));
    }

    [AvaloniaFact]
    public void EraserShapeAndStrokeShareTheSameUndoAndRealMaskSurvivesReload()
    {
        using var f=new Gesture(ToolType.Eraser);
        var shape=new GraphicFilledRectangle(Colors.Green,new Rect(10,10,140,130));
        f.Canvas.ToolEraser.WholeObjectsForTest=false;
        f.Canvas.GraphicsList.Add(shape); f.Canvas.AddCommandToHistory(false);
        var a=new Point(40,40); f.Down(a); f.KeyEdge(true);
        for(int i=0;i<44;i++) Assert.True(f.Step(Key.Right));
        f.Up(a,true);
        Assert.True(shape.IsErasedAt(a + new Point(44,0)));
        Assert.False(shape.IsErasedAt(a + new Point(44,32)));
        var clone=Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(
            GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{shape})));
        Assert.True(clone.IsErasedAt(a + new Point(44,0)));
        f.Canvas.Undo(); Assert.False(Assert.Single(f.Canvas.GraphicsList).IsErasedAt(a + new Point(44,0)));
        f.Canvas.Redo(); Assert.True(Assert.Single(f.Canvas.GraphicsList).IsErasedAt(a + new Point(44,0)));
    }

    [AvaloniaTheory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void InterruptedGestureDoesNotLeaveAStrokeOrConsumeLaterKeys(int mode)
    {
        using var f=new Gesture(ToolType.Brush); var a=new Point(50,70);
        Assert.False(f.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift)); f.Down(a);
        Assert.False(f.Canvas.TryStepStroke(Key.Down,KeyModifiers.None));
        Assert.False(f.Canvas.TryStepStroke(Key.Down,KeyModifiers.Shift|KeyModifiers.Control));
        Assert.True(f.Step(Key.Down));
        if(mode==0) f.Canvas.CancelCurrentOperation();
        if(mode==1) f.Pointer.Capture(null);
        if(mode==2) f.Canvas.Tool=ToolType.Rectangle;
        if(mode==3) f.Canvas.Undo();
        Assert.Null(f.Canvas.KeyboardStrokeIndicator); f.Up(a,true);
        Assert.False(f.Canvas.TryStepStroke(Key.Left,KeyModifiers.Shift));
        Assert.Empty(f.Canvas.GraphicsList); Assert.False(f.Canvas.CommandUndo.CanExecute(null));
    }

    [AvaloniaFact]
    public void EditingExistingObjectAndWholeObjectDeletionKeepTheirOwnGestures()
    {
        using var f=new Gesture(ToolType.Rectangle);
        var r=new GraphicRectangle(Colors.Red,2,new Rect(20,20,90,90));
        f.Canvas.GraphicsList.Add(r); f.Canvas.AddCommandToHistory(false);
        var a=new Point(20,45); f.Down(a);
        Assert.False(f.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift)); f.Up(a);
        f.Canvas.Tool=ToolType.Eraser; f.Canvas.ToolEraser.WholeObjectsForTest=true; f.Down(a);
        Assert.False(f.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift)); f.Up(a);
    }

    [AvaloniaTheory]
    [InlineData(0,Key.Right)] [InlineData(44,Key.Right)] [InlineData(45,Key.Right)]
    [InlineData(45,Key.Down)] [InlineData(46,Key.Down)] [InlineData(89,Key.Down)]
    [InlineData(90,Key.Down)] [InlineData(180,Key.Left)] [InlineData(-65,Key.Up)]
    [InlineData(-146,Key.Left)]
    public void OneArrowContinuesExistingAngleWithChosenDistance(double degrees, Key key)
    {
        using var f=new Gesture(ToolType.Brush);
        var settings=SettingsRoot.Current.Editor;
        var old=settings.KeyboardStrokeStep;
        try {
            settings.KeyboardStrokeStep=7;
            var a=new Point(180,150); var radians=degrees*Math.PI/180;
            var heading=new Vector(Math.Cos(radians),Math.Sin(radians));
            f.Down(a); f.Move(a+heading*70); f.KeyEdge(true);
            Assert.True(f.Step(key)); Assert.True(f.Step(key));
            var expected=a+heading*84;
            var actual=f.Canvas.KeyboardStrokeIndicator!.Value;
            Assert.Equal(expected.X,actual.X,6); Assert.Equal(expected.Y,actual.Y,6);
            f.Up(a+heading*70,true);
            var g=f.Stroke; var end=g.Origin+g.Samples[^1].P;
            Assert.Equal(expected.X,end.X,6); Assert.Equal(expected.Y,end.Y,6);
        } finally { settings.KeyboardStrokeStep=old; }
    }

    [AvaloniaTheory]
    [InlineData(ToolType.Line)] [InlineData(ToolType.Eraser)] [InlineData(ToolType.Rectangle)]
    public void AngleRespectsPreviousMouseDirectionWrongAxisAndReverse(ToolType tool)
    {
        using var f=new Gesture(tool);
        if(tool==ToolType.Eraser) {
            f.Canvas.ToolEraser.WholeObjectsForTest=false;
            f.Canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.Green,new Rect(0,0,180,180)));
        }
        var a=new Point(40,40); var tip=new Point(64,58); f.Down(a); f.Move(tip); f.KeyEdge(true);
        // No real pointer sample between Shift down and the first arrow. Pending geometry
        // may show Shift-constrained shape; use the last visible endpoint for distance.
        Assert.True(f.Step(Key.Down)); Assert.Null(f.Canvas.KeyboardStrokeIndicator);
        Assert.True(f.Step(Key.Right)); var p=f.Canvas.KeyboardStrokeIndicator!.Value;
        Assert.Equal(64.8,p.X,5); Assert.Equal(58.6,p.Y,5);
        Assert.True(f.Step(Key.Left)); p=f.Canvas.KeyboardStrokeIndicator!.Value;
        Assert.Equal(tip.X,p.X,5); Assert.Equal(tip.Y,p.Y,5);
        f.Up(tip,true);
    }

    [AvaloniaFact]
    public void OneDocumentPixelAt150PercentMonitorAndQuarterZoom()
    {
        using var f=new Gesture(ToolType.Brush);
        f.Window.SetRenderScaling(1.5); f.Canvas.ContentScale=.25;
        var a=new Point(20,30);f.Down(a);Assert.True(f.Step(Key.Right));f.Up(a,true);
        Assert.Equal(new Point(1,0), f.Stroke.Samples[^1].P);
    }


    [AvaloniaTheory]
    [InlineData(100000,ToolType.Brush)] [InlineData(int.MaxValue,ToolType.Brush)]
    [InlineData(100000,ToolType.Rectangle)] [InlineData(int.MaxValue,ToolType.Rectangle)]
    [InlineData(100000,ToolType.Eraser)] [InlineData(int.MaxValue,ToolType.Eraser)]
    public void HugeStepFreezesAtVisibleEdgeAndRealSmallExportStaysSmall(int step, ToolType tool)
    {
        using var f=new Gesture(tool);
        var settings=SettingsRoot.Current.Editor; var old=settings.KeyboardStrokeStep;
        try {
            settings.KeyboardStrokeStep=step;
            if (tool==ToolType.Eraser) {
                f.Canvas.ToolEraser.WholeObjectsForTest=false;
                f.Canvas.GraphicsList.Add(new GraphicFilledRectangle(Colors.Green,new Rect(0,0,390,290)));
            }
            var a=new Point(50,50); var b=new Point(70,65);
            f.Down(a); f.Move(b); f.KeyEdge(true); Assert.True(f.Step(Key.Right));
            var p=f.Canvas.KeyboardStrokeIndicator!.Value;
            Assert.InRange(p.X,70,399); Assert.InRange(p.Y,65,299);
            Assert.Equal((p.X-b.X)*.75,p.Y-b.Y,5);
            Assert.True(p.X>390 || p.Y>290);
            for (int i=0;i<400;i++) Assert.True(f.Step(Key.Right));
            Assert.Equal(p,f.Canvas.KeyboardStrokeIndicator);
            f.Up(b,true);
            if (tool==ToolType.Brush) Assert.InRange(f.Stroke.SampleCount,2,4);
            using var image=f.Canvas.GraphicsList.DrawGraphicsToBitmap(null);
            Assert.InRange(image.PixelSize.Width,1,440);Assert.InRange(image.PixelSize.Height,1,340);
            Assert.Equal(step,settings.KeyboardStrokeStep);
        } finally { settings.KeyboardStrokeStep=old; }
    }

    [AvaloniaFact]
    public void DeepZoomRasterBudgetStopsGrowthBeforeExportAllocation()
    {
        // Even a legal zoomed-out viewport can cover a 40k-pixel side. Geometry-only
        // verification of the graph limit; do not allocate 256 MB to prove a bound.
        var start=new Point(50,40);var d=new Vector(200000,200000);var box=new Rect(0,0,100,100);
        var t=DrawingCanvas.LimitRasterGrowth(start,d,box,64);
        Assert.InRange(t,0.001,.05);
        var q=start+d*t;
        var width=Math.Ceiling(q.X+64);var height=Math.Ceiling(q.Y+64);
        Assert.True(width*height<=RegionCapture.MaxPixels);
        t=DrawingCanvas.LimitRasterGrowth(start,new Vector(int.MaxValue,0),box,64);
        Assert.InRange(start.X+int.MaxValue*t,15000,16384-64);
    }
}
