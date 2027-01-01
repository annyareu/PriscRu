using System;
using System.IO;
using System.Linq;
using SkiaSharp;
using Xunit;
namespace Prisc.Drawing.Tests;

public class RasterCardStyleTests
{
    static readonly SKColor Page=new(4,4,4),Blue=new(30,145,240),Gray=new(42,42,42);
    static readonly SKRectI Sel=new(143,40,424,195);
    static readonly SKPointI Ref=new(200,255);
    static SKBitmap Synthetic(){
        var b=new SKBitmap(480,345,SKColorType.Bgra8888,SKAlphaType.Opaque);using var c=new SKCanvas(b);c.Clear(Page);
        using var paint=new SKPaint{IsAntialias=true};foreach(var (x,y,w,h,bg) in new[]{(160,55,250,70,Blue),(227,136,183,48,Blue),(65,205,290,70,Gray)}){
            paint.Color=bg;c.DrawRoundRect(new SKRect(x,y,x+w,y+h),12,12,paint);paint.Color=SKColors.White;
            // Many disjoint, antialiased letter-like strokes with counters; no font dependencies.
            for(int row=0;row<2;row++)for(int j=0;j<12;j++){float left=x+15+j*10,top=y+10+row*11; c.DrawRoundRect(new SKRect(left,top,left+6,top+8),2,2,paint);}
        }return b;
    }
    [Fact]
    public void SeparateCardsRecolourWithoutMoving(){
        using var orig=Synthetic();var bytes=orig.Bytes;using var got=RasterCardStyle.Apply(orig,Sel,Ref);
        Assert.NotNull(got);
        Assert.Equal(Gray,got.GetPixel(165,95));Assert.Equal(Gray,got.GetPixel(232,155));
        Assert.Equal(Page,got.GetPixel(70,95));Assert.Equal(Gray,got.GetPixel(398,164));
        Assert.Equal(bytes,orig.Bytes);
        for(int y=0;y<orig.Height;y++)for(int x=0;x<orig.Width;x++)
            if(!Sel.Contains(x,y)) Assert.Equal(orig.GetPixel(x,y),got.GetPixel(x,y));
    }
    [Fact] public void ExcludesUnrelatedContentInOldJpegEdge(){using var b=Synthetic();b.SetPixel(330,50,SKColors.Orange);using var result=RasterCardStyle.Apply(b,Sel,Ref,8);Assert.Null(result);}
    [Fact] public void RejectsClippedCardAndPageAsReference(){using var b=Synthetic();using var a=RasterCardStyle.Apply(b,new(192,40,424,195),Ref);using var d=RasterCardStyle.Apply(b,Sel,new(20,25));Assert.Null(a);Assert.Null(d);}
    [Fact] public void TextOnlyKeepsCardBodyAndPlacement(){using var b=Synthetic();using var a=RasterCardStyle.Text(b,Sel,SKColors.Green);Assert.NotNull(a);Assert.Equal(Blue,a.GetPixel(164,90));Assert.Equal(SKColors.Green,a.GetPixel(178,69));Assert.Equal(SKColors.White,b.GetPixel(178,69));Assert.Equal(b.GetPixel(69,240),a.GetPixel(69,240));}
    [Fact] public void HoverFindsReferenceIncludingWhenPointingOverLetter(){using var b=Synthetic();foreach(var pt in new[]{Ref,new SKPointI(83,219)}){Assert.True(RasterCardStyle.TryReference(b,pt,out var r));Assert.Equal(new SKRectI(65,205,355,275),r);}}
    [Fact] public void ColourAntialiasMatchesMeasuredNeighbourMoreCloselyThanGrayEdges(){
        using var img=Synthetic();static SKColor Pixel(SKColor bg,int x,int y){
            byte Channel(byte matte,double phase){
                double k=(x%10)+phase+(.1*(y%3));double a=Math.Clamp(Math.Min(k-1.52,6.71-k),0,1)*.92;
                return (byte)Math.Round(matte+a*(255-matte));}
            return new SKColor(Channel(bg.Red,-1d/3),Channel(bg.Green,0),Channel(bg.Blue,1d/3));}
        foreach(var (x,y,w,h,body) in new[]{(160,55,250,70,Blue),(227,136,183,48,Blue),(65,205,290,70,Gray)})
            for(int j=8;j<h-8;j++)for(int i=14;i<w-14;i++)img.SetPixel(x+i,y+j,Pixel(body,i,j));
        using var result=RasterCardStyle.Apply(img,Sel,Ref);Assert.NotNull(result);
        long colorError=0,neutralError=0;static double L(SKColor q)=>.299*q.Red+.587*q.Green+.114*q.Blue;
        for(int j=12;j<59;j++)for(int i=17;i<230;i++){
            var orig=img.GetPixel(160+i,55+j);var correct=Pixel(Gray,i,j);var got=result.GetPixel(160+i,55+j);
            int neutral=(int)Math.Round(Gray.Red+(255-Gray.Red)*Math.Clamp((L(orig)-L(Blue))/(255-L(Blue)),0,1));
            colorError+=Math.Abs(correct.Red-got.Red)+Math.Abs(correct.Green-got.Green)+Math.Abs(correct.Blue-got.Blue);
            neutralError+=Math.Abs(correct.Red-neutral)+Math.Abs(correct.Green-neutral)+Math.Abs(correct.Blue-neutral);}
        Assert.True(colorError < .65*neutralError,$"channel error: {colorError}, neutral baseline: {neutralError}");
    }
}
