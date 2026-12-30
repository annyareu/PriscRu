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

public class PartialEraserTests
{
    private sealed class Fixture : IDisposable
    {
        public readonly DrawingCanvas Canvas;
        public readonly Window Window;
        public Fixture(bool overlay, params GraphicBase[] graphics)
        {
            SettingsRoot.Current ??= new SettingsRoot();
            Canvas = new DrawingCanvas { IsOverlayMode = overlay, Tool = ToolType.None };
            Canvas.ToolEraser.WholeObjectsForTest = false;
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
}
