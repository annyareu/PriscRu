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

public sealed class ObscureEraserRoutingTests
{
    private static readonly Rect Area=new(0,0,350,240);
    private sealed class Scene : IDisposable
    {
        public readonly DirectoryInfo Dir=Directory.CreateTempSubdirectory();
        public readonly DrawingCanvas Canvas=new(){Tool=ToolType.Pointer};
        public readonly Window Window;
        public readonly GraphicImage Original;
        private readonly SettingsEditor _settings=SettingsRoot.Current.Editor;
        private readonly bool _all,_square,_whole;
        private readonly double _width;
        private ulong _time=1;
        public Scene(bool all,bool square=false,bool editorAll=false)
        {
            Canvas.EditorUsesAllOverlayEraser=editorAll;
            _all=_settings.EraserAllOverlays;_square=_settings.EraserSquare;_whole=_settings.EraserWholeObjects;
            _width=_settings.EraserWidth;
            _settings.EraserAllOverlays=all;_settings.EraserSquare=square;
            _settings.EraserWholeObjects=false;_settings.EraserWidth=12;
            Original=Make("base.png",Area);
            Canvas.GraphicsList.Add(Original);Canvas.ApplyOriginalImageLock(Original,true);
            Canvas.AddCommandToHistory(false);
            Window=new Window{Width=460,Height=310,Content=Canvas}; Window.Show();Pump();
        }
        public GraphicImage Make(string name,Rect r,byte alpha=255)
        {
            var f=Path.Combine(Dir.FullName,name);
            using var bm=new SKBitmap((int)r.Width,(int)r.Height);
            for(int y=0;y<bm.Height;y++)for(int x=0;x<bm.Width;x++)
                bm.SetPixel(x,y,((x/3+y/3)%2)==0?new SKColor(240,130,40,alpha):new SKColor(55,155,220,alpha));
            using var im=SKImage.FromBitmap(bm);using var encoded=im.Encode(SKEncodedImageFormat.Png,100);
            using(var fs=File.Create(f))encoded.SaveTo(fs);
            return new GraphicImage(f,r,default);
        }
        public static void Pump()=>Dispatcher.UIThread.RunJobs();
        private InputElement Source=>Canvas.Children[0];
        private Point Root(Point p)=>Canvas.TranslatePoint(p,Window)??p;
        public IPointer Down(Point p,KeyModifiers m=KeyModifiers.None)
        {
            var pointer=new Pointer(49,PointerType.Mouse,true);
            Source.RaiseEvent(new PointerPressedEventArgs(Source,pointer,Window,Root(p),_time+=15,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),m,1));
            Pump();return pointer;
        }
        public void Move(IPointer pointer,Point p,KeyModifiers m=KeyModifiers.None)
        {
            Source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,Source,pointer,Window,Root(p),_time+=15,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),m));Pump();
        }
        public void Up(IPointer pointer,Point p,KeyModifiers m=KeyModifiers.None)
        {
            Source.RaiseEvent(new PointerReleasedEventArgs(Source,pointer,Window,Root(p),_time+=15,
                new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),m,MouseButton.Left));Pump();
        }
        public void Click(Point p,KeyModifiers m=KeyModifiers.None)=>Up(Down(p,m),p,m);
        public void Drag(Point a,Point b)=>Up(Down(a),b);
        public void Add(params GraphicBase[] gs){foreach(var g in gs) Canvas.GraphicsList.Add(g);Canvas.AddCommandToHistory(false);}
        public void Commit()=>Canvas.AddCommandToHistory(false);
        public SKBitmap Render()=>ObscureEraserRoutingTests.Render(Canvas);
        public void Dispose()
        {
            Window.Close();_settings.EraserAllOverlays=_all;_settings.EraserSquare=_square;
            _settings.EraserWholeObjects=_whole;_settings.EraserWidth=_width;
            Dir.Delete(true);
        }
    }

    private static SKBitmap Render(DrawingCanvas canvas)
    {
        using var bitmap=GraphicCollection.DrawGraphicsRegionToBitmap(canvas.GraphicsList.GraphicsSnapshot(),Area,null);
        using var stream=new MemoryStream();bitmap.Save(stream,PngBitmapEncoderOptions.Default);stream.Position=0;
        return SKBitmap.Decode(stream);
    }

    private static void Equal(SKBitmap expected,SKBitmap actual)=>Assert.Equal(expected.Pixels,actual.Pixels);

    private static void Save(string name,SKBitmap bitmap)
    {
        var dir=Environment.GetEnvironmentVariable("PRISC_OBSCURE_ROUTING_PREVIEW");
        if(string.IsNullOrEmpty(dir))return;
        Directory.CreateDirectory(dir);
        using var img=SKImage.FromBitmap(bitmap);using var encoded=img.Encode(SKEncodedImageFormat.Png,100);
        using var dst=File.Create(Path.Combine(dir,name+".png"));encoded.SaveTo(dst);
    }

    [AvaloniaTheory]
    [InlineData(false,ObscureMode.Mosaic,false)]
    [InlineData(true,ObscureMode.Blur,false)]
    [InlineData(false,ObscureMode.Solid,false)]
    [InlineData(false,ObscureMode.Mosaic,true)]
    [InlineData(true,ObscureMode.Blur,true)]
    [InlineData(false,ObscureMode.Solid,true)]
    public void ActualAllOverlayStroke_PreviewOneCommitEffectsAndInkAndPlainInsert_ProtectionUndoReload(bool square,ObscureMode mode,bool editorAll)
    {
        using var s=new Scene(all:!editorAll,square,editorAll);
        if(editorAll) SettingsRoot.Current.Editor.EraserWholeObjects=true;
        var inserted=s.Make("effect.png",new Rect(108,40,120,125),160);
        var plain=s.Make("plain.png",new Rect(260,50,45,95));
        var hidden=s.Make("hidden.png",new Rect(45,40,95,120));hidden.Hidden=true;
        var arrow=new GraphicArrow(Colors.Lime,7,new Point(45,100),new Point(285,100)){DropShadowEffect=false};
        var hiddenShape=new GraphicFilledRectangle(Colors.Yellow,new Rect(60,70,25,70)){Hidden=true};
        var locked=new GraphicFilledRectangle(Colors.Red,new Rect(310,60,28,90)){Locked=true};
        var untouched=new GraphicFilledRectangle(Colors.Blue,new Rect(70,170,80,40));
        s.Original.AddObscuredArea(new Rect(30,40,245,115),9,ObscureMode.Solid,"base");
        s.Original.AddObscuredArea(new Rect(300,45,45,110),8,ObscureMode.Solid,"locked");
        s.Original.ObscuredShapes[1]=s.Original.ObscuredShapes[1] with {Locked=true};
        inserted.AddObscuredArea(new Rect(115,45,105,110),9,mode,"insert");
        hidden.AddObscuredArea(new Rect(50,45,80,110),8,ObscureMode.Solid,"hidden");
        s.Add(inserted,plain,hidden,arrow,hiddenShape,locked,untouched);
        var originalBytes=File.ReadAllBytes(s.Original.BitmapFilePath);
        var insertedBytes=File.ReadAllBytes(inserted.BitmapFilePath);
        using var before=s.Render();
        s.Canvas.Tool=ToolType.Eraser;
        int history=0;s.Canvas.HistoryAppended+=(_,_)=>history++;
        var p=s.Down(new Point(54,100)); s.Move(p,new Point(320,100));
        Assert.Single(s.Original.ObscuredShapes[0].EraseStrokes);Assert.Single(inserted.ObscuredShapes[0].EraseStrokes);
        Assert.Single(arrow.EraseStrokes);Assert.Single(plain.EraseStrokes);
        Assert.Null(locked.EraseStrokes);Assert.Null(hiddenShape.EraseStrokes);Assert.Null(untouched.EraseStrokes);
        Assert.Null(s.Original.EraseStrokes);Assert.Null(inserted.EraseStrokes); // mask only on this insertion
        Assert.Null(s.Original.ObscuredShapes[1].EraseStrokes);Assert.Null(hidden.ObscuredShapes[0].EraseStrokes);
        Assert.Equal(0,history); Assert.Equal(0,s.Canvas.SelectedCount);
        using var live=s.Render();
        s.Up(p,new Point(320,100));
        Assert.Equal(1,history);Assert.Equal(ToolType.Eraser,s.Canvas.Tool);
        using var after=s.Render();Equal(live,after);
        Assert.NotEqual(before.GetPixel(70,100),after.GetPixel(70,100));
        Assert.Equal(SKColors.Red,after.GetPixel(320,100));
        Assert.Equal(originalBytes,File.ReadAllBytes(s.Original.BitmapFilePath));
        Assert.Equal(insertedBytes,File.ReadAllBytes(inserted.BitmapFilePath));
        Assert.True(s.Original.Locked);
        s.Canvas.Undo();using var undone=s.Render();Equal(before,undone);
        Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);Assert.Null(inserted.ObscuredShapes[0].EraseStrokes);
        s.Canvas.Redo();using var redone=s.Render();Equal(after,redone);
        var doc=UndoManager.SerializeDocument(s.Canvas);var restored=new DrawingCanvas();restored.RestoreState(doc);
        using var reopen=Render(restored);Equal(after,reopen);
        var count=history;
        var repeat=s.Down(new Point(54,100));s.Move(repeat,new Point(320,100));s.Up(repeat,new Point(320,100));
        Assert.Equal(count,history);
        using var repeated=s.Render();Equal(after,repeated);
        if(mode==ObscureMode.Mosaic){Save("all-before",before);Save("all-after",after);}
    }

    [AvaloniaFact]
    public void PartialClickHitsOnlyTopEffect_ExplicitPointerAltSelectionPinsLowerForMultipleStrokes()
    {
        using var s=new Scene(all:false);
        s.Original.AddObscuredArea(new Rect(35,35,230,150),8,ObscureMode.Mosaic,"lower");
        s.Original.AddObscuredArea(new Rect(80,45,140,130),8,ObscureMode.Solid,"upper");
        s.Commit();
        s.Canvas.Tool=ToolType.Eraser;
        int history=0;s.Canvas.HistoryAppended+=(_,_)=>history++;
        s.Click(new Point(115,85));
        Assert.Single(s.Original.ObscuredShapes[1].EraseStrokes);
        Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);
        Assert.Equal(1,history);
        using var upperHole=s.Render();
        // Mosaic remains visible through the top solid hole.
        Assert.NotEqual(SKColors.Black,upperHole.GetPixel(115,85));
        var upper=s.Original.ObscuredShapes[1].EraseStrokes;
        s.Canvas.Tool=ToolType.Pointer;
        s.Click(new Point(150,90)); // top
        Assert.Equal(ObscureMode.Solid,Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems)).ObscureMode);
        s.Click(new Point(150,90),KeyModifiers.Alt); // lower
        Assert.Equal(ObscureMode.Mosaic,Assert.IsType<GraphicObscureHandle>(Assert.Single(s.Canvas.GraphicsList.SelectedItems)).ObscureMode);
        s.Canvas.Tool=ToolType.Eraser;
        Assert.Equal(0,s.Canvas.SelectedCount); // no handles while erasing
        s.Click(new Point(150,90));s.Click(new Point(175,115));
        Assert.Equal(2,s.Original.ObscuredShapes[0].EraseStrokes.Length);
        Assert.Same(upper,s.Original.ObscuredShapes[1].EraseStrokes);
        using var after=s.Render();
        Assert.Equal(SKColors.Black,after.GetPixel(150,90)); // upper mask stays intact
        // Tool switch releases the explicit target. The next click uses current topmost.
        s.Canvas.Tool=ToolType.Pointer;s.Canvas.Tool=ToolType.Eraser;
        s.Click(new Point(150,90));
        Assert.Equal(2,s.Original.ObscuredShapes[1].EraseStrokes.Length);
        Assert.Equal(2,s.Original.ObscuredShapes[0].EraseStrokes.Length);
    }

    [AvaloniaFact]
    public void LockedTopEffectBlocksSingleTargetAndTransparentInsertDoesNotInterceptLowerEffect()
    {
        using var s=new Scene(all:false);
        var insert=s.Make("transparent.png",new Rect(30,30,220,180),0);
        insert.AddObscuredArea(new Rect(35,35,210,165),8,ObscureMode.Blur,"invisible");
        s.Original.AddObscuredArea(new Rect(35,40,220,160),8,ObscureMode.Mosaic,"lower");
        s.Original.AddObscuredArea(new Rect(70,70,80,60),8,ObscureMode.Solid,"locked");
        s.Original.ObscuredShapes[1]=s.Original.ObscuredShapes[1] with {Locked=true};
        s.Add(insert);
        s.Canvas.Tool=ToolType.Eraser;
        s.Click(new Point(100,100));
        Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);Assert.Null(s.Original.ObscuredShapes[1].EraseStrokes);
        s.Click(new Point(180,120));
        Assert.Single(s.Original.ObscuredShapes[0].EraseStrokes);
        Assert.Null(insert.ObscuredShapes[0].EraseStrokes);
        Assert.Null(insert.EraseStrokes);
        // All mode still checks alpha inside the effect: the invisible blur remains untouched.
        SettingsRoot.Current.Editor.EraserAllOverlays=true;
        s.Click(new Point(200,140));
        Assert.Equal(2,s.Original.ObscuredShapes[0].EraseStrokes.Length);
        Assert.Null(insert.ObscuredShapes[0].EraseStrokes);
        // Solid over transparent pixels is itself visible, and the mask (not the image) is editable.
        insert.AddObscuredArea(new Rect(35,35,210,165),8,ObscureMode.Solid,"opaque");s.Commit();
        s.Click(new Point(180,160));
        Assert.Single(insert.ObscuredShapes[1].EraseStrokes);Assert.Null(insert.EraseStrokes);
        Assert.Null(insert.ObscuredShapes[0].EraseStrokes); // no phantom ink from the later Solid
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapeOrToolChangeCancelsCombinedPreviewWithoutLateReleaseOrHistory(bool toolChange)
    {
        using var s=new Scene(all:true);
        var overlay=new GraphicFilledRectangle(Colors.White,new Rect(40,40,235,150));
        s.Original.AddObscuredArea(new Rect(30,30,250,165),9,ObscureMode.Mosaic,"base");
        s.Add(overlay);using var before=s.Render();
        s.Canvas.Tool=ToolType.Eraser;
        int history=0;s.Canvas.HistoryAppended+=(_,_)=>history++;
        var p=s.Down(new Point(65,90));s.Move(p,new Point(220,90));
        Assert.Single(overlay.EraseStrokes);Assert.Single(s.Original.ObscuredShapes[0].EraseStrokes);
        if(toolChange)s.Canvas.Tool=ToolType.Arrow;
        else s.Canvas.CancelCurrentOperation();
        Scene.Pump();s.Up(p,new Point(220,90));
        Assert.Equal(0,history);Assert.Null(overlay.EraseStrokes);Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);
        using var cancelled=s.Render();Equal(before,cancelled);
    }
    [AvaloniaFact]
    public void DirectSingleGestureOnLockedMemberNeverErasesUnlockedSibling()
    {
        using var s=new Scene(all:false);
        var insert=s.Make("other-member.png",new Rect(80,40,180,150));
        s.Original.AddObscuredArea(new Rect(40,40,250,140),9,ObscureMode.Solid,"one-operation");
        insert.AddObscuredArea(new Rect(90,45,165,130),9,ObscureMode.Solid,"one-operation");
        insert.ObscuredShapes=[insert.ObscuredShapes[0] with {Locked=true}];
        s.Add(insert);
        s.Canvas.Tool=ToolType.Eraser;
        s.Click(new Point(140,90));
        Assert.Null(insert.ObscuredShapes[0].EraseStrokes);
        Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);
    }

}
