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

public class NumericAnnotationShadowTests
{
    static NumericAnnotationShadowTests() => SettingsRoot.Current??=new SettingsRoot();
    static byte[] Frame(GraphicBase g)
    {
        var c=new DrawingCanvas();
        c.GraphicsList.Add(new GraphicFilledRectangle(Colors.White,new Rect(0,0,250,180)){DropShadowEffect=false});
        c.GraphicsList.Add(g);
        using var b=c.GraphicsList.DrawGraphicsToBitmap(null);
        using var m=new MemoryStream(); b.Save(m,PngBitmapEncoderOptions.Default); return m.ToArray();
    }

    [AvaloniaFact]
    public void LegacyEnabledIsExactlyTen_ZeroRemovesHalo_ChangedRadiusSurvivesClipboard()
    {
        var g=new GraphicRectangle(Colors.Blue,9,new Rect(70,50,100,80));
        var legacy=Frame(g);
        Assert.Equal(10,g.ShadowRadius);
        var raw=GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{g});
        Assert.DoesNotContain("shadowBlurRadius",Encoding.UTF8.GetString(raw));
        var copy=Assert.IsType<GraphicRectangle>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(raw)));
        Assert.Equal(legacy,Frame(copy));
        foreach(double radius in new[]{0d,1d,10d,32d})
        {
            copy.ShadowRadius=radius;
            Assert.Equal(radius,copy.ShadowRadius);
            var shot=Frame(copy);
            var dir=Environment.GetEnvironmentVariable("PRISC_GEOMETRY_PROOF");
            if(!String.IsNullOrEmpty(dir)) File.WriteAllBytes(Path.Combine(dir,$"shadow-{radius:0}.png"),shot);
            Assert.Equal(radius==10,legacy.SequenceEqual(shot));
            using var b=SKBitmap.Decode(shot);
            if(radius==0) Assert.Equal((byte)255,b.GetPixel(171,90).Red);
            if(radius==10) Assert.True(b.GetPixel(171,90).Red<254);
            raw=GraphicsSerializer.SerializeToUtf8Bytes(new GraphicBase[]{copy});
            var clone=Assert.IsType<GraphicRectangle>(Assert.Single(GraphicsSerializer.DeserializeFromUtf8Bytes(raw)));
            Assert.Equal(radius,clone.ShadowRadius); Assert.Equal(shot,Frame(clone));
        }
    }

    [Fact]
    public void SettingsCloneResetAndLegacyFlag_AcceptWholeValues_NotPresets()
    {
        var s=new SavedToolSettings();
        Assert.Equal(10,s.ShadowRadius);
        s.DropShadowEffect=false; Assert.Equal(0,s.ShadowRadius);
        s.ShadowRadius=17;Assert.True(s.DropShadowEffect);Assert.Equal(17,s.Clone().ShadowRadius);
        s.ShadowRadius=Double.NaN;Assert.Equal(17,s.ShadowRadius);
        s.ShadowRadius=Double.MaxValue;Assert.Equal(AnnotationShadow.MaxRadius,s.ShadowRadius);
        s.ShadowRadius=-4; Assert.Equal(0,s.ShadowRadius);Assert.False(s.DropShadowEffect);
        s.ResetToDefault(ToolType.Rectangle);Assert.True(s.DropShadowEffect);Assert.Equal(10,s.ShadowRadius);
    }
}
