using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Prisc.Drawing;

// One offline immutable transaction; only for isolated, opaque, nearly rectangular cards
// with bright lettering on a flat page. Never synthesize missing parts of an unknown backdrop.
internal static partial class RasterCardStyle
{
    private sealed class Card
    {
        internal readonly SKRectI Box; internal readonly int[] L,R;
        internal Card(SKRectI b,int[] l,int[] r){Box=b;L=l;R=r;}
        internal bool Inside(int x,int y) => y>=Box.Top && y<Box.Bottom && x>=L[y-Box.Top]&&x<=R[y-Box.Top];
        internal bool Core(int x,int y)=>Inside(x-2,y)&&Inside(x+2,y)&&Inside(x,y-2)&&Inside(x,y+2)
            &&Inside(x-1,y-1)&&Inside(x+1,y+1)&&Inside(x+1,y-1)&&Inside(x-1,y+1);
        internal bool Halo(int x,int y)=>Inside(x,y)||Inside(x-1,y)||Inside(x+1,y)||Inside(x,y-1)||Inside(x,y+1)
            ||Inside(x-2,y)||Inside(x+2,y)||Inside(x,y-2)||Inside(x,y+2)
            ||Inside(x-1,y-1)||Inside(x+1,y+1)||Inside(x+1,y-1)||Inside(x-1,y+1);
    }
    private sealed class Work
    {
        internal readonly SKBitmap Src; internal readonly int W,H;internal readonly SKColor[] Pix;
        internal readonly SKRectI Sel; internal SKColor Paper,Fill;
        internal readonly List<Card> Cards=new();
        internal Work(SKBitmap src,SKRectI s){Src=src;W=src.Width;H=src.Height;Pix=src.Pixels;Sel=s;}
        internal SKColor At(int x,int y)=>Pix[y*W+x];
    }
    private static bool Accept(SKBitmap b,SKRectI r)=> b!=null && (b.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888)
        &&b.Width<=16384 && b.Height<=16384 && (long)b.Width*b.Height<=4_000_000 &&
        r.Left>=0&&r.Top>=0&&r.Right<=b.Width&&r.Bottom<=b.Height&&r.Width>=15&&r.Height>=10;
    private static int D(SKColor a,SKColor b)=>Math.Max(Math.Abs(a.Red-b.Red),Math.Max(Math.Abs(a.Green-b.Green),Math.Abs(a.Blue-b.Blue)));
    private static double Y(SKColor c)=>.299*c.Red+.587*c.Green+.114*c.Blue;
    private static SKColor Mix(SKColor a,SKColor b,double t)
    {t=Math.Clamp(t,0,1);byte M(byte x,byte z)=>(byte)Math.Clamp(Math.Round(x+t*(z-x)),0,255);return new(M(a.Red,b.Red),M(a.Green,b.Green),M(a.Blue,b.Blue));}
    private static SKColor? Dominant(IReadOnlyList<SKColor> c,bool preferExact=false)
    {
        if(c.Count==0)return null;
        static int K(SKColor a)=>(a.Red>>3)<<10|(a.Green>>3)<<5|a.Blue>>3;
        var bin=new int[32768]; var exact=preferExact?new Dictionary<SKColor,int>():null;
        int n=0;foreach(var p in c){if(p.Alpha!=255)return null;bin[K(p)]++;n++;if(exact!=null)exact[p]=exact.GetValueOrDefault(p)+1;}
        if(exact!=null){var win=exact.MaxBy(e=>e.Value);if(win.Value>n*.35)return win.Key;}
        int wk=Array.IndexOf(bin,bin.Max()); var hist=new int[3,256];
        foreach(var p in c)if(K(p)==wk){hist[0,p.Red]++;hist[1,p.Green]++;hist[2,p.Blue]++;}
        byte Med(int ch){int total=0;for(int k=0;k<256;k++){total+=hist[ch,k];if(2*total>=bin[wk])return(byte)k;}return 255;}
        return new SKColor(Med(0),Med(1),Med(2));
    }
    // Connected components carry silhouettes only. Holes belonging to letters are purposely
    // filled per scanline; open, concave or incomplete figures are outside this command.
    private static Card Flood(bool[] mask,int w,int h,int idx,int ox,int oy,out int count)
    {
        var q=new Queue<int>();q.Enqueue(idx);mask[idx]=false;
        var lo=new Dictionary<int,int>();var hi=new Dictionary<int,int>();
        int minX=w,maxX=-1,minY=h,maxY=-1;count=0;
        while(q.TryDequeue(out var i)){
            int a=i%w,y=i/w;int l=a,r=a;while(l>0&&mask[y*w+l-1]){l--;mask[y*w+l]=false;}
            while(r+1<w&&mask[y*w+r+1]){r++;mask[y*w+r]=false;}
            count+=r-l+1;minX=Math.Min(minX,l);maxX=Math.Max(maxX,r);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
            lo[y]=Math.Min(lo.GetValueOrDefault(y,l),l);hi[y]=Math.Max(hi.GetValueOrDefault(y,r),r);
            for(int up=-1;up<=1;up+=2){int yy=y+up;if((uint)yy>=(uint)h)continue;
                for(int x=l;x<=r;){int k=yy*w+x;if(!mask[k]){x++;continue;}mask[k]=false;q.Enqueue(k);
                    do{x++;}while(x<=r&&mask[yy*w+x]);}}
        }
        int width=maxX-minX+1,height=maxY-minY+1;if(width<15||height<10)return null;
        var left=new int[height];var right=new int[height];long cells=0;
        for(int y=minY;y<=maxY;y++){int span=hi[y]-lo[y]+1;if(span<.32*width)return null;
            cells+=span;left[y-minY]=ox+lo[y];right[y-minY]=ox+hi[y];}
        if(cells<.85*width*height)return null;
        return new(new SKRectI(ox+minX,oy+minY,ox+maxX+1,oy+maxY+1),left,right);
    }
    private static bool Prepare(Work z)
    {
        var s=z.Sel;var rim=new List<SKColor>();
        for(int x=s.Left;x<s.Right;x++){rim.Add(z.At(x,s.Top));rim.Add(z.At(x,s.Bottom-1));}
        for(int y=s.Top;y<s.Bottom;y++){rim.Add(z.At(s.Left,y));rim.Add(z.At(s.Right-1,y));}
        var bg=Dominant(rim,true);if(bg==null||rim.Count(c=>D(c,bg.Value)<=10)<.90*rim.Count)return false;z.Paper=bg.Value;
        var unusual=new List<SKColor>();for(int y=s.Top;y<s.Bottom;y++)for(int x=s.Left;x<s.Right;x++){
            var c=z.At(x,y);if(c.Alpha!=255)return false;if(D(c,z.Paper)>48)unusual.Add(c);}
        var fill=Dominant(unusual);if(fill==null)return false;z.Fill=fill.Value;
        int tol=Math.Min(64,Math.Max(20,D(z.Fill,z.Paper)/3));var mask=new bool[s.Width*s.Height];
        for(int y=0;y<s.Height;y++)for(int x=0;x<s.Width;x++)mask[y*s.Width+x]=D(z.At(x+s.Left,y+s.Top),z.Fill)<=tol;
        for(int i=0;i<mask.Length;i++)if(mask[i]){
            var c=Flood(mask,s.Width,s.Height,i,s.Left,s.Top,out int n);if(n<180)continue;
            if(c==null||c.Box.Top<=s.Top||c.Box.Left<=s.Left||c.Box.Bottom>=s.Bottom||c.Box.Right>=s.Right||z.Cards.Count>=32)return false;
            z.Cards.Add(c);}
        return z.Cards.Count>0;
    }
    private static bool Sample(Work z,SKPointI pt,out SKColor bg,out Card found)
    {
        bg=default;found=null;int rx=pt.X,ry=pt.Y;
        if((uint)rx>=(uint)z.W||(uint)ry>=(uint)z.H||z.Sel.Contains(rx,ry))return false;
        int l=Math.Max(0,rx-17),r=Math.Min(z.W,rx+18),t=Math.Max(0,ry-8),b=Math.Min(z.H,ry+9);
        var sx=new List<SKColor>();for(int y=t;y<b;y++)for(int x=l;x<r;x++)sx.Add(z.At(x,y));
        var col=Dominant(sx);if(col==null||D(col.Value,z.Paper)<15)return false;bg=col.Value;
        int tol=Math.Max(6,Math.Min(18,D(bg,z.Paper)/3)),seed=-1,best=999;
        var mask=new bool[z.W*z.H];
        for(int i=0;i<mask.Length;i++)mask[i]=z.Pix[i].Alpha==255&&D(z.Pix[i],bg)<=tol;
        for(int y=t;y<b;y++)for(int x=l;x<r;x++){int dist=(rx-x)*(rx-x)+(ry-y)*(ry-y);if(mask[y*z.W+x]&&dist<best){best=dist;seed=y*z.W+x;}}
        if(seed<0)return false;var rr=Flood(mask,z.W,z.H,seed,0,0,out int n);
        if(rr==null||n<120||!rr.Inside(rx,ry))return false;
        found=rr;return true;
    }
    // Bounded hover-only search. It reads the component containing the nearby fill sample instead
    // of copying/scanning the whole screenshot on pointer moves. UI caches the last reference box.
    internal static bool TryReference(SKBitmap source,SKPointI pt,out SKRectI rect)=>TryReference(source,default,pt,out rect);
    internal static bool TryReference(SKBitmap source,SKRectI selected,SKPointI pt,out SKRectI rect)
    {
        rect=default;if(source==null||source.Width>16384||source.Height>16384)return false;
        int w=source.Width,h=source.Height,rx=pt.X,ry=pt.Y;if((uint)rx>=(uint)w||(uint)ry>=(uint)h)return false;
        int l=Math.Max(0,rx-17),r=Math.Min(w,rx+18),t=Math.Max(0,ry-8),b=Math.Min(h,ry+9);
        var sx=new List<SKColor>();for(int y=t;y<b;y++)for(int x=l;x<r;x++)sx.Add(source.GetPixel(x,y));
        var col=Dominant(sx);if(col==null)return false;var color=col.Value;
        if(selected.Width>1&&selected.Height>1&&selected.Left>=0&&selected.Top>=0&&selected.Right<=w&&selected.Bottom<=h){
            if(selected.Contains(rx,ry))return false;
            var edge=new List<SKColor>();int ix=Math.Max(1,selected.Width/16),iy=Math.Max(1,selected.Height/12);
            for(int x=selected.Left;x<selected.Right;x+=ix){edge.Add(source.GetPixel(x,selected.Top));edge.Add(source.GetPixel(x,selected.Bottom-1));}
            for(int y=selected.Top;y<selected.Bottom;y+=iy){edge.Add(source.GetPixel(selected.Left,y));edge.Add(source.GetPixel(selected.Right-1,y));}
            var paper=Dominant(edge,true);if(paper!=null&&D(color,paper.Value)<15)return false;
        }
        int seed=-1,best=999;bool Qual(int x,int y){var c=source.GetPixel(x,y);return c.Alpha==255&&D(c,color)<=10;}
        for(int y=t;y<b;y++)for(int x=l;x<r;x++){int dist=(rx-x)*(rx-x)+(ry-y)*(ry-y);if(dist<best&&Qual(x,y)){best=dist;seed=y*w+x;}}
        if(seed<0)return false;var seen=new HashSet<int>();var q=new Queue<int>();q.Enqueue(seed);
        int minX=w,maxX=-1,minY=h,maxY=-1;var widths=new Dictionary<int,(int l,int r)>();
        while(q.TryDequeue(out var i)){
            if(!seen.Add(i))continue;int x=i%w,y=i/w,le=x,ri=x;
            while(le>0&&!seen.Contains(y*w+le-1)&&Qual(le-1,y)){le--;seen.Add(y*w+le);}
            while(ri+1<w&&!seen.Contains(y*w+ri+1)&&Qual(ri+1,y)){ri++;seen.Add(y*w+ri);}
            minX=Math.Min(minX,le);maxX=Math.Max(maxX,ri);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
            if(seen.Count>350_000||maxX-minX>3000||maxY-minY>1500)return false;
            var old=widths.GetValueOrDefault(y,(le,ri));widths[y]=(Math.Min(old.Item1,le),Math.Max(old.Item2,ri));
            for(int step=-1;step<=1;step+=2){int yy=y+step;if((uint)yy>=(uint)h)continue;bool prev=false;
                for(int j=le;j<=ri;j++){int pos=yy*w+j;bool ok=!seen.Contains(pos)&&Qual(j,yy);
                    if(ok&&!prev)q.Enqueue(pos);prev=ok;}}
        }
        int width=maxX-minX+1,height=maxY-minY+1;if(width<15||height<10||seen.Count<120)return false;
        if(!widths.TryGetValue(ry,out var row)||rx<row.l||rx>row.r||widths.Sum(e=>(long)(e.Value.r-e.Value.l+1))<.85*width*height)return false;
        rect=new SKRectI(minX,minY,maxX+1,maxY+1);return true;
    }
    private static bool HasLightInk(Work z,Card c)
    {
        int n=0,light=0,bad=0;double f=Y(z.Fill);
        if(f>=243 || Math.Abs(f-Y(z.Paper))<20)return false;
        for(int y=c.Box.Top+2;y<c.Box.Bottom-2;y++)for(int x=c.L[y-c.Box.Top]+2;x<=c.R[y-c.Box.Top]-2;x++){
           if(!c.Core(x,y))continue;var col=z.At(x,y);double a=(Y(col)-f)/(255-f);n++;
           if(a>.18)light++;if(D(col,Mix(z.Fill,SKColors.White,a))>100)bad++;}
        return n>0&&light>n*.025&&bad<=n*.02;
    }
    // Caller owns the optional, detached result. A null result keeps the original entirely unchanged.
    internal static SKBitmap Apply(SKBitmap source,SKRectI selection,SKPointI reference,int jpegBlock=0)
    {
        if(!Accept(source,selection)||jpegBlock is not(0 or 8 or 16))return null;
        var z=new Work(source,selection);if(!Prepare(z)||!Sample(z,reference,out var target,out var referenceCard))return null;
        var edgeProfile=EdgeProfile.Learn(z,target,referenceCard,jpegBlock>0);
        int w=z.W;var s=z.Sel;var old=new bool[z.W*z.H];int blockW=jpegBlock==0?0:(z.W+jpegBlock-1)/jpegBlock;
        int blockH=jpegBlock==0?0:(z.H+jpegBlock-1)/jpegBlock;var tiles=new bool[blockW*blockH];
        foreach(var c in z.Cards){if(!HasLightInk(z,c))return null;
            if(c.Box.Left-2<0||c.Box.Right+2>w)return null;
            for(int y=Math.Max(s.Top,c.Box.Top-2);y<Math.Min(s.Bottom,c.Box.Bottom+2);y++)
                for(int x=Math.Max(s.Left,c.Box.Left-2);x<Math.Min(s.Right,c.Box.Right+2);x++)if(c.Halo(x,y)){
                    old[y*w+x]=true;if(jpegBlock>0&&c.Inside(x,y))tiles[y/jpegBlock*blockW+x/jpegBlock]=true;}
        }
        if(jpegBlock>0){
            var grow=new bool[tiles.Length];for(int by=0;by<blockH;by++)for(int bx=0;bx<blockW;bx++)if(tiles[by*blockW+bx])
                for(int yy=Math.Max(0,by-2);yy<=Math.Min(blockH-1,by+2);yy++)
                    for(int xx=Math.Max(0,bx-2);xx<=Math.Min(blockW-1,bx+2);xx++)grow[yy*blockW+xx]=true;
            for(int y=s.Top;y<s.Bottom;y++)for(int x=s.Left;x<s.Right;x++){
                int i=y*w+x;if(old[i]||!grow[y/jpegBlock*blockW+x/jpegBlock])continue;
                if(D(z.Pix[i],z.Paper)>46)return null;old[i]=true;}
        }
        var dst=(SKColor[])z.Pix.Clone();for(int i=0;i<dst.Length;i++)if(old[i])dst[i]=z.Paper;
        var used=new bool[dst.Length];double f=Y(z.Fill),p=Y(z.Paper);
        foreach(var c in z.Cards){
            for(int y=Math.Max(s.Top,c.Box.Top-2);y<Math.Min(s.Bottom,c.Box.Bottom+2);y++)for(int x=Math.Max(s.Left,c.Box.Left-2);x<Math.Min(s.Right,c.Box.Right+2);x++){
                if(!c.Halo(x,y))continue;int j=y*w+x;
                if(!old[j]&&(z.Pix[j].Alpha!=255||D(z.Pix[j],z.Paper)>14))return null;
                if(used[j]&&c.Inside(x,y))return null;used[j]=true;
                double L=Y(z.At(x,y));
                dst[j]=c.Core(x,y)?edgeProfile.At(x,y):Mix(z.Paper,target,(L-p)/(f-p));}}
        return Output(z,dst);
    }
    // Additional card-specific fallback for the separate Text command; only the lettering of each
    // card changes. Existing general R081 still handles e.g. dark letters on a light screenshot.
    internal static SKBitmap Text(SKBitmap source,SKRectI selection,SKColor target)
    {
        if(!Accept(source,selection)||target.Alpha!=255)return null;var z=new Work(source,selection);
        if(!Prepare(z)||z.Cards.Any(c=>!HasLightInk(z,c)))return null;var dst=(SKColor[])z.Pix.Clone();
        double f=Y(z.Fill);foreach(var c in z.Cards)for(int y=c.Box.Top+2;y<c.Box.Bottom-2;y++)
            for(int x=c.L[y-c.Box.Top]+2;x<=c.R[y-c.Box.Top]-2;x++){if(!c.Core(x,y))continue;var col=z.At(x,y);
                double a=(Y(col)-f)/(255-f);if(a<=.035)continue;dst[y*z.W+x]=Mix(z.Fill,target,(a-.012)/.988);}
        return Output(z,dst);
    }
    private static SKBitmap Output(Work z,SKColor[] pixels)
    {
        if(pixels.AsSpan().SequenceEqual(z.Pix))return null;
        var b=z.Src.Copy();if(b==null)return null;
        try {
            var ptr=b.GetPixels();var row=new int[z.W];bool bgra=b.ColorType==SKColorType.Bgra8888;
            for(int y=0;y<z.H;y++){int i=y*z.W,first=0;
                while(first<z.W&&pixels[i+first]==z.Pix[i+first])first++;if(first==z.W)continue;
                int last=z.W-1;while(last>first&&pixels[i+last]==z.Pix[i+last])last--;
                var adr=IntPtr.Add(ptr,y*b.RowBytes+4*first);Marshal.Copy(adr,row,first,last-first+1);
                for(int x=first;x<=last;x++){var c=pixels[i+x];if(c==z.Pix[i+x])continue;
                    byte a=bgra?c.Blue:c.Red,d=bgra?c.Red:c.Blue;
                    row[x]=BitConverter.IsLittleEndian? a|c.Green<<8|d<<16|c.Alpha<<24 : a<<24|c.Green<<16|d<<8|c.Alpha;}
                Marshal.Copy(row,first,adr,last-first+1);}
            b.NotifyPixelsChanged();return b;}
        catch{b.Dispose();throw;}
    }
}
