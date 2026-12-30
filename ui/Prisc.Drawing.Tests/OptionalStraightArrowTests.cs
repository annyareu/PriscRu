using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Geometry2D;
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public sealed class OptionalStraightArrowTests
{
    static OptionalStraightArrowTests() => SettingsRoot.Current ??= new SettingsRoot();
    private static readonly DpiScale Dpi = new(1,1);
    private static GraphicArrow Arrow(Point a,Point b,double width=6,double size=100,
        ArrowHeadStyle style=ArrowHeadStyle.StraightFilled) => new(Colors.Black,width,a,b)
        { HeadStyle=style,HeadSizePercent=size,DropShadowEffect=false };

    private static DrawingCanvas Canvas(params GraphicBase[] objects)
    {
        var c=new DrawingCanvas(); c.Tool=ToolType.Pointer;
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.White,new Rect(0,0,320,240)) {Locked=true,DropShadowEffect=false});
        foreach(var g in objects) c.GraphicsList.Add(g);
        c.AddCommandToHistory(false);
        return c;
    }
    private static byte[] Frame(DrawingCanvas c)
    {
        using var bitmap=c.GraphicsList.DrawGraphicsToBitmap(null);
        using var stream=new MemoryStream(); bitmap.Save(stream,PngBitmapEncoderOptions.Default); return stream.ToArray();
    }
    private static SKBitmap Render(params GraphicBase[] g) => SKBitmap.Decode(Frame(Canvas(g)));
    private static bool Ink(SKBitmap b,int x,int y) => b.GetPixel(x,y).Red<128;
    private static int CrossWidth(SKBitmap b,Point at,Vector normal,int max=30)
    {
        int result=0;
        for(int i=-max;i<=max;i++) if(Ink(b,(int)Math.Round(at.X+normal.X*i),(int)Math.Round(at.Y+normal.Y*i))) result++;
        return result;
    }

    [AvaloniaTheory]
    [InlineData(60,120,260,120)] [InlineData(260,120,60,120)]
    [InlineData(160,30,160,210)] [InlineData(160,210,160,30)]
    public void ActualSolidRender_HasConstantNominalWidthAndFilledHeadInFourDirections(int x1,int y1,int x2,int y2)
    {
        Point a=new(x1,y1), b=new(x2,y2);
        var v=new Vector(b.X-a.X,b.Y-a.Y); double distance=v.Length; var unit=v/distance; var normal=new Vector(-unit.Y,unit.X);
        var arrow=Arrow(a,b,6);
        using var pic=Render(arrow);
        int w1=CrossWidth(pic,a+v*.2,normal),w2=CrossWidth(pic,a+v*.4,normal),w3=CrossWidth(pic,a+v*.6,normal);
        Assert.InRange(w1,5,7); Assert.Equal(w1,w2);Assert.Equal(w1,w3);
        Assert.True(CrossWidth(pic,b-unit*24,normal)>w1*2); // filled head spans across its interior
        var center=b-unit*12;
        Assert.True(Ink(pic,(int)center.X,(int)center.Y));
        // Both wings are genuine selectable ink, not just decoration beyond the inherited line corridor.
        Assert.True(arrow.Contains(b-unit*24+normal*10));
        Assert.False(Ink(pic,(int)(b.X+unit.X*3),(int)(b.Y+unit.Y*3)));
        Assert.Equal(3,arrow.HandleCount);
    }

    [AvaloniaFact]
    public void HeadSizeChangesHeadButNotLongShaft_AndPreservesLegacyDefaults()
    {
        Point a=new(48,120), b=new(270,120);
        var arrow=Arrow(a,b,6,50);
        using var small=Render(arrow);
        arrow.HeadSizePercent=100;
        using var middle=Render(arrow);
        arrow.HeadSizePercent=200;
        using var big=Render(arrow);
        foreach(var pic in new[]{small,middle,big}) Assert.Equal(CrossWidth(middle,new Point(95,120),new Vector(0,1)),CrossWidth(pic,new Point(95,120),new Vector(0,1)));
        Assert.True(CrossWidth(big,new Point(235,120),new Vector(0,1))>CrossWidth(small,new Point(235,120),new Vector(0,1)));
        Assert.True(big.GetPixel(248,128).Red<128); // filled wing beyond the shaft
        Assert.False(Ink(small,248,128));
        foreach(var style in new[]{ArrowHeadStyle.Tapered,ArrowHeadStyle.Open,ArrowHeadStyle.DoubleEnded})
        {
            var g=Arrow(a,b,5,100,style); using var old=Render(g);
            g.HeadSizePercent=150; using var changed=Render(g);
            Assert.False(old.GetPixelSpan().SequenceEqual(changed.GetPixelSpan()));
            g.HeadSizePercent=100;using var restored=Render(g);
            Assert.True(old.GetPixelSpan().SequenceEqual(restored.GetPixelSpan()));
        }
        arrow.HeadSizePercent=double.NaN;Assert.Equal(100,arrow.HeadSizePercent);
        arrow.HeadSizePercent=999;Assert.Equal(200,arrow.HeadSizePercent);
        arrow.HeadSizePercent=-5;Assert.Equal(50,arrow.HeadSizePercent);
    }

    [AvaloniaTheory] [InlineData(1,64)] [InlineData(8,30)] [InlineData(22,18)]
    public void VeryShortThickArrow_ActualInkStaysFiniteAndWithinTip(int length,int width)
    {
        var arrow=Arrow(new Point(130,100),new Point(130+length,100),width,200);
        using var pic=Render(arrow);
        Assert.True(double.IsFinite(arrow.Bounds.Width) && double.IsFinite(arrow.Bounds.Height));
        var geom=ArrowGeometry.BuildStraightFilled(new Vec2(0,0),new Vec2(length,0),null,width,false,2);
        double tailCap=geom.SpineStrokeWidth/2; // The round cap extends backwards, as ordinary lines do.
        Assert.InRange(arrow.Bounds.Left,130-tailCap-.01,130+.01);
        Assert.InRange(arrow.Bounds.Right,130+length-.01,130+length+.01);
        Assert.InRange(arrow.Bounds.Height,0,length+2);
        for(int y=0;y<pic.Height;y++) for(int x=0;x<pic.Width;x++)
            if(Ink(pic,x,y)) { Assert.InRange(x,129-(int)Math.Ceiling(tailCap),130+length); Assert.InRange(y,100-length,100+length); }
        Assert.InRange(geom.SpineStrokeWidth,0,width);
        Assert.Equal(length,geom.Tip.X);
    }

    [AvaloniaFact]
    public void StrokeDashAndCurveRemainReal_AndHeadCanBeSelected()
    {
        var g=Arrow(new Point(35,120),new Point(285,120),5,125);
        g.DashStyle=LineDashStyle.Dashed;
        using(var b=Render(g))
        {
            int dark=0,light=0;
            for(int x=55;x<175;x++) {if(Ink(b,x,120))dark++;else light++;}
            Assert.True(dark>5&&light>5,$"dash dark={dark} light={light}");
            Assert.True(Ink(b,270,120));
        }
        g.DashStyle=LineDashStyle.Solid;g.CurveOffset=45;
        using(var b=Render(g)) Assert.True(Ink(b,160,165));
        Assert.True(g.Contains(new Point(160,165)));
        Assert.False(g.Contains(new Point(160,120)));
        Assert.Equal(new Point(160,165),g.GetHandle(3,Dpi));
        var before=g.Bounds;
        g.HeadSizePercent=180;
        Assert.NotEqual(before,g.Bounds);
        g.Move(4,-8); Assert.Equal(new Point(164,157),g.GetHandle(3,Dpi));
        using(var b=Render(g)) Assert.True(Ink(b,164,157));
    }

    [AvaloniaFact]
    public void SerializationAndSelectionStyle_UndoRedoAndSettingsStaySeparate()
    {
        Assert.Equal(0,(int)ArrowHeadStyle.Tapered);Assert.Equal(1,(int)ArrowHeadStyle.Open);Assert.Equal(2,(int)ArrowHeadStyle.DoubleEnded);Assert.Equal(3,(int)ArrowHeadStyle.StraightFilled);
        var old=Assert.IsType<GraphicArrow>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(Encoding.UTF8.GetBytes("[{\"$type\":\"GraphicArrow\",\"lineStart\":\"0,0\",\"lineEnd\":\"50,25\"}]"))));
        Assert.Equal(ArrowHeadStyle.Tapered,old.HeadStyle);Assert.Equal(100,old.HeadSizePercent);
        Assert.DoesNotContain("headSizePercent", Encoding.UTF8.GetString(GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{old})));
        var a=Arrow(new Point(20,40),new Point(260,40),5,65);
        var b=Arrow(new Point(20,110),new Point(260,110),9,100,ArrowHeadStyle.Open);
        var line=new GraphicLine(Colors.Red,3,new Point(20,180),new Point(260,180));
        var copy=Assert.IsType<GraphicArrow>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{a}))));
        Assert.Equal(a.HeadStyle,copy.HeadStyle);Assert.Equal(a.HeadSizePercent,copy.HeadSizePercent);
        Assert.Equal(a.LineWidth,copy.LineWidth);
        var c=Canvas(a,b,line);var original=Frame(c);
        a.IsSelected=true;c.ResyncToolSettings();
        c.ObjectArrowHeadSizePercent=175;
        Assert.Equal(175,a.HeadSizePercent);Assert.Equal(100,b.HeadSizePercent);Assert.Equal(5,a.LineWidth);
        var after=Frame(c);Assert.False(original.SequenceEqual(after));
        c.Undo();Assert.True(original.SequenceEqual(Frame(c)));c.Redo();Assert.True(after.SequenceEqual(Frame(c)));
        // Explicit style-copy is still one separate history operation, same-type only.
        a=Assert.IsType<GraphicArrow>(c.GraphicsList[1]);b=Assert.IsType<GraphicArrow>(c.GraphicsList[2]);
        c.UnselectAll();a.IsSelected=true;c.ResyncToolSettings();
        var defaults=new SavedToolSettings();Assert.True(c.CopyStyleToSettings(defaults));Assert.Equal(175,defaults.ArrowHeadSizePercent);
        Assert.Equal(175,defaults.Clone().ArrowHeadSizePercent);defaults.ResetToDefault(ToolType.Arrow);Assert.Equal(100,defaults.ArrowHeadSizePercent);
        Assert.Equal(1,c.CopyStyleToSimilar());Assert.Equal(175,b.HeadSizePercent);Assert.Equal(ArrowHeadStyle.StraightFilled,b.HeadStyle);
        Assert.Equal(3,line.LineWidth);Assert.Equal(Colors.Red,line.ObjectColor);
        c.Undo();Assert.Equal(100,Assert.IsType<GraphicArrow>(c.GraphicsList[2]).HeadSizePercent);
    }

    [AvaloniaFact]
    public void OverlaySelectionSizePreservesUnselectedOtherTypesAndNewArrowDefault()
    {
        var a=Arrow(new Point(20,40),new Point(260,40),5,65);
        var b=Arrow(new Point(20,110),new Point(260,110),9,100,ArrowHeadStyle.Open);
        var line=new GraphicLine(Colors.Red,3,new Point(20,180),new Point(260,180));
        var c=Canvas(a,b,line);c.IsOverlayMode=true;c.NewArrowHeadSizePercent=90;
        c.SetPanelSelection(a,false); c.SetPanelSelection(line,true);
        var original=Frame(c);int appended=0;c.HistoryAppended+=(_,_)=>appended++;
        Assert.Equal(1,c.ApplyOverlaySelectionArrowHeadSize(180));
        Assert.Equal(1,appended);Assert.Equal(180,a.HeadSizePercent);Assert.Equal(100,b.HeadSizePercent);
        Assert.Equal(90,c.NewArrowHeadSizePercent);Assert.Equal(3,line.LineWidth);Assert.Equal(2,c.SelectedCount);
        var changed=Frame(c);Assert.False(original.SequenceEqual(changed));
        c.Undo();Assert.True(original.SequenceEqual(Frame(c)));c.Redo();Assert.True(changed.SequenceEqual(Frame(c)));
    }

    [AvaloniaTheory] [InlineData(LineDashStyle.Solid)] [InlineData(LineDashStyle.Dashed)] [InlineData(LineDashStyle.Dotted)]
    public void TransparentArrow_DoesNotDarkenAtHeadJoin(LineDashStyle style)
    {
        var g=Arrow(new Point(40,120),new Point(280,120),6,100);
        g.ObjectColor=Color.FromArgb(128,0,0,0);g.DashStyle=style;
        using var pic=Render(g);
        var shades=Enumerable.Range(55,210).Select(x=>pic.GetPixel(x,120).Red).ToArray();
        if(style==LineDashStyle.Solid) Assert.All(shades,shade=>Assert.InRange(shade,(byte)125,(byte)129));
        else { Assert.All(shades,shade=>Assert.InRange(shade,(byte)125,(byte)255));Assert.Contains(shades,shade=>shade==255); }
    }

    [AvaloniaFact]
    public void SaveActualComparisonIfRequested()
    {
        string dir=Environment.GetEnvironmentVariable("PRISC_ARROW_PROOF");
        if(string.IsNullOrEmpty(dir)) return;
        // Four existing/candidate render styles, same length, color and nominal width. A second
        // image compares the head size independently, and thicker/shorter samples.
        var baseline=Canvas(Arrow(new Point(45,28),new Point(275,28),6,100,ArrowHeadStyle.Tapered),
            Arrow(new Point(45,85),new Point(275,85),6,100,ArrowHeadStyle.Open),
            Arrow(new Point(45,145),new Point(275,145),6,100,ArrowHeadStyle.DoubleEnded),
            Arrow(new Point(45,205),new Point(275,205),6,100));
        File.WriteAllBytes(Path.Combine(dir,"arrow-four-styles.png"),Frame(baseline));
        var sizes=Canvas(Arrow(new Point(40,28),new Point(275,28),5,50),Arrow(new Point(40,85),new Point(275,85),5,100),
            Arrow(new Point(40,145),new Point(275,145),5,200),Arrow(new Point(62,205),new Point(120,205),22,100),
            Arrow(new Point(190,205),new Point(210,205),28,200));
        File.WriteAllBytes(Path.Combine(dir,"arrow-head-sizes.png"),Frame(sizes));
    }
}
