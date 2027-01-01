using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using SkiaSharp;

namespace Prisc.Drawing;

/// <summary>Detached bitmap edits. Local seed coordinates refer to source pixels; origin locates
/// source pixel (0,0)'s upper-left corner in the world coordinates used by RegionShape.</summary>
internal static partial class RasterColorReplace
{
    internal const byte DefaultTolerance = 16;
    // Caller owns the optional returned bitmap. Null means zero changed storage bytes.
    internal static SKBitmap InSelection(SKBitmap source, Point origin, RegionShape selection,
        int x, int y, SKColor replacement, byte tolerance = DefaultTolerance, bool smoothEdges = true, SKColor? matte = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return Run(source, origin, selection, x, y, replacement, tolerance, false, smoothEdges, matte, false);
    }

    internal static SKBitmap Connected(SKBitmap source, Point origin, RegionShape scope,
        int x, int y, SKColor replacement, byte tolerance = DefaultTolerance) =>
        Run(source, origin, scope, x, y, replacement, tolerance, true, false, null, false);

    private static SKBitmap Run(SKBitmap source, Point origin, RegionShape scope, int sx, int sy,
        SKColor target, byte tolerance, bool connected, bool smooth, SKColor? knownMatte, bool allInkCoverage)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateRaster(source,origin);
        if ((uint)sx >= (uint)source.Width || (uint)sy >= (uint)source.Height) return null;
        var canvas = new Rect(origin, new Size(source.Width, source.Height));
        var b = scope?.Bounds ?? canvas;
        if (!double.IsFinite(b.Left) || !double.IsFinite(b.Top) ||
            !double.IsFinite(b.Right) || !double.IsFinite(b.Bottom))
            throw new ArgumentOutOfRangeException(nameof(scope));
        int left = (int)Math.Clamp(Math.Floor(b.Left-origin.X), 0, source.Width);
        int top = (int)Math.Clamp(Math.Floor(b.Top-origin.Y), 0, source.Height);
        int w = (int)Math.Clamp(Math.Ceiling(b.Right-origin.X), 0, source.Width)-left;
        int h = (int)Math.Clamp(Math.Ceiling(b.Bottom-origin.Y), 0, source.Height)-top;
        int px = sx-left, py = sy-top;
        if (w <= 0 || h <= 0 || (uint)px >= (uint)w || (uint)py >= (uint)h) return null;
        if ((long)w*h > 64L*1024*1024) throw new InvalidOperationException("Selection exceeds 64 megapixels.");
        using var pixmap = source.PeekPixels() ?? throw new ArgumentException("Bitmap has no pixels.",nameof(source));
        var input = new Raster(pixmap, source);
        var seed = input.Read(sx,sy);
        if (seed.Alpha == 0 || Distance(seed,target) == 0) return null;
        var state = new byte[checked(w*h)]; // 0 outside, 1 candidate/other, 2 matched, 3 accepted
        var bounds = new Rect(origin.X+left,origin.Y+top,w,h);
        if (scope == null) Array.Fill(state, (byte)1);
        else foreach (var (y,l,r) in RegionCapture.PolygonRows(scope,bounds))
            Array.Fill(state, (byte)1, y*w+l, r-l);
        if (state[py*w+px] == 0) return null;
        for (int y=0,i=0;y<h;y++)
        for (int x=0;x<w;x++,i++)
        {
            if (state[i]==0) continue;
            var c=input.Read(x+left,y+top);
            if (c.Alpha!=0 && Distance(c,seed)<=tolerance) state[i]=connected?(byte)2:(byte)3;
        }
        if (connected) Flood(state,w,h,px,py);
        SKColor? matte = smooth ? knownMatte ?? FindFlatMatte(input,state,left,top,w,h,seed,tolerance) : null;
        if (matte.HasValue && Distance(matte.Value,seed)<=Math.Max((int)tolerance,24)) matte=null;
        SKBitmap result=null;
        try
        {
            // Operate on a byte-for-byte clone; untouched RGB, alpha, row stride and profile persist.
            result=new SKBitmap(source.Info, source.RowBytes);
            using var dst=result.PeekPixels() ?? throw new InvalidOperationException("Cannot allocate the output bitmap.");
            var output=new Raster(dst,result);
            input.Bytes.CopyTo(output.Bytes);
            bool changed=false;
            for (int y=0,i=0;y<h;y++)
            for (int x=0;x<w;x++,i++)
            {
                bool core=state[i]==3;
                if (!core && (!matte.HasValue || state[i]!=1 ||
                    (!allInkCoverage && !TouchesCore(state,w,h,x,y)))) continue;
                var c=input.Read(x+left,y+top);
                if (c.Alpha==0 || (matte.HasValue && Distance(c,matte.Value)==0)) continue;
                double amount=1;
                if (matte.HasValue && c.Alpha==255 && Coverage(c, seed, matte.Value, out double ink))
                    amount=ink;
                else if (!core) continue;
                var next=new SKColor(Shift(c.Red,target.Red-seed.Red,amount),
                    Shift(c.Green,target.Green-seed.Green,amount),
                    Shift(c.Blue,target.Blue-seed.Blue,amount),c.Alpha);
                changed |= output.WriteRgb(x+left,y+top,next);
            }
            if (!changed) { result.Dispose(); return null; }
            result.NotifyPixelsChanged();
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static void ValidateRaster(SKBitmap source, Point origin)
    {
        if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y))
            throw new ArgumentOutOfRangeException(nameof(origin));
        if (source.ColorType is not (SKColorType.Bgra8888 or SKColorType.Rgba8888) ||
            source.AlphaType is not (SKAlphaType.Opaque or SKAlphaType.Premul or SKAlphaType.Unpremul))
            throw new NotSupportedException("Supply an 8-bit BGRA or RGBA working bitmap.");
        if (source.Width>16384 || source.Height>16384 || (long)source.Width*source.Height>64L*1024*1024 ||
            (long)source.RowBytes*source.Height>256L*1024*1024)
            throw new InvalidOperationException("The whole raster exceeds the working copy limit.");
    }

    private static byte Shift(byte c,int delta,double amount) =>
        (byte)Math.Clamp((int)Math.Round(c+delta*amount,MidpointRounding.AwayFromZero),0,255);

    private static int Distance(SKColor a,SKColor b) => Math.Max(Math.Abs(a.Red-b.Red),
        Math.Max(Math.Abs(a.Green-b.Green),Math.Abs(a.Blue-b.Blue)));

    private static void Flood(byte[] state,int w,int h,int sx,int sy)
    {
        // Queue one whole horizontal run, marking it before enqueueing; no recursion.
        var runs=new Queue<(int Y,int L,int R)>();
        int Mark(int y,int x)
        {
            int at=y*w,l=x,r=x;
            while(l>0 && state[at+l-1]==2) l--;
            while(r+1<w && state[at+r+1]==2) r++;
            Array.Fill(state,(byte)3,at+l,r-l+1);
            runs.Enqueue((y,l,r));
            return r;
        }
        Mark(sy,sx);
        while(runs.TryDequeue(out var run))
            for(int dy=-1;dy<=1;dy+=2)
            {
                int y=run.Y+dy;
                if((uint)y>=(uint)h) continue;
                for(int x=run.L;x<=run.R;x++)
                    if(state[y*w+x]==2) x=Mark(y,x);
            }
    }

    private static bool TouchesCore(byte[] s,int w,int h,int x,int y)
    {
        for(int yy=Math.Max(y-1,0);yy<=Math.Min(y+1,h-1);yy++)
        for(int xx=Math.Max(x-1,0);xx<=Math.Min(x+1,w-1);xx++)
            if(s[yy*w+xx]==3) return true;
        return false;
    }

    // Conservative uniform-matte recognition. An opaque exact RGB must dominate a bounded
    // deterministic sample of the selection. Mixed/photo backgrounds fall back to tolerance.
    private static SKColor? FindFlatMatte(Raster src,byte[] s,int l,int t,int w,int h,SKColor seed,byte tolerance)
    {
        int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt((long)w*h/4096.0)));
        var counts=new Dictionary<SKColor,int>(); int n=0,best=0; SKColor winner=default;
        for(int y=0;y<h;y+=step) for(int x=0;x<w;x+=step)
        {
            if(s[y*w+x]==0) continue;
            var c=src.Read(l+x,t+y);
            n++;
            if(c.Alpha!=255 || Distance(c,seed)<=Math.Max((int)tolerance,24)) continue;
            int k=counts.GetValueOrDefault(c)+1;
            counts[c]=k;
            if(k>best) { best=k;winner=c; }
        }
        return n>=3 && best*3>=n*2 ? winner : null;
    }

    // Estimate coverage only for colors lying on the straight RGB segment matte → sampled ink.
    // Replacing ink by target in proportion to this coverage retains the background contribution.
    private static bool Coverage(SKColor c,SKColor ink,SKColor bg,out double a)
    {
        int r=ink.Red-bg.Red,g=ink.Green-bg.Green,b=ink.Blue-bg.Blue;
        int cr=c.Red-bg.Red,cg=c.Green-bg.Green,cb=c.Blue-bg.Blue;
        a=(double)(cr*r+cg*g+cb*b)/(r*r+g*g+b*b);
        return a>=0 && a<=1 && Math.Abs(cr-a*r)<=2 && Math.Abs(cg-a*g)<=2 && Math.Abs(cb-a*b)<=2;
    }

    private readonly ref struct Raster
    {
        internal readonly Span<byte> Bytes;
        private readonly int stride,r,b;
        private readonly SKAlphaType alpha;
        internal Raster(SKPixmap pm,SKBitmap bitmap)
        {
            // Skia's generic pixmap span may exclude inter-row padding. GetPixels(out length)
            // reports the actual backing size, including the stride of preceding rows.
            var ptr=bitmap.GetPixels(out var length);stride=bitmap.RowBytes;
            long actual=length.ToInt64(), required=(long)(bitmap.Height-1)*stride+4L*bitmap.Width;
            if(ptr==IntPtr.Zero || ptr!=pm.GetPixels() || actual<required || actual>int.MaxValue)
                throw new InvalidOperationException("Invalid raster storage.");
            Bytes=MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(pm.GetPixelSpan<byte>()),(int)actual);
            r=bitmap.ColorType==SKColorType.Rgba8888?0:2;b=2-r; alpha=bitmap.AlphaType;
        }
        internal SKColor Read(int x,int y)
        {
            int i=y*stride+x*4;
            byte a=alpha==SKAlphaType.Opaque?(byte)255:Bytes[i+3];
            return new SKColor(Straight(Bytes[i+r],a),Straight(Bytes[i+1],a),Straight(Bytes[i+b],a),a);
        }
        private byte Straight(byte v,byte a) => alpha==SKAlphaType.Premul && a is >0 and <255 ?
            (byte)Math.Min(255,(v*255+a/2)/a):v;
        private byte Stored(byte v,byte a) => alpha==SKAlphaType.Premul?(byte)((v*a+127)/255):v;
        internal bool WriteRgb(int x,int y,SKColor c)
        {
            int i=y*stride+4*x;
            byte rr=Stored(c.Red,c.Alpha),gg=Stored(c.Green,c.Alpha),bb=Stored(c.Blue,c.Alpha);
            if(Bytes[i+r]==rr && Bytes[i+1]==gg && Bytes[i+b]==bb) return false;
            Bytes[i+r]=rr;Bytes[i+1]=gg;Bytes[i+b]=bb;
            return true;
        }
    }
}
