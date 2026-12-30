using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Tools;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class PolygonImageRegionTests
{
    static PolygonImageRegionTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static readonly Point[] Outline = [new(20,20),new(60,20),new(60,35),new(35,35),new(35,60),new(20,60)];
    private static string NewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".png");
    private static DrawingCanvas MakeCanvas()
    {
        var c = new DrawingCanvas();
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.DarkSlateGray,new Rect(0,0,100,100)));
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.Red,new Rect(20,20,40,40)));
        c.AddCommandToHistory(false);
        c.Tool = ToolType.ImageRegion;
        c.UsePolygonRegions = true;
        return c;
    }

    private static SKBitmap Render(DrawingCanvas c)
    {
        using var bitmap = c.GraphicsList.DrawGraphicsToBitmap(null);
        using var stream = new MemoryStream();
        bitmap.Save(stream,PngBitmapEncoderOptions.Default);
        return SKBitmap.Decode(stream.ToArray());
    }

    private sealed class Scene : IDisposable
    {
        public readonly DrawingCanvas Canvas = MakeCanvas();
        private readonly Window _window;
        private readonly Pointer _pointer = new(7,PointerType.Mouse,true);
        private InputElement Source => Canvas.Children[0];
        private ulong _time;
        private Point Root(Point p) => Canvas.TranslatePoint(p,_window) ?? p;
        public Scene()
        {
            _window = new Window {Width=800,Height=550,Content=Canvas};
            _window.Show(); Dispatcher.UIThread.RunJobs();
        }
        public void Down(Point p) => Source.RaiseEvent(new PointerPressedEventArgs(Source,_pointer,_window,Root(p),++_time,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
        public void Move(Point p) => Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,_pointer,_window,Root(p),++_time,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
        public void Up(Point p) => Source.RaiseEvent(new PointerReleasedEventArgs(Source,_pointer,_window,Root(p),++_time,
            new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
        public void Click(Point p) { Down(p);Up(p);Dispatcher.UIThread.RunJobs(); }
        public void Drag(Point a,Point b) { Down(a);Move(b);Up(b);Dispatcher.UIThread.RunJobs(); }
        public void ClosePolygon(bool enter = false)
        {
            foreach(var p in Outline) Click(p);
            Assert.False(Canvas.ImageRegionReady);
            if(enter) Assert.True(Canvas.HandleToolKey(Key.Enter));
            else Click(Outline[0]);
            Assert.True(Canvas.ImageRegionReady);
        }
        public void Dispose()=>_window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualRoutedPolygonCloseEditAndCopyPreservesPixelsAndTransparentConcaveHole(bool enter)
    {
        using var s=new Scene();
        var c=s.Canvas;
        var before=UndoManager.SerializeDocument(c);
        s.ClosePolygon(enter);
        Assert.True(c.ImageRegionShape.IsPolygon);
        Assert.Equal(6,c.ImageRegionShape.Vertices.Count);
        Assert.Empty(UndoManager.GetChangedNodes(before,UndoManager.SerializeDocument(c)));
        // Move one vertex, then body. Completed polygon still exists and applies.
        s.Drag(new Point(60,20),new Point(65,20));
        Assert.Contains(new Point(65,20),c.ImageRegionShape.Vertices);
        s.Drag(new Point(28,45),new Point(38,50));
        Assert.Contains(new Point(30,25),c.ImageRegionShape.Vertices);
        Assert.Empty(UndoManager.GetChangedNodes(before,UndoManager.SerializeDocument(c)));

        var path=NewPath();
        try
        {
            var shape=c.ImageRegionShape; var b=shape.Bounds;
            using var original=Render(c);
            Assert.True(c.ApplyImageRegion(path,false));
            using var file=SKBitmap.Decode(path);
            int inside=0,outside=0;
            for(int y=0;y<file.Height;y++)
            for(int x=0;x<file.Width;x++)
            {
                bool selected=shape.Contains(new Point(b.X+x+.5,b.Y+y+.5));
                var p=file.GetPixel(x,y);
                if(selected){inside++;Assert.Equal(original.GetPixel((int)b.X+x,(int)b.Y+y),p);}
                else {outside++;Assert.Equal((byte)0,p.Alpha);}
            }
            Assert.True(inside>0 && outside>0);
            Assert.Equal(3,c.Count);
            c.Undo();
            Assert.Empty(UndoManager.GetChangedNodes(before,UndoManager.SerializeDocument(c)));
            c.Redo();Assert.IsType<GraphicImage>(c.GraphicsList.Last());
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void CutPaintsOnlyPolygonAndIsNotSelectable_UndoRedoAndReopenPreserveActualPixels()
    {
        using var s = new Scene(); var c=s.Canvas;
        var before=UndoManager.SerializeDocument(c);s.ClosePolygon();
        var path=NewPath();
        try
        {
            Assert.True(c.ApplyImageRegion(path,true,Colors.Blue));
            var cover=Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[2]);
            Assert.True(cover.IsRegionCover);
            var image=Assert.IsType<GraphicImage>(c.GraphicsList[3]);
            image.Move(45,0);c.AddCommandToHistory(false);
            using(var pixels=Render(c))
            {
                Assert.Equal(SKColors.Blue,pixels.GetPixel(26,45)); // selected arm
                Assert.Equal(SKColors.Red,pixels.GetPixel(45,45)); // concave cut-out untouched
                Assert.Equal(SKColors.Red,pixels.GetPixel(71,45)); // moved fragment's arm
                Assert.Equal(new SKColor(47,79,79),pixels.GetPixel(90,45)); // transparent corner
            }
            c.SelectAll();Assert.DoesNotContain(cover,c.GraphicsList.SelectedItems);c.UnselectAll();
            var doc=UndoManager.SerializeDocument(c);
            var history=(JsonObject)JsonNode.Parse(c.SerializeHistory().ToJsonString());
            var reopened=new DrawingCanvas();
            reopened.RestoreState(doc);Assert.True(reopened.TryRestoreHistory(history,doc));
            using(var pixels=Render(reopened))
            {
                Assert.Equal(SKColors.Blue,pixels.GetPixel(26,45));
                Assert.Equal(SKColors.Red,pixels.GetPixel(45,45));
            }
            reopened.Undo();reopened.Undo();
            Assert.Empty(UndoManager.GetChangedNodes(before,UndoManager.SerializeDocument(reopened)));
            reopened.Redo();reopened.Redo();
            Assert.Empty(UndoManager.GetChangedNodes(doc,UndoManager.SerializeDocument(reopened)));
        }
        finally {File.Delete(path);}
    }

    [AvaloniaFact]
    public void DraftEscapeAndInvalidCrossingNeverCommit_ChangingModeClearsContour()
    {
        using var s=new Scene();var c=s.Canvas;
        var before=UndoManager.SerializeDocument(c);
        s.Click(new Point(20,20));s.Click(new Point(60,60));s.Click(new Point(20,60));s.Click(new Point(60,20));
        Assert.False(c.ImageRegionReady);
        c.CancelCurrentOperation();
        Assert.False(c.ImageRegionReady);Assert.Null(c.RegionPolygonPreview);
        Assert.Empty(UndoManager.GetChangedNodes(before,UndoManager.SerializeDocument(c)));
        Assert.Equal(ToolType.ImageRegion,c.Tool);
        s.ClosePolygon();
        c.UsePolygonRegions=false;
        Assert.False(c.ImageRegionReady);Assert.Null(c.RegionPolygonPreview);
    }

    [AvaloniaFact]
    public void PolygonDraftDeselectsOldObjectsBeforeDeleteCommand()
    {
        using var s = new Scene();
        var c = s.Canvas;
        c.GraphicsList[1].IsSelected = true;
        Assert.Equal(1, c.SelectedCount);
        var before = UndoManager.SerializeDocument(c);
        s.Click(Outline[0]);
        Assert.Equal(0, c.SelectedCount);
        c.Delete(); // same target routing as Delete command
        Assert.Equal(2, c.Count);
        Assert.Empty(UndoManager.GetChangedNodes(before, UndoManager.SerializeDocument(c)));
        Assert.False(c.ImageRegionReady);
        Assert.NotNull(c.RegionPolygonPreview);
    }

    [AvaloniaFact]
    public void AllTenPolygonTrackersRenderAsOrdinaryVertexHandles()
    {
        using var s = new Scene();
        var c = s.Canvas;
        var points = Enumerable.Range(0, 10)
            .Select(i => new Point(Math.Round(50 + 35 * Math.Cos(i * Math.PI / 5)),
                                    Math.Round(50 + 35 * Math.Sin(i * Math.PI / 5)))).ToArray();
        foreach (var p in points) s.Click(p);
        Assert.True(c.HandleToolKey(Key.Enter));
        Assert.Equal(10, c.ImageRegionOutline.HandleCount);
        var view = new Prisc.Drawing.Rendering.ArtworkView(c);
        view.Measure(new Size(100, 100)); view.Arrange(new Rect(0, 0, 100, 100));
        using var bitmap = new RenderTargetBitmap(new PixelSize(100, 100), new Vector(96, 96));
        bitmap.Render(view);
        using var bytes = new MemoryStream();
        bitmap.Save(bytes, PngBitmapEncoderOptions.Default);
        using var pixels = SKBitmap.Decode(bytes.ToArray());
        var accent = GraphicBase.HandleColor;
        var expected = new SKColor(accent.R,accent.G,accent.B,accent.A);
        for(int i=1;i<=10;i++)
        {
            var p = c.ImageRegionOutline.GetHandle(i, c.CanvasUiElementScale);
            Assert.Equal(expected, pixels.GetPixel((int)p.X, (int)p.Y));
            Assert.Equal(i, c.ImageRegionOutline.HitPart(p, c.CanvasUiElementScale));
        }
    }

    [AvaloniaFact]
    public void AutoFillPolygonSamplesExteriorRatherThanSelectedInterior()
    {
        var c=new DrawingCanvas();
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.DarkSlateGray,new Rect(0,0,100,100)));
        Assert.True(RegionShape.TryPolygon(Outline,out var shape));
        c.GraphicsList.Add(GraphicFilledRectangle.CreateRegionCover(Colors.Red,shape.Bounds,shape));
        c.AddCommandToHistory(false);
        c.Tool=ToolType.ImageRegion;c.UsePolygonRegions=true;
        c.SetImageRegionShape(shape,true);
        Assert.Equal(Colors.DarkSlateGray,c.SuggestImageRegionFill());
    }
}
