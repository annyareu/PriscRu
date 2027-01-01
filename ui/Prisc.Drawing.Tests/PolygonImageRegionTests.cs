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
    [AvaloniaFact]
    public void UnlockedCutPolygonMovesResizesRotatesAndKeepsConcavityAndSavedPixels()
    {
        using var s = new Scene(); var c=s.Canvas;
        s.ClosePolygon();
        var path=NewPath();
        try
        {
            Assert.True(c.ApplyImageRegion(path,true,Colors.Blue));
            var cover=Assert.IsType<GraphicFilledRectangle>(c.GraphicsList[2]);
            var id=cover.Id;
            var fragment=Assert.IsType<GraphicImage>(c.GraphicsList[3]);
            fragment.Move(45,0);c.AddCommandToHistory(false);c.UnselectAll();
            Assert.True(cover.Locked);
            Assert.Null(c.ToolPointer.MakeHitTest(c,new Point(28,48),out _,includeLocked:true));
            c.SelectAll();Assert.DoesNotContain(cover,c.GraphicsList.SelectedItems);c.UnselectAll();
            c.ToggleHidden(cover);Assert.False(cover.Hidden);
            Assert.False(c.DeleteGraphics(new[]{cover}));
            c.ToggleLocked(cover);Assert.False(cover.Locked);
            c.SetPanelSelection(cover,false);Dispatcher.UIThread.RunJobs();
            Assert.Same(cover,c.ToolPointer.MakeHitTest(c,new Point(28,48),out _));
            Assert.False(c.SubjectSkill.HasFlag(Skill.Radius));
            s.Drag(new Point(28,48),new Point(38,58));
            Assert.Equal(new Rect(30,30,40,40),cover.UnrotatedBounds);
            Assert.True(cover.Contains(new Point(35,55)));
            Assert.False(cover.Contains(new Point(55,55)));
            using(var pixels=Render(c))
            {
                Assert.Equal(SKColors.Blue,pixels.GetPixel(35,55));
                Assert.Equal(SKColors.Red,pixels.GetPixel(55,55)); // hole, not stretched opaque bounding box
            }

            var corner=cover.GetHandle(5,c.CanvasUiElementScale);
            s.Drag(corner,corner+new Vector(20,20));
            Assert.Equal(new Rect(30,30,60,60),cover.UnrotatedBounds);
            Assert.True(cover.Contains(new Point(40,75)));
            Assert.False(cover.Contains(new Point(70,75)));
            c.ObjectAngle=90;Dispatcher.UIThread.RunJobs();
            Assert.Equal(90,cover.Angle);
            Assert.True(cover.Contains(cover.ApplyRotation(new Point(40,75))));
            Assert.False(cover.Contains(cover.ApplyRotation(new Point(70,75))));
            var document=UndoManager.SerializeDocument(c);
            var history=(JsonObject)JsonNode.Parse(c.SerializeHistory().ToJsonString())!;
            var reopened=new DrawingCanvas();
            reopened.RestoreState(document);Assert.True(reopened.TryRestoreHistory(history,document));
            var restored=Assert.IsType<GraphicFilledRectangle>(Assert.Single(reopened.GraphicsList,g=>g.Id==id));
            Assert.False(restored.Locked);Assert.Equal(90,restored.Angle);
            Assert.Equal(cover.UnrotatedBounds,restored.UnrotatedBounds);
            using(var first=Render(c))
            using(var second=Render(reopened))
            {
                Assert.Equal(first.Width,second.Width);Assert.Equal(first.Height,second.Height);
                for(int y=0;y<first.Height;y++)for(int x=0;x<first.Width;x++)
                    Assert.Equal(first.GetPixel(x,y),second.GetPixel(x,y));
            }
            reopened.Undo();
            // Replaying history restores the prior transformed geometry rather than baking pixels.
            reopened.Redo();
            var afterRedo=UndoManager.SerializeDocument(reopened);
            var diffs=UndoManager.GetChangedNodes(document,afterRedo);
            // Normalize() on a rotated rectangle can change top by ~3.6e-15 when replayed.
            // Every non-coordinate field (including original contour, reference frame, id,
            // lock policy, color and rotation) must match bit-for-bit.
            Assert.All(diffs, changedPath => Assert.Equal("root/Graphics/" + id + "/top", changedPath));
            var final=Assert.IsType<GraphicFilledRectangle>(Assert.Single(reopened.GraphicsList,g=>g.Id==id));
            Assert.InRange(Math.Abs(final.Top-cover.Top),0,1e-12);
            Assert.False(final.Locked);Assert.Equal(cover.Angle,final.Angle);
            using(var first=Render(c))
            using(var second=Render(reopened))
            {
                Assert.Equal(first.Width,second.Width);Assert.Equal(first.Height,second.Height);
                for(int y=0;y<first.Height;y++)for(int x=0;x<first.Width;x++)
                    Assert.Equal(first.GetPixel(x,y),second.GetPixel(x,y));
            }
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void LegacyCoverWithoutNewFieldsIsLockedAndUnlockPersistsWithoutChangingOrdinaryRectangle()
    {
        Assert.True(RegionShape.TryPolygon(Outline,out var polygon));
        var legacy=GraphicFilledRectangle.CreateRegionCover(Colors.Blue,polygon.Bounds,polygon);
        var ordinary=new GraphicFilledRectangle(Colors.Red,new Rect(0,0,100,100));
        var array=JsonNode.Parse(GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{ordinary,legacy}))!.AsArray();
        array[1]!.AsObject().Remove("regionCoverUnlocked");
        array[1]!.AsObject().Remove("regionCoverReferenceBounds");
        array[1]!["locked"]=false;
        var loaded=GraphicsSerializer.DeserializeFromUtf8Bytes(System.Text.Encoding.UTF8.GetBytes(array.ToJsonString()));
        Assert.False(loaded[0].Locked);
        var cover=Assert.IsType<GraphicFilledRectangle>(loaded[1]);
        Assert.True(cover.Locked);
        cover.IsSelected=true;Assert.False(cover.IsSelected);
        cover.ObjectColor=Colors.Green;Assert.Equal(Colors.Blue,cover.ObjectColor);
        var c=new DrawingCanvas{Tool=ToolType.Pointer};
        c.GraphicsList.AddRange(loaded);c.AddCommandToHistory(false);c.ToggleLocked(cover);
        Assert.False(cover.Locked);c.SetPanelSelection(cover,false);
        cover.Move(10,10);c.AddCommandToHistory(false);
        Assert.True(cover.Contains(new Point(35,55)));
        Assert.False(cover.Contains(new Point(55,55)));
        var saved=UndoManager.SerializeDocument(c);var reloaded=new DrawingCanvas();reloaded.RestoreState(saved);
        var after=Assert.IsType<GraphicFilledRectangle>(reloaded.GraphicsList.Last());
        Assert.False(after.Locked);Assert.True(after.Contains(new Point(35,55)));
        Assert.False(after.Contains(new Point(55,55)));
        reloaded.SetPanelSelection(after,false);
        reloaded.ToggleLocked(after);Assert.True(after.Locked);Assert.False(after.IsSelected);
        reloaded.Undo();Assert.False(reloaded.GraphicsList.Last().Locked);
    }

    [AvaloniaFact]
    public void LockedCutCoverIsExcludedFromStyleBroadcastAndCanBeReorderedOnlyAfterUnlock()
    {
        var c=new DrawingCanvas{Tool=ToolType.Pointer};
        var a=new GraphicFilledRectangle(Colors.Green,new Rect(5,5,20,20));
        var b=GraphicFilledRectangle.CreateRegionCover(Colors.Blue,new Rect(5,5,20,20));
        c.GraphicsList.Add(a);c.GraphicsList.Add(b);c.AddCommandToHistory(false);
        c.SetPanelSelection(a,false);
        Assert.Equal(0,c.CopyStyleToSimilar());
        Assert.Equal(Colors.Blue,b.ObjectColor);
        c.MoveGraphicToIndex(b,0);Assert.Same(b,c.GraphicsList.Last());
        c.ToggleLocked(b);c.SetPanelSelection(b,false);
        Assert.Same(b,Assert.Single(c.GraphicsList.SelectedItems));
        Assert.False(c.HasStyleSubject);
        c.MoveGraphicToIndex(b,0);Assert.Same(b,c.GraphicsList.First());
        b.Move(10,10);
        Assert.Equal(new Rect(15,15,20,20),b.UnrotatedBounds);
        c.Delete();Assert.DoesNotContain(b,c.GraphicsList);
        c.Undo();Assert.Contains(c.GraphicsList,g=>g is GraphicFilledRectangle { IsRegionCover: true });
    }
}
