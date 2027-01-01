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
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public class PartialEraserTests
{
    private sealed class Fixture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public Fixture(bool overlay, params GraphicBase[] graphics) : this(overlay, false, graphics) { }
        public Fixture(bool overlay, bool editorAll, params GraphicBase[] graphics)
        {
            SettingsRoot.Current ??= new SettingsRoot();
            Canvas = new DrawingCanvas { IsOverlayMode = overlay, EditorUsesAllOverlayEraser=editorAll, Tool = ToolType.None };
            if(!editorAll) Canvas.ToolEraser.WholeObjectsForTest = false;
            foreach (var g in graphics) Canvas.GraphicsList.Add(g);
            Canvas.AddCommandToHistory(false);
            Canvas.Tool = ToolType.Eraser;
            Window = new Window { Width = 400, Height = 300, Content = Canvas };
            Window.Show(); Dispatcher.UIThread.RunJobs();
        }
        private InputElement Source => Canvas.Children[0];
        private Point Root(Point p) => Canvas.TranslatePoint(p, Window) ?? p;
        public IPointer Down(Point p)
        {
            var pointer = new Pointer(42, PointerType.Mouse, true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source, pointer, Window, Root(p), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));
            return pointer;
        }
        public void Move(IPointer pointer, Point p) =>
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, Source, pointer, Window, Root(p), 16,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        public void Up(IPointer pointer, Point p) =>
            Source.RaiseEvent(new PointerReleasedEventArgs(Source, pointer, Window, Root(p), 32,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
        public void Stroke(Point a, Point b)
        {
            var pointer = Down(a); Move(pointer, b); Up(pointer, b); Dispatcher.UIThread.RunJobs();
        }
        public void Dispose() => Window.Close();
    }

    private static GraphicFilledRectangle Base() =>
        new GraphicFilledRectangle(Colors.Blue, new Rect(0, 0, 200, 200)) { Locked = true };
    private static GraphicFilledRectangle Shape() =>
        new GraphicFilledRectangle(Colors.White, new Rect(30, 30, 120, 120));
    private static SKColor Pixel(DrawingCanvas canvas, int x, int y)
    {
        using var rendered = canvas.GraphicsList.DrawGraphicsToBitmap(null);
        using var memory = new MemoryStream();
        rendered.Save(memory, PngBitmapEncoderOptions.Default); memory.Position = 0;
        using var bitmap = SKBitmap.Decode(memory);
        return bitmap.GetPixel(x, y);
    }
    private static SKColor ColorAt(DrawingCanvas canvas, int x, int y) => Pixel(canvas, x, y);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutedEraserMasksOnlyTarget_UndoRedoAndReopen(bool overlay)
    {
        var lower = Base(); var shape = Shape();
        using var f = new Fixture(overlay, lower, shape);
        Assert.Equal(SKColors.White, Pixel(f.Canvas, 80, 80));
        f.Stroke(new Point(80, 60), new Point(80, 120));
        Assert.Single(shape.EraseStrokes!); Assert.Null(lower.EraseStrokes);
        Assert.Equal(2, f.Canvas.GraphicsList.Count);
        Assert.Equal(SKColors.Blue, Pixel(f.Canvas, 80, 80));
        Assert.Equal(SKColors.White, Pixel(f.Canvas, 110, 80));
        f.Canvas.Undo(); Assert.Equal(SKColors.White, Pixel(f.Canvas, 80, 80));
        f.Canvas.Redo(); Assert.Equal(SKColors.Blue, Pixel(f.Canvas, 80, 80));
        var payload = GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g => g).ToArray());
        var restored = GraphicsSerializer.DeserializeFromUtf8Bytes(payload);
        using var reopened = new Fixture(overlay, restored);
        Assert.Equal(SKColors.Blue, Pixel(reopened.Canvas, 80, 80));
        Assert.Equal(SKColors.White, Pixel(reopened.Canvas, 110, 80));
        var re = Assert.IsType<GraphicFilledRectangle>(reopened.Canvas.GraphicsList[1]);
        re.Move(20, 0);
        Assert.Equal(SKColors.Blue, Pixel(reopened.Canvas, 100, 80));
        Assert.Equal(SKColors.White, Pixel(reopened.Canvas, 70, 80));
        re.Right += 30;
        re.Angle = 90;
        var stroke = Assert.Single(re.EraseStrokes!);
        var movedHole = stroke.Points[0] * EraseMask.GetFrame(re).ForStroke(stroke);
        Assert.True(re.IsErasedAt(movedHole));
        Assert.Equal(SKColors.Blue, Pixel(reopened.Canvas, (int)movedHole.X, (int)movedHole.Y));

    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutedBrushAndArrowEraseInk_ProtectedLayersAndCancelRemainUntouched(bool overlay)
    {
        var lower = Base();
        var brush = new GraphicBrush(Colors.White, 18, new Point(25, 50), BrushInkStyle.Solid);
        brush.AddSample(new Point(175,50), 30, 0.1);
        brush.EndStroke();
        var arrow = new GraphicArrow(Colors.Yellow, 8, new Point(25,110), new Point(175,110)) { DropShadowEffect = false };
        var locked = new GraphicFilledRectangle(Colors.Red, new Rect(40,90,35,40)) { Locked = true };
        using var f = new Fixture(overlay, lower, brush, arrow, locked);
        f.Stroke(new Point(100,50), new Point(100,80));
        Assert.Single(brush.EraseStrokes!);
        Assert.Equal(SKColors.Blue, Pixel(f.Canvas, 100, 50));
        Assert.Equal(SKColors.White, Pixel(f.Canvas, 55, 50));
        f.Stroke(new Point(58,110), new Point(105,110)); // starts on a locked foreground
        Assert.Null(arrow.EraseStrokes); Assert.Null(locked.EraseStrokes);
        f.Stroke(new Point(125,110), new Point(125,135));
        Assert.Single(arrow.EraseStrokes!);
        Assert.Equal(SKColors.Blue, Pixel(f.Canvas, 125, 110));
        var pointer = f.Down(new Point(150,110));
        f.Move(pointer, new Point(150,140));
        Assert.Equal(2, arrow.EraseStrokes.Length);
        f.Canvas.CancelCurrentOperation();
        Assert.Single(arrow.EraseStrokes);
        f.Up(pointer, new Point(150,140));
        Assert.Single(arrow.EraseStrokes);
    }

    [AvaloniaFact]
    public void EraserCannotTouchSourceImage_RegionCoverOrUnderlyingInk()
    {
        var white = Shape();
        var regionCover = GraphicFilledRectangle.CreateRegionCover(Colors.Black,new Rect(60,40,50,100));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".png");
        try
        {
            using (var pixels = new SKBitmap(50,150))
            {
                pixels.Erase(SKColors.Red);
                using var data = pixels.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(path, data.ToArray());
            }
            var image = new GraphicImage(path, new Rect(120,20,50,150), new PixelRect());
            using var f = new Fixture(false, Base(), white, regionCover, image);
            f.Stroke(new Point(80,80), new Point(40,80));
            f.Stroke(new Point(130,100), new Point(40,80));
            Assert.Null(white.EraseStrokes);
            Assert.Null(regionCover.EraseStrokes);
            Assert.Null(image.EraseStrokes);
            Assert.Equal(4, f.Canvas.GraphicsList.Count);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedThickOutlineUnchanged_AndStrokeNeverErasesAnotherShape(bool overlay)
    {
        var ellipse = new GraphicEllipse(Colors.White, 24, new Rect(50,50,100,100));
        ellipse.DropShadowEffect = false;
        var second = new GraphicFilledRectangle(Colors.Red, new Rect(15,80,30,40));
        using var f = new Fixture(overlay, Base(), second, ellipse);
        var outside = Pixel(f.Canvas, 145, 100);
        Assert.Equal(SKColors.White, outside);
        f.Stroke(new Point(60,100), new Point(29,100));
        Assert.Single(ellipse.EraseStrokes!); Assert.Null(second.EraseStrokes);
        Assert.Equal(SKColors.Red, Pixel(f.Canvas, 29,100));
        Assert.Equal(SKColors.Blue, Pixel(f.Canvas, 55,100));
        Assert.Equal(outside, Pixel(f.Canvas, 145,100));
    }

    private sealed class AllMode : IDisposable
    {
        private readonly SettingsEditor _settings;
        private readonly bool _all, _square;
        private readonly double _width;
        internal AllMode(double width=24, bool square=false)
        {
            SettingsRoot.Current ??= new SettingsRoot();
            _settings=SettingsRoot.Current.Editor;
            _all=_settings.EraserAllOverlays; _square=_settings.EraserSquare; _width=_settings.EraserWidth;
            _settings.EraserAllOverlays=true;
            _settings.EraserSquare=square;
            _settings.EraserWidth=width;
        }
        public void Dispose()
        {
            _settings.EraserAllOverlays=_all; _settings.EraserSquare=_square; _settings.EraserWidth=_width;
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllOverlayStroke_HitsBothCrossedArrows_OnlyThoseAndAtomicHistory(bool overlay)
    {
        using var mode=new AllMode();
        var horizontal=new GraphicArrow(Colors.Yellow,8,new Point(35,100),new Point(165,100)) {DropShadowEffect=false};
        var vertical=new GraphicArrow(Colors.White,8,new Point(100,35),new Point(100,165)) {DropShadowEffect=false};
        var others=Enumerable.Range(0,8).Select(i=>new GraphicFilledRectangle(Colors.Red,new Rect(10+i*20,10,10,10))).ToArray();
        using var f=new Fixture(overlay,new GraphicBase[]{Base(),horizontal,vertical}.Concat(others).ToArray());
        var before=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
        // Ctrl+A and layer-panel selection while the eraser is active leave the document static.
        f.Canvas.SelectAll(); f.Canvas.SetPanelSelection(horizontal,false);
        Assert.Equal(0,f.Canvas.SelectedCount);
        f.Stroke(new Point(100,100),new Point(100,100));
        Assert.Single(horizontal.EraseStrokes); Assert.Single(vertical.EraseStrokes);
        Assert.All(others,g=>Assert.Null(g.EraseStrokes));
        Assert.Null(f.Canvas.GraphicsList[0].EraseStrokes);
        Assert.Equal(SKColors.Blue,Pixel(f.Canvas,100,100));
        Assert.Equal(SKColors.Yellow,Pixel(f.Canvas,60,100));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,100,60));
        Assert.Equal(0,f.Canvas.SelectedCount);
        var after=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
        f.Canvas.Undo(); Assert.Equal(before,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
        f.Canvas.Redo(); Assert.Equal(after,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
        using var reopened=new Fixture(overlay,GraphicsSerializer.DeserializeFromUtf8Bytes(after));
        Assert.Equal(SKColors.Blue,Pixel(reopened.Canvas,100,100));
        reopened.Canvas.Tool=ToolType.Pointer;
        reopened.Canvas.SetPanelSelection(reopened.Canvas.GraphicsList[1],false);
        Assert.Equal(1,reopened.Canvas.SelectedCount);
        Assert.True(reopened.Canvas.GraphicsList[0].Locked);
    }

    [AvaloniaFact]
    public void AllOverlayAlphaCoverage_EmptyOutlineAndTransparentImagePixelsDoNotGetMask()
    {
        using var mode=new AllMode(4);
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try
        {
            using(var pixels=new SKBitmap(100,100))
            {
                pixels.Erase(SKColors.Transparent);
                for(int y=30;y<70;y++) for(int x=30;x<70;x++) pixels.SetPixel(x,y,SKColors.Red);
                using var data=pixels.Encode(SKEncodedImageFormat.Png,100); File.WriteAllBytes(file,data.ToArray());
            }
            var original=new GraphicImage(file,new Rect(0,0,100,100),new PixelRect());
            var bitmap=new GraphicImage(file,new Rect(100,0,100,100),new PixelRect());
            var ellipse=new GraphicEllipse(Colors.Yellow,4,new Rect(20,100,80,80)){DropShadowEffect=false};
            var cover=GraphicFilledRectangle.CreateRegionCover(Colors.Black,new Rect(110,110,40,40));
            using var f=new Fixture(false,Base(),original,bitmap,ellipse,cover);
            f.Canvas.ApplyOriginalImageLock(original,false);
            var baseline=GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{original,cover});
            f.Stroke(new Point(50,140),new Point(50,140));
            f.Stroke(new Point(110,10),new Point(110,10));
            Assert.Null(ellipse.EraseStrokes); Assert.Null(bitmap.EraseStrokes);
            f.Stroke(new Point(50,50),new Point(50,50));
            f.Stroke(new Point(120,120),new Point(120,120));
            Assert.Null(original.EraseStrokes); Assert.Null(cover.EraseStrokes);
            Assert.Equal(baseline,GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{original,cover}));
            Assert.False(original.Locked);
            f.Stroke(new Point(150,50),new Point(150,50));
            Assert.Single(bitmap.EraseStrokes); Assert.Equal(SKColors.Blue,Pixel(f.Canvas,150,50));
            Assert.Equal(SKColors.Red,Pixel(f.Canvas,157,50));
            f.Stroke(new Point(60,102),new Point(60,102));
            Assert.Single(ellipse.EraseStrokes);
        }
        finally { File.Delete(file); }
    }

    [AvaloniaTheory]
    [InlineData(false,0.5)]
    [InlineData(false,1)]
    [InlineData(false,2)]
    [InlineData(true,1)]
    public void OneImagePixelAndSquareCorners_SaveReopenAndMoveResize(bool overlay,double zoom)
    {
        using var mode=new AllMode(1,true);
        var shape=Shape();
        using var f=new Fixture(overlay,Base(),shape);
        f.Canvas.ContentScale=zoom;
        f.Stroke(new Point(80,80),new Point(80,80));
        Assert.Equal(1,Assert.Single(shape.EraseStrokes).Width);
        Assert.True(shape.EraseStrokes[0].Square);
        Assert.Equal(SKColors.Blue,Pixel(f.Canvas,80,80));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,79,80));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,81,80));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,80,79));
        Assert.Equal(SKColors.White,Pixel(f.Canvas,80,81));
        SettingsRoot.Current.Editor.EraserWidth=12;
        f.Stroke(new Point(110.5,110.5),new Point(110.5,110.5));
        Assert.Equal(SKColors.Blue,Pixel(f.Canvas,105,105)); // square corner, outside equivalent circle
        Assert.Equal(SKColors.White,Pixel(f.Canvas,103,103));
        var payload=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
        using var reopened=new Fixture(overlay,GraphicsSerializer.DeserializeFromUtf8Bytes(payload));
        var restored=Assert.IsType<GraphicFilledRectangle>(reopened.Canvas.GraphicsList[1]);
        Assert.All(restored.EraseStrokes,stroke=>Assert.True(stroke.Square));
        Assert.Equal(SKColors.Blue,Pixel(reopened.Canvas,105,105));
        restored.Move(10,0);
        restored.Right+=15;
        restored.Angle=90;
        var moved=restored.EraseStrokes[1].Points[0]*EraseMask.GetFrame(restored).ForStroke(restored.EraseStrokes[1]);
        Assert.True(restored.IsErasedAt(moved));
        Assert.Equal(SKColors.Blue,Pixel(reopened.Canvas,(int)moved.X,(int)moved.Y));
    }

    [AvaloniaFact]
    public void AllOverlayCancelAndLargeWidth()
    {
        using var mode=new AllMode(512);
        var a=Shape(); var b=new GraphicFilledRectangle(Colors.Red,new Rect(45,50,40,40));
        var locked=new GraphicFilledRectangle(Colors.Yellow,new Rect(50,50,40,40)){Locked=true};
        using var f=new Fixture(false,Base(),a,b,locked);
        var pointer=f.Down(new Point(65,65));
        Assert.Single(a.EraseStrokes); Assert.Single(b.EraseStrokes); Assert.Null(locked.EraseStrokes);
        f.Canvas.CancelCurrentOperation(); f.Up(pointer,new Point(65,65));
        Assert.Null(a.EraseStrokes); Assert.Null(b.EraseStrokes); Assert.Null(locked.EraseStrokes);
        Assert.True(locked.Locked);
        f.Canvas.Tool=ToolType.Eraser;
        f.Stroke(new Point(65,65),new Point(65,65));
        Assert.Equal(512,Assert.Single(a.EraseStrokes).Width);
        Assert.Equal(512,Assert.Single(b.EraseStrokes).Width);
        Assert.Equal(SKColors.Yellow,Pixel(f.Canvas,60,60));
        Assert.Equal(SKColors.Blue,Pixel(f.Canvas,100,100));
    }

    [AvaloniaFact]
    public void AllOverlayTextNoteAndPath_RenderAndPreserveEditableObjects()
    {
        using var mode=new AllMode(12);
        var text=new GraphicText(Colors.Transparent,0,new Point(100,50),0,"HELLO")
            {Foreground=Colors.Red,FontSize=30,DropShadowEffect=false};
        using(var f=new Fixture(false,Base(),text))
        {
            // Find actual painted text ink rather than a pointer hit box.
            Point glyph=default;
            using(var rendered=f.Canvas.GraphicsList.DrawGraphicsToBitmap(null))
            using(var bytes=new MemoryStream())
            {
                rendered.Save(bytes,PngBitmapEncoderOptions.Default);
                using var pixels=SKBitmap.Decode(bytes.ToArray());
                for(int y=0;y<pixels.Height && glyph==default;y++)
                    for(int x=0;x<pixels.Width;x++)
                    {
                        var c=pixels.GetPixel(x,y);
                        if(c.Red>150 && c.Blue<100 && c.Green<100){glyph=new Point(x+0.5,y+0.5);break;}
                    }
            }
            Assert.NotEqual(default,glyph);
            f.Stroke(glyph,glyph);
            Assert.Single(text.EraseStrokes); Assert.Equal("HELLO",text.Body);
            Assert.Equal(SKColors.Blue,Pixel(f.Canvas,(int)glyph.X,(int)glyph.Y));
            var data=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            Assert.Equal("HELLO",Assert.IsType<GraphicText>(GraphicsSerializer.DeserializeFromUtf8Bytes(data)[1]).Body);
        }
        var note=new GraphicStickyNote(Colors.LightYellow,new Point(100,100),0.7,0,null,"Note")
            {DropShadowEffect=false};
        using(var f=new Fixture(false,Base(),note))
        {
            var n=note.Bounds.Center; f.Stroke(n,n);
            Assert.Single(note.EraseStrokes);
            var data=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            Assert.Single(Assert.IsType<GraphicStickyNote>(GraphicsSerializer.DeserializeFromUtf8Bytes(data)[1]).EraseStrokes);
        }
        var path=new GraphicPath(Colors.White,4,new Point(20,170))
            {DropShadowEffect=false,Anchors=new[]{PathAnchor.Corner(new Point(20,170)),PathAnchor.Corner(new Point(180,170))}};
        using(var f=new Fixture(false,Base(),path))
        {
            f.Stroke(new Point(100,170),new Point(100,170));
            Assert.Single(path.EraseStrokes); Assert.Equal(2,path.Anchors.Length);
            Assert.Equal(SKColors.Blue,Pixel(f.Canvas,100,170));
            var data=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            var restoredPath=Assert.IsType<GraphicPath>(GraphicsSerializer.DeserializeFromUtf8Bytes(data)[1]);
            Assert.Single(restoredPath.EraseStrokes);
            restoredPath.Move(0,8);
            Assert.True(restoredPath.IsErasedAt(new Point(100,178)));
        }
    }

    // The screenshot host must choose all-overlays even if the user's old saved value
    // requested single-fragment or whole-object erasing. Neither old mode is rewritten.
    [AvaloniaTheory] [InlineData(false,false,false)] [InlineData(true,false,true)] [InlineData(false,true,true)]
    public void EditorEraserStartsOnOriginalSweepsTwoIndependentCrossedBrushesWithoutEmptyMasks(bool oldWhole,bool oldAll,bool square)
    {
        using var mode=new AllMode(6,square);
        var settings=SettingsRoot.Current.Editor;
        var old=(settings.EraserWholeObjects,settings.EraserAllOverlays);
        settings.EraserWholeObjects=oldWhole;settings.EraserAllOverlays=oldAll;
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try {
            using(var pixels=new SKBitmap(300,240)) {
                pixels.Erase(SKColors.White);
                using var data=pixels.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(path,data.ToArray());
            }
            var original=new GraphicImage(path,new Rect(0,0,300,240),default);
            var baseline=File.ReadAllBytes(path);
            var a=new GraphicBrush(Colors.Red,14,new Point(60,70),BrushInkStyle.Solid);
            a.AddSample(new Point(190,190),30,.1);a.EndStroke();
            var b=new GraphicBrush(Colors.Blue,14,new Point(190,70),BrushInkStyle.Solid);
            b.AddSample(new Point(60,190),30,.1);b.EndStroke();
            var empty=new GraphicRectangle(Colors.Green,3,new Rect(50,50,175,160)){DropShadowEffect=false};
            // Both the reference empty box and one untouched original click stay unchanged.
            // Horizontal sweep starts/ends INSIDE the outline, crosses both brushes between
            // the two input events (no position ever lands on the ink itself).
            var lockShape=new GraphicFilledRectangle(Colors.Yellow,new Rect(100,110,15,35)){Locked=true,DropShadowEffect=false};
            var hidden=new GraphicFilledRectangle(Colors.Brown,new Rect(145,110,15,40)){Hidden=true,DropShadowEffect=false};
            var cover=GraphicFilledRectangle.CreateRegionCover(Colors.Black,new Rect(180,120,18,18));
            using var f=new Fixture(false,true,original,a,b,empty,lockShape,hidden,cover);
            f.Canvas.ApplyOriginalImageLock(original,false);
            var history=0;f.Canvas.HistoryAppended+=(_,_)=>history++;
            var initial=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            var originalAndCover=GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{original,cover});
            Assert.True(f.Canvas.ToolEraser.AllOverlays);
            f.Stroke(new Point(74,125),new Point(74,125)); // empty inside the frame
            Assert.All(f.Canvas.GraphicsList,g=>Assert.Null(g.EraseStrokes));Assert.Equal(0,history);
            Assert.Equal(SKColors.Blue,Pixel(f.Canvas,125,130));
            void Proof(string name)
            {
                if(oldWhole || oldAll || Environment.GetEnvironmentVariable("PRISC_ERASER_PROOF_DIR") is not {Length:>0} directory)return;
                using var bitmap=f.Canvas.GraphicsList.DrawGraphicsToBitmap(null);
                using var file=File.Create(Path.Combine(directory,name+".png"));
                bitmap.Save(file,PngBitmapEncoderOptions.Default);
            }
            Proof("crossed-before");
            var pointer=f.Down(new Point(72,130));
            Assert.Equal(0,history);Assert.Null(a.EraseStrokes);Assert.Null(b.EraseStrokes);
            f.Move(pointer,new Point(210,130));
            Assert.Single(a.EraseStrokes);Assert.Single(b.EraseStrokes);
            Assert.Equal(SKColors.White,Pixel(f.Canvas,125,130));
            Assert.Equal(SKColors.Yellow,Pixel(f.Canvas,107,130));Assert.Equal(SKColors.Black,Pixel(f.Canvas,187,130));
            Assert.Equal(0,history);
            f.Up(pointer,new Point(210,130));Assert.Equal(1,history);
            Proof("crossed-after");
            Assert.Equal(7,f.Canvas.GraphicsList.Count);
            foreach(var untouched in new GraphicBase[]{original,empty,lockShape,hidden,cover})Assert.Null(untouched.EraseStrokes);
            Assert.Equal(originalAndCover,GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{original,cover}));
            Assert.Equal(baseline,File.ReadAllBytes(path));Assert.False(original.Locked);
            var after=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            f.Stroke(new Point(72,130),new Point(210,130));Assert.Equal(1,history);
            Assert.Equal(after,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
            f.Canvas.Undo();Assert.Equal(initial,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
            f.Canvas.Redo();Assert.Equal(after,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
            Assert.Equal(oldWhole,settings.EraserWholeObjects);Assert.Equal(oldAll,settings.EraserAllOverlays);
        } finally {
            (settings.EraserWholeObjects,settings.EraserAllOverlays)=old;
            File.Delete(path);
        }
    }

    [AvaloniaTheory] [InlineData(true,false)] [InlineData(false,true)] [InlineData(false,false)]
    public void EraserHostScopeKeepsScreenDrawingLegacyPreference(bool whole,bool all)
    {
        var settings=SettingsRoot.Current.Editor;var saved=(settings.EraserWholeObjects,settings.EraserAllOverlays);
        try {
            settings.EraserWholeObjects=whole;settings.EraserAllOverlays=all;
            var canvas=new DrawingCanvas{EditorUsesAllOverlayEraser=true,IsOverlayMode=true};
            Assert.Equal(!whole&&all,canvas.ToolEraser.AllOverlays);
            canvas.IsOverlayMode=false;
            Assert.True(canvas.ToolEraser.AllOverlays);
            Assert.Equal(whole,settings.EraserWholeObjects);Assert.Equal(all,settings.EraserAllOverlays);
        }finally{(settings.EraserWholeObjects,settings.EraserAllOverlays)=saved;}
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatingIdenticalClickInErasedInkDoesNotCreateAnotherStroke(bool square)
    {
        using var mode=new AllMode(24,square);
        var shape=Shape();
        using var f=new Fixture(false,Base(),shape);
        f.Stroke(new Point(80,80),new Point(80,80));
        Assert.Single(shape.EraseStrokes);
        var saved=GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
        f.Stroke(new Point(80,80),new Point(80,80));
        Assert.Single(shape.EraseStrokes);
        Assert.Equal(saved,GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray()));
    }

    [AvaloniaTheory] [InlineData(.5,false)] [InlineData(1,true)] [InlineData(2,false)]
    public void ActualHoverFootprintTracksRealShapeZoomAndHidesOutsideExport(double zoom,bool square)
    {
        using var mode=new AllMode(40,square);
        using var f=new Fixture(false,true,Base());
        f.Canvas.ContentScale=zoom;
        f.Canvas.ContentOffset=new Point(20,20);
        Dispatcher.UIThread.RunJobs();
        var p=new Point(65,65);
        Point Root(Point q)=>f.Canvas.TranslatePoint(q,f.Window).Value;
        var source=f.Canvas.Children[0];
        var pointer=new Pointer(49,PointerType.Mouse,true);
        void At(Point q) => source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,pointer,
            f.Window,Root(q),75,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other),KeyModifiers.None));
        byte[] Pixels() {
            Dispatcher.UIThread.RunJobs();
            using var frame=f.Window.CaptureRenderedFrame();
            using var memory=new MemoryStream();frame.Save(memory,PngBitmapEncoderOptions.Default);
            return memory.ToArray();
        }
        byte[] before=Pixels();
        At(p);
        var nib=f.Canvas.EraserFootprintNow.Value;
        Assert.Equal(square,nib.Square); Assert.Equal(40,nib.Box.Width);
        Assert.Equal(65,nib.Box.Center.X,5);Assert.Equal(65,nib.Box.Center.Y,5);
        var right=Root(p+new Vector(20,0));var center=Root(p);
        Assert.Equal(20*zoom,right.X-center.X,5);
        byte[] after=Pixels();
        using var pixelsBefore=SKBitmap.Decode(before);
        using var pixelsAfter=SKBitmap.Decode(after);
        bool Changed(Point spot) {
            for(int y=(int)spot.Y-1;y<=(int)spot.Y+1;y++)
                for(int x=(int)spot.X-1;x<=(int)spot.X+1;x++)
                    if(pixelsBefore.GetPixel(x,y)!=pixelsAfter.GetPixel(x,y))return true;
            return false;
        }
        Assert.True(Changed(right)); Assert.False(Changed(center));
        Assert.Equal(square,Changed(Root(p+new Vector(19.5,19.5))));
        var capture=Environment.GetEnvironmentVariable("PRISC_ERASER_PROOF");
        if(!string.IsNullOrEmpty(capture)){
            Directory.CreateDirectory(capture);
            File.WriteAllBytes(Path.Combine(capture,$"cursor-{zoom:0.0}-{square}.png"),after);
        }
        Assert.Equal(SKColors.Blue,Pixel(f.Canvas,85,65));
        SettingsRoot.Current.Editor.EraserWidth=512;
        Assert.Equal(512,f.Canvas.EraserFootprintNow.Value.Box.Width);
        SettingsRoot.Current.Editor.EraserSquare=!square;
        Assert.Equal(!square,f.Canvas.EraserFootprintNow.Value.Square);
        f.Canvas.Tool=ToolType.Pointer;Assert.Null(f.Canvas.EraserFootprintNow);
        f.Canvas.Tool=ToolType.Eraser;Assert.Equal(512,SettingsRoot.Current.Editor.EraserWidth);
        SettingsRoot.Current.Editor.EraserSquare=true;
        SettingsRoot.Current.Editor.EraserWidth=1;
        At(new Point(42.8,87.1));Assert.Equal(new Rect(42,87,1,1),f.Canvas.EraserFootprintNow.Value.Box);
        f.Canvas.RaiseEvent(new PointerEventArgs(InputElement.PointerExitedEvent,f.Canvas,pointer,
            f.Window,Root(p),80,new PointerPointProperties(0,PointerUpdateKind.Other),0));
        Assert.Null(f.Canvas.EraserFootprintNow);
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void ActualRegionCutOrCopyCreatesEditableImage_EraserStartsOutsideAndRestoresWithoutTouchingFiles(bool cut)
    {
        using var mode=new AllMode(6,true);
        var dir=Directory.CreateTempSubdirectory("prisc-real-region-eraser");
        string source=Path.Combine(dir.FullName,"original.png"), piece=Path.Combine(dir.FullName,"piece.png");
        try {
            using(var bitmap=new SKBitmap(200,160)){
                bitmap.Erase(SKColors.White);
                for(int y=40;y<90;y++) for(int x=40;x<110;x++)bitmap.SetPixel(x,y,SKColors.Red);
                using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(source,data.ToArray());
            }
            var original=new GraphicImage(source,new Rect(0,0,200,160),default){DropShadowEffect=false};
            using var f=new Fixture(false,true,original);
            var originalData=File.ReadAllBytes(source);f.Canvas.ApplyOriginalImageLock(original,false);
            f.Canvas.Tool=ToolType.ImageRegion; f.Canvas.SetImageRegion(new Rect(40,40,70,50),true);
            Assert.True(f.Canvas.ApplyImageRegion(piece,cut,Colors.White));
            var image=Assert.IsType<GraphicImage>(f.Canvas.GraphicsList.Last());
            var pieceData=File.ReadAllBytes(piece);
            image.DropShadowEffect=false;
            image.Move(60,40);
            f.Canvas.AddCommandToHistory(false);f.Canvas.Tool=ToolType.Eraser;
            byte[] Snapshot()=>GraphicsSerializer.SerializeToUtf8Bytes(f.Canvas.GraphicsList.Select(g=>g).ToArray());
            var before=Snapshot();
            Assert.Equal(SKColors.Red,Pixel(f.Canvas,130,109));
            f.Stroke(new Point(130,70),new Point(130,136));
            var stroke=Assert.Single(image.EraseStrokes);Assert.Equal(6,stroke.Width);
            Assert.Null(original.EraseStrokes);Assert.Equal(SKColors.White,Pixel(f.Canvas,130,109));
            Assert.Equal(SKColors.Red,Pixel(f.Canvas,145,109));
            var after=Snapshot();f.Canvas.Undo();Assert.Equal(before,Snapshot());
            f.Canvas.Redo();Assert.Equal(after,Snapshot());
            Assert.Equal(originalData,File.ReadAllBytes(source));Assert.Equal(pieceData,File.ReadAllBytes(piece));
            if(cut) Assert.Null(f.Canvas.GraphicsList.OfType<GraphicFilledRectangle>().Single().EraseStrokes);
        }finally{dir.Delete(true);}
    }

    [AvaloniaFact]
    public void FootprintFollowsKeyboardStep_UsesActiveNibUntilReleaseThenReturnsToPhysicalPointer()
    {
        using var mode=new AllMode(8,true);
        using var f=new Fixture(false,true,Base());
        f.Canvas.ContentScale=1; f.Canvas.ContentOffset=default;
        var start=new Point(150,90);
        var pointer=f.Down(start);
        var settings=SettingsRoot.Current.Editor;
        int previousStep=settings.KeyboardStrokeStep;
        try {
            settings.KeyboardStrokeStep=7;
            Assert.True(f.Canvas.TryStepStroke(Key.Right,KeyModifiers.Shift));
            Assert.Equal(157,f.Canvas.EraserFootprintNow.Value.Box.Center.X,5);
            settings.EraserWidth=20;settings.EraserSquare=false;
            Assert.True(f.Canvas.EraserFootprintNow.Value.Square);
            Assert.Equal(8,f.Canvas.EraserFootprintNow.Value.Box.Width);
            f.Up(pointer,start);
            Assert.Equal(start.X,f.Canvas.EraserFootprintNow.Value.Box.Center.X,5);
            Assert.False(f.Canvas.EraserFootprintNow.Value.Square);
            Assert.Equal(20,f.Canvas.EraserFootprintNow.Value.Box.Width);
        }finally{settings.KeyboardStrokeStep=previousStep;}
    }

    [AvaloniaTheory] [InlineData(true)] [InlineData(false)]
    public void Actual512PixelNibAt2xDrawsBeyondTheOperatingSystemCursorLimit(bool square)
    {
        using var mode=new AllMode(512,square);
        using var f=new Fixture(false,true,Base());
        f.Window.Width=1160;f.Window.Height=320;
        Dispatcher.UIThread.RunJobs();f.Canvas.ContentScale=2;f.Canvas.ContentOffset=default;
        var source=f.Canvas.Children[0];
        var p=new Point(280,70);
        Point Root(Point q)=>f.Canvas.TranslatePoint(q,f.Window).Value;
        byte[] Frame() {
            Dispatcher.UIThread.RunJobs();
            using var frame=f.Window.CaptureRenderedFrame();
            using var stream=new MemoryStream();frame.Save(stream,PngBitmapEncoderOptions.Default);return stream.ToArray();
        }
        using var before=SKBitmap.Decode(Frame());
        source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,source,new Pointer(81,PointerType.Mouse,true),
            f.Window,Root(p),99,new PointerPointProperties(0,PointerUpdateKind.Other),0));
        using var after=SKBitmap.Decode(Frame());
        var at=Root(p+new Vector(256,0));var centre=Root(p);
        Assert.Equal(512,at.X-centre.X,5);Assert.True(at.X>0 && at.X<after.Width);
        bool ChangedNear(Point q){
            for(int y=(int)q.Y-1;y<=(int)q.Y+1;y++)
                for(int x=(int)q.X-1;x<=(int)q.X+1;x++)
                    if(before.GetPixel(x,y)!=after.GetPixel(x,y))return true;
            return false;
        }
        Assert.True(ChangedNear(at));
        Assert.False(ChangedNear(centre+new Vector(126,0)));
    }
}
