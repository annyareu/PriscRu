// Optional adaptive path for near-white/near-black fine marks over a non-uniform opaque surface.
using System;
using Avalonia;
using SkiaSharp;

namespace Prisc.Drawing;

internal static partial class RasterColorReplace
{
    // At most a small caption-sized raster, including a context fringe; independent of display DPI.
    // Open/close approximates the local exterior under a narrow bright/dark mark. Flat matte
    // remains preferable wherever available. Original pixels never change.
    private static DetectedEdit TryFineInk(SKBitmap src,Point origin,RegionShape shape,SKColor target,InkChoices fallback)
    {
        DetectedEdit Decline()=>new(fallback,null);
        var b=shape.Bounds.Intersect(new Rect(origin,new Size(src.Width,src.Height)));
        if(b.Width<=0 || b.Height<=0 || !double.IsFinite(b.Width+b.Height)) return Decline();
        int l=(int)Math.Clamp(Math.Floor(b.Left-origin.X)-8,0,src.Width), t=(int)Math.Clamp(Math.Floor(b.Top-origin.Y)-8,0,src.Height);
        int right=(int)Math.Clamp(Math.Ceiling(b.Right-origin.X)+8,0,src.Width),bottom=(int)Math.Clamp(Math.Ceiling(b.Bottom-origin.Y)+8,0,src.Height);
        int w=right-l,h=bottom-t;if(w<1||h<1||(long)w*h>256*1024)return Decline();
        int n=w*h;var area=new byte[n];int inside=0;
        foreach(var(y,x,end) in RegionCapture.PolygonRows(shape,new Rect(origin.X+l,origin.Y+t,w,h)))
            { Array.Fill(area,(byte)1,y*w+x,end-x); inside+=end-x; }
        if(inside<12)return Decline();

        using var pix=src.PeekPixels();var input=new Raster(pix,src);
        byte[] rgb=new byte[3*n];
        for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++)
        {
            var c=input.Read(l+x,t+y); if(c.Alpha!=255)return Decline();
            rgb[3*i]=c.Red;rgb[3*i+1]=c.Green;rgb[3*i+2]=c.Blue;
        }
        // Look for nearly neutral, extremely light/dark ink *inside* the enclosed region
        // and away from its rim. Requiring corroborating high-contrast cores rules out a
        // simple gradient, noise, and the large dark background as an alleged dark foreground.
        byte[] open=Morph(Morph(rgb,w,h,true),w,h,false);
        byte[] close=Morph(Morph(rgb,w,h,false),w,h,true);
        int bright=0,dark=0,bi=-1,di=-1,rimBright=0,rimDark=0,rimCount=0,allBright=0,allDark=0;
        for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++)
        {
            if(area[i]==0) continue;
            bool rim=x==0||x+1==w||y==0||y+1==h||area[i-1]==0||area[i+1]==0||area[i-w]==0||area[i+w]==0;
            int k=3*i;
            int low=Math.Min(rgb[k],Math.Min(rgb[k+1],rgb[k+2])), high=Math.Max(rgb[k],Math.Max(rgb[k+1],rgb[k+2]));
            if(low>=230)allBright++; if(high<=25)allDark++;
            if(rim) {rimCount++; if(low>=230)rimBright++; if(high<=25)rimDark++;}
            int positive=0,negative=0;
            for(int c=0;c<3;c++){positive=Math.Max(positive,rgb[k+c]-open[k+c]);negative=Math.Max(negative,close[k+c]-rgb[k+c]);}
            if(low>=230 && high-low<=18 && positive>=64){bright++;if(bi<0||low>Math.Min(rgb[3*bi],Math.Min(rgb[3*bi+1],rgb[3*bi+2])))bi=i;}
            if(high<=25 && high-low<=18 && negative>=64){dark++;if(di<0||high<Math.Max(rgb[3*di],Math.Max(rgb[3*di+1],rgb[3*di+2])))di=i;}
        }
        if(rimBright*50>rimCount || allBright*2>inside)bright=0;
        if(rimDark*50>rimCount || allDark*2>inside)dark=0;
        if(Math.Max(bright,dark)<Math.Max(4,inside/1500) || Math.Min(bright,dark)*4>Math.Max(bright,dark))return Decline();
        bool light=bright>dark; int sample=light?bi:di;byte f=light?(byte)255:(byte)0;
        var chosen=new SKColor(f,f,f);
        // A flat black background + ClearType can look like several colored inks. Only
        // tolerate rival hues when their samples consistently sit next to neutral ink cores;
        // disjoint colored glyphs/buttons keep the original ambiguous result.
        foreach (var rival in fallback.Candidates)
        {
            if(Distance(rival.Color,chosen)<40)continue;
            int votes=0,nearCore=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                int i=y*w+x,k=3*i;
                if(area[i]==0 || Math.Abs(rgb[k]-rival.Color.Red)>6 ||
                    Math.Abs(rgb[k+1]-rival.Color.Green)>6 || Math.Abs(rgb[k+2]-rival.Color.Blue)>6)continue;
                votes++; bool hit=false;
                for(int yy=Math.Max(0,y-3);yy<=Math.Min(h-1,y+3)&&!hit;yy++)
                for(int xx=Math.Max(0,x-3);xx<=Math.Min(w-1,x+3);xx++)
                {
                    if(area[yy*w+xx]==0)continue;
                    int j=3*(yy*w+xx);bool white=Math.Min(rgb[j],Math.Min(rgb[j+1],rgb[j+2]))>=230;
                    bool black=Math.Max(rgb[j],Math.Max(rgb[j+1],rgb[j+2]))<=25;
                    if(light?white:black){hit=true;break;}
                }
                // On RGB-stripe subpixel rendering the two slopes of a thin stroke are
                // complementary (red-dominant beside blue-dominant) on the SAME scanline.
                // This covers thin glyphs with no opaque neutral center on that part.
                if(!hit && Math.Abs(rgb[k]-rgb[k+2])>=32)
                {
                    int direction=Math.Sign(rgb[k]-rgb[k+2]);
                    for(int xx=Math.Max(0,x-2);xx<=Math.Min(w-1,x+2);xx++)
                    {
                        int q=3*(y*w+xx);
                        if(area[y*w+xx]!=0 && direction*(rgb[q]-rgb[q+2])<=-32 &&
                            Math.Abs(rgb[q+1]-rgb[k+1])<=80) {hit=true;break;}
                    }
                }
                if(hit)nearCore++;
            }
            if(votes==0||nearCore*5<votes*3)return Decline();
        }
        var choice=new InkChoices(null,new[]{new Ink(l+sample%w,t+sample/w,chosen)},true);
        if(Distance(chosen,target)==0)return new DetectedEdit(choice,null);
        byte[] estimate=light?open:close;
        var near=new byte[n];var strong=new byte[n];
        for(int i=0;i<n;i++)
        {
            int k=3*i,p=0;for(int c=0;c<3;c++)p=Math.Max(p,light?rgb[k+c]-estimate[k+c]:estimate[k+c]-rgb[k+c]);
            if(p>65)strong[i]=1;
        }
        // A single star/dust speck has the same RGB as white ink. Suppress isolated peaks
        // when they have no local stroke support; dots near neighboring characters remain.
        var integral=new int[(w+1)*(h+1)];int pitch=w+1;
        for(int y=0;y<h;y++)for(int x=0,row=0;x<w;x++)
        {row+=strong[y*w+x];integral[(y+1)*pitch+x+1]=integral[y*pitch+x+1]+row;}
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(strong[y*w+x]!=0)
        {
            int x0=Math.Max(0,x-4),x1=Math.Min(w,x+5),y0=Math.Max(0,y-3),y1=Math.Min(h,y+4);
            int k=integral[y1*pitch+x1]-integral[y0*pitch+x1]-integral[y1*pitch+x0]+integral[y0*pitch+x0];
            if(k<3)strong[y*w+x]=0;
        }
        for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++)
            if(strong[i]!=0 || x>0&&strong[i-1]!=0 || x+1<w&&strong[i+1]!=0 ||
               y>0&&strong[i-w]!=0 || y+1<h&&strong[i+w]!=0)near[i]=1;
        var weights=new float[17];for(int j=-8;j<=8;j++)weights[j+8]=(float)Math.Exp(-j*j/8.0);
        // Normalized Gaussian estimate from nearby unmarked pixels. Where no neighborhood
        // is usable retain the morphological estimate. Output edits only the stencil ∩ selection.
        var horiz=new float[4*n];
        for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++)
        for(int j=-8;j<=8;j++)
        {
            int xx=Math.Clamp(x+j,0,w-1),q=y*w+xx;if(near[q]!=0)continue;float v=weights[j+8];
            horiz[4*i]+=v;
            for(int c=0;c<3;c++)horiz[4*i+1+c]+=v*rgb[3*q+c];
        }
        SKBitmap result=null;
        try
        {
            result=new SKBitmap(src.Info,src.RowBytes);using var pm=result.PeekPixels();var output=new Raster(pm,result);
            input.Bytes.CopyTo(output.Bytes);bool changed=false;
            Span<float> sums=stackalloc float[4];Span<byte> color=stackalloc byte[3];Span<byte> next=stackalloc byte[3];
            for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++)
            {
                if(near[i]==0 || area[i]==0) continue;
                sums.Clear();
                for(int j=-8;j<=8;j++)
                {
                    int q=4*(Math.Clamp(y+j,0,h-1)*w+x);float v=weights[j+8];
                    for(int c=0;c<4;c++)sums[c]+=v*horiz[q+c];
                }
                int k=3*i;color[0]=target.Red;color[1]=target.Green;color[2]=target.Blue;
                for(int c=0;c<3;c++)
                {
                    double bg=sums[0]>1 ? sums[c+1]/sums[0] : estimate[k+c];
                    double delta=light?rgb[k+c]-bg:bg-rgb[k+c],contrast=Math.Abs(f-bg);
                    double coverage=Math.Clamp((delta-4)/Math.Max(contrast,5),0,1);
                    if(rgb[k+c]==f && delta>12)coverage=1;
                    next[c]=Shift(rgb[k+c],color[c]-f,coverage);
                }
                changed |= output.WriteRgb(l+x,t+y,new SKColor(next[0],next[1],next[2]));
            }
            if(!changed){result.Dispose();return new DetectedEdit(choice,null);}
            result.NotifyPixelsChanged();return new DetectedEdit(choice,result);
        }
        catch{result?.Dispose();throw;}
    }

    private static byte[] Morph(byte[] a,int w,int h,bool min)
    {
        var hpass=new byte[a.Length];var result=new byte[a.Length];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)for(int c=0;c<3;c++)
        {
            byte v=a[3*(y*w+x)+c];
            for(int j=-2;j<=2;j++){byte q=a[3*(y*w+Math.Clamp(x+j,0,w-1))+c];v=min?Math.Min(v,q):Math.Max(v,q);}
            hpass[3*(y*w+x)+c]=v;
        }
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)for(int c=0;c<3;c++)
        {
            byte v=hpass[3*(y*w+x)+c];
            for(int j=-2;j<=2;j++){byte q=hpass[3*(Math.Clamp(y+j,0,h-1)*w+x)+c];v=min?Math.Min(v,q):Math.Max(v,q);}
            result[3*(y*w+x)+c]=v;
        }
        return result;
    }
}
