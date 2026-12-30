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

public sealed class RestoreErasedAppearanceTests
{
    private sealed class Fixture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        private readonly Window _window;
        public Fixture(bool overlay,params GraphicBase[] layers)
        {
            SettingsRoot.Current ??= new SettingsRoot();
            Canvas = new DrawingCanvas { IsOverlayMode=overlay,Tool=ToolType.None };
            Canvas.ToolEraser.WholeObjectsForTest=false;
            foreach(var l in layers) Canvas.GraphicsList.Add(l);
            Canvas.AddCommandToHistory(false);
            _window=new Window{Width=350,Height=260,Content=Canvas};
            _window.Show(); Dispatcher.UIThread.RunJobs();
        }
        private InputElement Source=>Canvas.Children[0];
        private Point Root(Point p)=>Canvas.TranslatePoint(p,_window)??p;
        public IPointer Down(Point p)
        {
            var pointer=new Pointer(85,PointerType.Mouse,true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source,pointer,_window,Root(p),0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            return pointer;
        }
        public void Up(IPointer pointer,Point p)=>
            Source.RaiseEvent(new PointerReleasedEventArgs(Source,pointer,_window,Root(p),32,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
        public void Stroke(Point a,Point b)
        {
            var p=Down(a);
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,p,_window,Root(b),16,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            Up(p,b); Dispatcher.UIThread.RunJobs();
        }
        public void Select(GraphicBase graphic,bool additive=false)
        {
            Canvas.SetPanelSelection(graphic,additive);Dispatcher.UIThread.RunJobs();
        }
        public void Dispose()=>_window.Close();
    }

    private static GraphicFilledRectangle Base()=>
        new GraphicFilledRectangle(Colors.LightGray,new Rect(0,0,240,200)){Locked=true};
    private static GraphicFilledRectangle Sibling()=>
        new GraphicFilledRectangle(Colors.Purple,new Rect(20,140,130,40));
    private static GraphicArrow Arrow()=>
        new GraphicArrow(Colors.Red,18,new Point(20,80),new Point(200,80));

    private static byte[] Render(DrawingCanvas canvas)
    {
        using var img=canvas.GraphicsList.DrawGraphicsToBitmap(null);
        using var data=new MemoryStream();img.Save(data,PngBitmapEncoderOptions.Default);return data.ToArray();
    }
    private static SKColor Pixel(byte[] png,int x,int y)
    {
        using var bmp=SKBitmap.Decode(png);return bmp.GetPixel(x,y);
    }
    private static EraseStroke[] Mask(GraphicBase graphic,Point at,double width=9)
    {
        var frame=EraseMask.GetFrame(graphic);
        return new[] {new EraseStroke(new[] {frame.ToLocal(at)},width,frame.Width,frame.Height)};
    }

    [AvaloniaTheory] [InlineData(false)] [InlineData(true)]
    public void ActualErasureThenLaterStyleAndMove_ResetOnlyChosenArrow_UndoRedoAndReopen(bool overlay)
    {
        var baseLayer=Base();var arrow=Arrow();var other=Sibling();
        using var f=new Fixture(overlay,baseLayer,arrow,other);
        f.Canvas.Tool=ToolType.Eraser;
        // Actual pointer erasing, preserves underlying base and independent sibling.
        f.Stroke(new Point(105,80),new Point(105,98));
        f.Stroke(new Point(145,80),new Point(145,98));
        Assert.Equal(2,arrow.EraseStrokes.Length);
        f.Stroke(new Point(80,156),new Point(80,170));
        Assert.Single(other.EraseStrokes);
        Assert.Null(baseLayer.EraseStrokes);

        // These are later edits: discard the erase mask without rolling back pose/style.
        f.Canvas.Tool=ToolType.Pointer;
        arrow.Move(0,15);arrow.ObjectColor=Colors.Lime;
        f.Canvas.AddCommandToHistory(false);
        var id=arrow.Id;var start=arrow.LineStart;var end=arrow.LineEnd;
        var locks=f.Canvas.GraphicsList.Select(g=>g.Locked).ToArray();
        var ids=f.Canvas.GraphicsList.Select(g=>g.Id).ToArray();
        var broken=Render(f.Canvas);
        Assert.Equal(SKColors.LightGray,Pixel(broken,105,95));
        Assert.Equal(SKColors.LightGray,Pixel(broken,80,156));
        f.Select(arrow);
        Assert.Equal(RestoreErasedAppearanceBlock.None,f.Canvas.CheckRestoreErasedAppearance());
        Assert.Equal(RestoreErasedAppearanceBlock.None,f.Canvas.RestoreErasedAppearance());
        Assert.Same(arrow,f.Canvas.GraphicsList[1]);Assert.Equal(id,arrow.Id);
        Assert.Equal(start,arrow.LineStart);Assert.Equal(end,arrow.LineEnd);
        Assert.Equal(Colors.Lime,arrow.ObjectColor);
        Assert.Null(arrow.EraseStrokes);Assert.Single(other.EraseStrokes);
        Assert.Equal(locks,f.Canvas.GraphicsList.Select(g=>g.Locked));
        Assert.Equal(ids,f.Canvas.GraphicsList.Select(g=>g.Id));
        Assert.True(arrow.IsSelected);
        var intact=Render(f.Canvas);
        Assert.Equal(SKColors.Lime,Pixel(intact,105,95));
        Assert.Equal(SKColors.Lime,Pixel(intact,145,95));
        Assert.Equal(SKColors.LightGray,Pixel(intact,80,156));
        Assert.NotEqual(broken,intact);

        // A second restore is a true no-op; Undo goes straight to the former holes,
        // keeping the later green style and position, not to an extra phantom step.
        Assert.Equal(RestoreErasedAppearanceBlock.NoErasure,f.Canvas.RestoreErasedAppearance());
        f.Canvas.Undo(); Dispatcher.UIThread.RunJobs();
        Assert.Equal(broken,Render(f.Canvas));
        var undone=Assert.IsType<GraphicArrow>(f.Canvas.GraphicsList[1]);
        Assert.Equal(id,undone.Id);Assert.Equal(start,undone.LineStart);
        Assert.Equal(Colors.Lime,undone.ObjectColor);Assert.Equal(2,undone.EraseStrokes.Length);
        f.Canvas.Redo(); Dispatcher.UIThread.RunJobs();
        Assert.Equal(intact,Render(f.Canvas));
        var bytes=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
        using var reopened=new Fixture(overlay,GraphicsSerializer.DeserializeFromUtf8Bytes(bytes));
        Assert.Equal(intact,Render(reopened.Canvas));

        var folder=Environment.GetEnvironmentVariable("PRISC_RESTORE_ERASE_PROOF");
        if (!overlay&&!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder,"masked.png"),broken);
            File.WriteAllBytes(Path.Combine(folder,"restored.png"),intact);
        }
    }

    [AvaloniaFact]
    public void LockedHiddenAndMultipleSelectionsStayUntouched()
    {
        var arrow=Arrow();var other=Sibling();var baseLayer=Base();
        arrow.EraseStrokes=Mask(arrow,new Point(110,80));
        other.EraseStrokes=Mask(other,new Point(80,160));
        using var f=new Fixture(false,baseLayer,arrow,other);
        f.Canvas.Tool=ToolType.Pointer;
        var snapshot=arrow.EraseStrokes;
        Assert.Equal(RestoreErasedAppearanceBlock.SelectOneObject,f.Canvas.RestoreErasedAppearance());
        f.Select(arrow);arrow.Locked=true;
        Assert.Equal(RestoreErasedAppearanceBlock.Locked,f.Canvas.RestoreErasedAppearance());
        arrow.Locked=false;arrow.Hidden=true;
        Assert.Equal(RestoreErasedAppearanceBlock.Hidden,f.Canvas.RestoreErasedAppearance());
        arrow.Hidden=false;f.Select(other,true);
        Assert.Equal(RestoreErasedAppearanceBlock.SelectOneObject,f.Canvas.RestoreErasedAppearance());
        Assert.Same(snapshot,arrow.EraseStrokes);Assert.Single(other.EraseStrokes);
        Assert.Equal(3,f.Canvas.GraphicsList.Count);
        f.Select(baseLayer);
        Assert.Equal(RestoreErasedAppearanceBlock.Locked,f.Canvas.RestoreErasedAppearance());
        Assert.Null(baseLayer.EraseStrokes);
    }

    [AvaloniaFact]
    public void InFlightEraserGestureCannotBeClearedByRestore()
    {
        var arrow=Arrow();using var f=new Fixture(false,Base(),arrow);
        f.Canvas.Tool=ToolType.Eraser;
        var p=f.Down(new Point(105,80));
        Assert.True(f.Canvas.IsToolDragActive);
        Assert.Equal(RestoreErasedAppearanceBlock.ActiveEdit,f.Canvas.RestoreErasedAppearance());
        f.Up(p,new Point(105,80));
    }
}
