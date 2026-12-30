using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Drawing.Graphics;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class ObscureEraseTests
{
    private static readonly Rect Area=new(0,0,320,220);
    private sealed class Scene : IDisposable
    {
        public readonly DirectoryInfo Dir=Directory.CreateTempSubdirectory();
        public readonly DrawingCanvas Canvas=new(){Tool=ToolType.Pointer};
        public readonly GraphicImage Original;
        public Scene()
        {
            Original=Make("original.png",Area);
            Canvas.GraphicsList.Add(Original);
            Canvas.ApplyOriginalImageLock(Original,true);
            Canvas.AddCommandToHistory(false);
        }
        public GraphicImage Make(string name,Rect bounds,bool transparent=false)
        {
            var p=Path.Combine(Dir.FullName,name);
            using var bmp=new SKBitmap((int)bounds.Width,(int)bounds.Height);
            for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++)
            {
                bool odd=((x/3+y/3)%2)==0;
                var c=odd?new SKColor(240,190,120,transparent?(byte)160:(byte)255):
                    new SKColor(40,100,180,transparent?(byte)90:(byte)255);
                bmp.SetPixel(x,y,c);
            }
            using var image=SKImage.FromBitmap(bmp);
            using var data=image.Encode(SKEncodedImageFormat.Png,100);
            using(var f=File.Create(p))data.SaveTo(f);
            return new GraphicImage(p,bounds,default);
        }
        public void Commit()=>Canvas.AddCommandToHistory(false);
        public SKBitmap Render()=>ObscureEraseTests.Render(Canvas.GraphicsList.GraphicsSnapshot());
        public void Dispose()=>Dir.Delete(true);
    }

    private static SKBitmap Render(System.Collections.Generic.IReadOnlyList<GraphicBase> graphics)
    {
        using var bitmap=GraphicCollection.DrawGraphicsRegionToBitmap(graphics,Area,null);
        using var stream=new MemoryStream();bitmap.Save(stream,PngBitmapEncoderOptions.Default);stream.Position=0;
        return SKBitmap.Decode(stream);
    }

    private static SKColor At(SKBitmap pixels,Point pt)=>pixels.GetPixel((int)pt.X,(int)pt.Y);
    private static void Equal(SKBitmap expected,SKBitmap actual)=>Assert.Equal(expected.Pixels,actual.Pixels);

    private static void SavePreview(string name,SKBitmap b)
    {
        var dir=Environment.GetEnvironmentVariable("PRISC_OBSCURE_ERASE_PREVIEW");
        if(string.IsNullOrEmpty(dir))return;
        System.IO.Directory.CreateDirectory(dir);
        using var image=SKImage.FromBitmap(b);using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        using var f=File.Create(Path.Combine(dir,name+".png"));encoded.SaveTo(f);
    }

    [AvaloniaTheory]
    [InlineData(ObscureMode.Blur,false)]
    [InlineData(ObscureMode.Mosaic,false)]
    [InlineData(ObscureMode.Solid,false)]
    [InlineData(ObscureMode.Solid,true)]
    public void FiveHolesInEffectShowRealLowerPixels_SourceProtected_NoOpAndHistory(ObscureMode mode,bool square)
    {
        using var s=new Scene(); using var raw=s.Render();var sourceBytes=File.ReadAllBytes(s.Original.BitmapFilePath);
        s.Original.AddObscuredArea(new Rect(30,25,245,170),8,mode,"effect",10);
        s.Original.AddObscuredArea(new Rect(280,30,30,80),6,ObscureMode.Solid,"untouched");
        s.Commit();
        var originalShape=s.Original.ObscuredShapes[0];var otherShape=s.Original.ObscuredShapes[1];
        using var before=s.Render();
        Point[] holes=[new(64,68),new(111,68),new(170,108),new(215,155),new(81,154)];
        foreach(var point in holes)
        {
            Assert.NotEqual(At(raw,point),At(before,point));
            Assert.Equal(1,s.Canvas.EraseObscureStroke(s.Original,0,[point],19,square));
        }
        using var after=s.Render();
        Assert.Equal(5,s.Original.ObscuredShapes[0].EraseStrokes.Length);
        Assert.Equal(otherShape,s.Original.ObscuredShapes[1]);Assert.Equal(originalShape.P0,s.Original.ObscuredShapes[0].P0);
        foreach(var point in holes)
        {
            Assert.Equal(At(raw,point),At(after,point));
            Assert.DoesNotContain(0,s.Original.ObscuresAt(point));
        }
        // Outside the new holes nothing in the old scene changes.
        for(int y=0;y<before.Height;y++) for(int x=0;x<before.Width;x++)
            if(holes.All(h=>Math.Abs(x+.5-h.X)>11 || Math.Abs(y+.5-h.Y)>11))
                Assert.Equal(before.GetPixel(x,y),after.GetPixel(x,y));
        Assert.Equal(0,s.Canvas.EraseObscureStroke(s.Original,0,[holes[0]],19,square));
        Assert.Equal(0,s.Canvas.EraseObscureStroke(s.Original,0,[new Point(5,5)],3,square));
        Assert.Equal(0,s.Canvas.EraseObscureStroke(s.Original,0,[new Point(double.NaN,3)],3,square));
        Assert.Equal(sourceBytes,File.ReadAllBytes(s.Original.BitmapFilePath));Assert.True(s.Original.Locked);
        Assert.Single(s.Canvas.GraphicsList);
        var doc=UndoManager.SerializeDocument(s.Canvas);var history=s.Canvas.SerializeHistory();
        var reopened=new DrawingCanvas();reopened.RestoreState(doc);
        Assert.True(reopened.TryRestoreHistory(history,doc));
        using var persisted=Render(reopened.GraphicsList.GraphicsSnapshot());Equal(after,persisted);
        for(int i=0;i<5;i++)reopened.Undo();
        using var undone=Render(reopened.GraphicsList.GraphicsSnapshot());Equal(before,undone);
        for(int i=0;i<5;i++)reopened.Redo();
        using var redone=Render(reopened.GraphicsList.GraphicsSnapshot());Equal(after,redone);
        if(!square)
        {
            SavePreview(mode+"-before",before);SavePreview(mode+"-after",after);
        }
    }

    [AvaloniaTheory]
    [InlineData(ObscureMode.Blur)]
    [InlineData(ObscureMode.Mosaic)]
    [InlineData(ObscureMode.Solid)]
    public void ErasingEffectOnInsertedTranslucentImageKeepsItsOwnBitmapAndOtherLayers(ObscureMode mode)
    {
        using var s=new Scene();
        var insert=s.Make("insert.png",new Rect(65,35,180,140),transparent:true);insert.OpacityPercent=80;
        s.Canvas.GraphicsList.Add(insert);
        var overlay=new GraphicFilledRectangle(Colors.Lime,new Rect(190,100,60,55));
        s.Canvas.GraphicsList.Add(overlay);
        s.Original.AddObscuredArea(new Rect(30,25,260,175),10,ObscureMode.Solid,"base");
        s.Commit();
        using var preceding=s.Render();
        insert.AddObscuredArea(new Rect(75,45,165,120),9,mode,"insert");
        s.Commit();
        using var before=s.Render();var baseShape=s.Original.ObscuredShapes[0];
        var bytes=File.ReadAllBytes(insert.BitmapFilePath);
        var hole=new Point(140,90);
        Assert.NotEqual(At(preceding,hole),At(before,hole));
        Assert.Equal(1,s.Canvas.EraseObscureStroke(insert,0,[hole,new Point(220,120)],17));
        using var after=s.Render();
        Assert.Equal(At(preceding,hole),At(after,hole));
        // Shape above the inserted image stays visible and unchanged.
        Assert.Equal(SKColors.Lime,At(after,new Point(220,120)));
        Assert.Equal(At(before,new Point(90,60)),At(after,new Point(90,60)));
        Assert.Equal(baseShape,s.Original.ObscuredShapes[0]);
        Assert.Equal(bytes,File.ReadAllBytes(insert.BitmapFilePath));
        Assert.Same(overlay,s.Canvas.GraphicsList.Last());
        Assert.Null(insert.EraseStrokes); // no transparent cut in the IMAGE
        if(mode==ObscureMode.Mosaic){SavePreview("insert-before",before);SavePreview("insert-after",after);}
    }

    [AvaloniaTheory]
    [InlineData(ObscureMode.Blur)]
    [InlineData(ObscureMode.Mosaic)]
    public void Overlap_ErasingTopRevealsLower_NotRaw_BottomHoleNeverRepaintedBySolidProtection(ObscureMode upper)
    {
        using var s=new Scene();using var raw=s.Render();
        s.Original.AddObscuredArea(new Rect(24,30,135,150),8,ObscureMode.Solid,"solid");
        s.Commit();using var lower=s.Render();
        s.Original.AddObscuredArea(new Rect(105,50,160,130),9,upper,"top");s.Commit();
        using var before=s.Render();
        Point shared=new(140,105),topOnly=new(204,105),leftOnly=new(64,105);
        Assert.Equal(SKColors.Black,At(before,shared));
        Assert.Equal(1,s.Canvas.EraseObscureStroke(s.Original,1,[shared,topOnly],20));
        using var topErased=s.Render();
        Assert.Equal(At(lower,shared),At(topErased,shared));
        Assert.Equal(At(raw,topOnly),At(topErased,topOnly));
        // Both prior solid and later redaction have a hole at the common point.
        // Final re-protection of Solid must use its *clipped* geometry.
        Assert.Equal(1,s.Canvas.EraseObscureStroke(s.Original,0,[leftOnly,shared],16));
        using var bothErased=s.Render();
        Assert.Equal(At(raw,leftOnly),At(bothErased,leftOnly));
        Assert.Equal(At(raw,shared),At(bothErased,shared));
        Assert.Equal(SKColors.Black,At(bothErased,new Point(140,70)));
        Assert.Single(s.Original.ObscuredShapes[0].EraseStrokes);
        Assert.Single(s.Original.ObscuredShapes[1].EraseStrokes);
    }

    [AvaloniaFact]
    public void OperationScopeAndAllModeRespectHiddenLockedMasksAndDoNotCutBitmaps()
    {
        using var s=new Scene();
        var insertion=s.Make("insert.png",new Rect(90,40,130,130));
        var absent=s.Make("hidden.png",new Rect(80,30,150,150));absent.Hidden=true;
        s.Canvas.GraphicsList.Add(insertion);s.Canvas.GraphicsList.Add(absent);
        foreach(var img in new[]{s.Original,insertion,absent})
        {
            img.AddObscuredArea(new Rect(100,50,100,100),7,ObscureMode.Mosaic,"same");
            img.AddObscuredArea(new Rect(120,70,60,60),7,ObscureMode.Solid,"locked");
            img.ObscuredShapes=[img.ObscuredShapes[0],img.ObscuredShapes[1] with { Locked=true }];
        }
        s.Commit();
        var affected=new Point(110,60);
        Assert.Equal(1,s.Canvas.EraseObscureStroke(insertion,0,[affected],8));
        Assert.Null(s.Original.ObscuredShapes[0].EraseStrokes);
        Assert.Equal(2,s.Canvas.EraseObscureStroke(insertion,0,[new Point(115,86)],8,sameOperation:true));
        Assert.Equal(2,s.Canvas.EraseAllObscureStrokes([new Point(150,90)],12));
        foreach(var img in new[]{s.Original,insertion,absent})
        { Assert.Null(img.EraseStrokes);Assert.Null(img.ObscuredShapes[1].EraseStrokes); }
        Assert.Null(absent.ObscuredShapes[0].EraseStrokes);
        Assert.Equal(0,s.Canvas.EraseObscureStroke(s.Original,1,[new Point(150,90)],8));
    }

    [AvaloniaFact]
    public void CropFlipRotateAndIndependentEffectMoveResizeRotateKeepHoleOnItsMask()
    {
        using var s=new Scene();
        var img=s.Make("insert.png",new Rect(70,20,180,180));
        img.Crop=new PixelRect(15,20,145,130);img.FlipX=-1;img.Angle=17;
        s.Canvas.GraphicsList.Add(img);s.Commit();
        using var raw=s.Render();
        var shapeRect=new Rect(113,64,85,80);
        img.AddObscuredArea(shapeRect,8,ObscureMode.Solid,"moving-effect");
        s.Commit();
        Point p=shapeRect.Center;
        Assert.Equal(1,s.Canvas.EraseObscureStroke(img,0,[p],20,true));
        using var first=s.Render();Assert.Equal(At(raw,p),At(first,p));
        var handle=new GraphicObscureHandle(s.Canvas,img,0);
        handle.Move(14,8);
        var moved=p+new Vector(14,8);
        var shifted=img.ObscuredShapes[0].EraseStrokes[0];
        Assert.Equal(moved.X,img.ObscureToCanvas(shifted.Origin).X,6); Assert.Equal(moved.Y,img.ObscureToCanvas(shifted.Origin).Y,6);
        using var next=s.Render();Assert.Equal(At(raw,moved),At(next,moved));
        handle.Activate(s.Canvas);
        var dpi=new DpiScale(1,1);
        var right=handle.ApplyRotation(handle.GetHandle(4,dpi));
        var resize=handle.BeginTransform(4,right,dpi);
        Assert.NotNull(resize);
        handle.MoveTransformTo(right+new Vector(20,0),resize,KeyModifiers.None);
        var transformed=img.ObscuredShapes[0].EraseStrokes[0];
        Assert.NotEqual(shifted.AxisX-transformed.Origin, shifted.AxisX-shifted.Origin);
        // Returning to the original tracker restores the exact source mask, not a drifted approximation.
        handle.MoveTransformTo(right,resize,KeyModifiers.None);
        Assert.Equal(shifted,img.ObscuredShapes[0].EraseStrokes[0]);
        var knob=handle.ApplyRotation(handle.GetHandle(9,dpi));
        var drag=handle.BeginTransform(9,knob,dpi);
        Assert.NotNull(drag);
        var v=knob-handle.CenterOfRotation;
        handle.MoveTransformTo(handle.CenterOfRotation+new Vector(-v.Y,v.X),drag,KeyModifiers.None);
        var rotated=img.ObscuredShapes[0].EraseStrokes[0];
        Assert.NotEqual(shifted.AxisX-shifted.Origin,rotated.AxisX-rotated.Origin);
        var holeCanvas=img.ObscureToCanvas(rotated.Origin);
        using var rotatedView=s.Render();
        Assert.Equal(At(raw,holeCanvas),At(rotatedView,holeCanvas));
        Assert.DoesNotContain(0,img.ObscuresAt(holeCanvas));
        s.Commit();
        var document=UndoManager.SerializeDocument(s.Canvas);
        var saved=new DrawingCanvas();saved.RestoreState(document);
        using var reopened=Render(saved.GraphicsList.GraphicsSnapshot());Equal(rotatedView,reopened);
    }
    [AvaloniaFact]
    public void OnePixelSquareAndContinuousSweepOnConcavePolygon_NoEffectOutsideContour()
    {
        using var s=new Scene();using var raw=s.Render();
        Assert.True(RegionShape.TryPolygon([new Point(30,40),new Point(240,40),new Point(240,95),
            new Point(105,95),new Point(105,190),new Point(30,190)],out var shape));
        s.Original.AddObscuredArea(shape,9,ObscureMode.Solid,"concave");s.Commit();
        using var before=s.Render();
        Assert.Equal(0,s.Canvas.EraseObscureStroke(s.Original,0,[new Point(200,145)],10,true)); // notch
        Assert.Equal(1,s.Canvas.EraseObscureStroke(s.Original,0,[new Point(68,72)],1,true));
        using var dot=s.Render();
        Assert.Equal(raw.GetPixel(68,72),dot.GetPixel(68,72));
        for(int y=0;y<before.Height;y++)for(int x=0;x<before.Width;x++)
            if(x!=68 || y!=72) Assert.Equal(before.GetPixel(x,y),dot.GetPixel(x,y));
        Assert.Equal(1,s.Canvas.EraseObscureStroke(s.Original,0,[new Point(60,125),new Point(90,160)],9,true));
        using var sweep=s.Render();
        foreach(var point in new[]{new Point(60,125),new Point(75,142),new Point(90,160)})
            Assert.Equal(At(raw,point),At(sweep,point));
        Assert.Equal(before.GetPixel(125,155),sweep.GetPixel(125,155));
        Assert.True(GraphicImage.HasPolygon(s.Original.ObscuredShapes[0]));
        var handle=new GraphicObscureHandle(s.Canvas,s.Original,0);
        handle.Move(8,10);
        using var moved=s.Render();
        Assert.Equal(raw.GetPixel(76,82),moved.GetPixel(76,82));
        Assert.Equal(SKColors.Black,moved.GetPixel(68,72));
    }

    [AvaloniaFact]
    public void ExpandingCropDoesNotExposeAHoleInFormerlyHiddenPixels()
    {
        using var s=new Scene();
        var img=s.Original;
        img.AddObscuredArea(new Rect(15,35,275,130),5,ObscureMode.Solid,"crop");
        s.Commit();
        // Crop hides the left 100 source pixels; keep the displayed crop at its original
        // position and ratio, so world coordinates still directly map to source pixels.
        img.Crop=new PixelRect(100,0,220,220);img.Left=100;img.Right=320;img.Normalize();
        s.Commit();
        Assert.Equal(1,s.Canvas.EraseObscureStroke(img,0,[new Point(65,100),new Point(150,100)],16));
        img.Crop=default;img.Left=0;img.Right=320;img.Normalize();
        using var expanded=s.Render();
        Assert.Equal(SKColors.Black,expanded.GetPixel(70,100)); // was outside the crop
        Assert.NotEqual(SKColors.Black,expanded.GetPixel(130,100)); // was visible and erased
        var doc=UndoManager.SerializeDocument(s.Canvas);var restored=new DrawingCanvas();restored.RestoreState(doc);
        using var reopened=Render(restored.GraphicsList.GraphicsSnapshot());Equal(expanded,reopened);
    }

}
