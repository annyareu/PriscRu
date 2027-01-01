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
using SkiaSharp;
using Xunit;

namespace Prisc.Drawing.Tests;

public class EllipseArcTests
{
    static EllipseArcTests() => SettingsRoot.Current ??= new SettingsRoot();

    private static byte[] Frame(GraphicEllipse g)
    {
        var c = new DrawingCanvas();
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.White,new Rect(0,0,180,160)) { DropShadowEffect=false });
        c.GraphicsList.Add(g);
        using var bitmap = c.GraphicsList.DrawGraphicsToBitmap(null);
        using var mem = new MemoryStream(); bitmap.Save(mem,PngBitmapEncoderOptions.Default); return mem.ToArray();
    }

    [AvaloniaTheory]
    [InlineData(EllipseForm.Full)]
    [InlineData(EllipseForm.HalfArc)]
    [InlineData(EllipseForm.QuarterArc)]
    public void OpenCurveHasNoChord_RotationAndSerializationPreserveTheContour(EllipseForm form)
    {
        var g = new GraphicEllipse(Colors.Black,6,new Rect(30,30,120,100)) {Form=form, DropShadowEffect=false};
        var bytes = Frame(g);
        var dir = Environment.GetEnvironmentVariable("PRISC_GEOMETRY_PROOF");
        if(!String.IsNullOrEmpty(dir)) File.WriteAllBytes(Path.Combine(dir,$"ellipse-{form}.png"),bytes);
        using var bmp = SKBitmap.Decode(bytes);
        bool Ink(int x,int y) => bmp.GetPixel(x,y).Red < 100;
        // Upper right quadrant, top, upper left quadrant, lower half, centre, hypothetical chord.
        Assert.True(Ink(130,46));
        Assert.False(Ink(90,80));
        Assert.False(Ink(119,56));
        Assert.Equal(form != EllipseForm.QuarterArc,Ink(50,46));
        Assert.Equal(form == EllipseForm.Full,Ink(90,127));
        Assert.Equal(form == EllipseForm.Full,g.Contains(new Point(90,80)));
        if(form!=EllipseForm.Full) Assert.True(g.Contains(new Point(130,46)));
        var json=GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{g});
        Assert.Equal(form!=EllipseForm.Full,Encoding.UTF8.GetString(json).Contains("\"form\""));
        var copy=Assert.IsType<GraphicEllipse>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(json)));
        Assert.Equal(form,copy.Form);
        Assert.Equal(bytes,Frame(copy));
        copy.Angle=180;
        using var turned=SKBitmap.Decode(Frame(copy));
        Assert.True(turned.GetPixel(49,113).Red<100);
        Assert.Equal(form==EllipseForm.Full,turned.GetPixel(130,46).Red<100);
    }

    [AvaloniaFact]
    public void SwitchingFormInvalidatesTheHitGeometry_WithoutChangingOtherEllipses()
    {
        var g=new GraphicEllipse(Colors.Black,6,new Rect(30,30,120,100));
        Assert.True(g.Contains(new Point(90,80)));
        g.Form=EllipseForm.QuarterArc; Assert.False(g.Contains(new Point(90,80)));
        g.Form=EllipseForm.HalfArc; Assert.True(g.Contains(new Point(50,46)));
        g.Move(10,20); Assert.True(g.Contains(new Point(60,66)));
        g.Form=EllipseForm.Full; Assert.True(g.Contains(new Point(100,100)));
        var s=new SavedToolSettings{EllipseShape=EllipseForm.QuarterArc};
        Assert.Equal(s.EllipseShape,s.Clone().EllipseShape);
        s.ResetToDefault(ToolType.Ellipse);Assert.Equal(EllipseForm.Full,s.EllipseShape);
    }
}
