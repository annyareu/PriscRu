using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using SkiaSharp;

namespace Prisc.Drawing;

public enum RegionStyleOutcome { Applied, NoChange, Uncertain, Protected, Stale }

public partial class DrawingCanvas
{
    // An explicitly requested G edit works on the *existing* raster, including the locked
    // screenshot. Object selection and session history stay in the normal editor pipeline.
    public sealed class RegionStyleSession : IDisposable
    {
        private readonly DrawingCanvas canvas;
        private readonly GraphicImage image;
        private readonly string oldPath;
        private readonly RegionShape originalShape, localShape;
        private readonly PixelRect crop;
        private readonly SKRectI bounds;
        private readonly int jpegBlock;
        private readonly bool cardCompatible;
        private readonly Rect oldWorld;
        private readonly double angle;
        private readonly int flipX,flipY;
        private SKBitmap source;
        internal RegionStyleSession(DrawingCanvas c,GraphicImage i,RegionShape shape,RegionShape local,PixelRect clip,SKBitmap src,int jpg,bool canCards)
        {
            canvas=c;image=i;originalShape=shape;localShape=local;crop=clip;source=src;oldPath=i.BitmapFilePath;
            oldWorld=i.UnrotatedBounds;angle=i.Angle;flipX=i.FlipX;flipY=i.FlipY;jpegBlock=jpg;cardCompatible=canCards;
            var b=local.Bounds;bounds=new((int)Math.Floor(b.Left+1e-6),(int)Math.Floor(b.Top+1e-6),(int)Math.Ceiling(b.Right-1e-6),(int)Math.Ceiling(b.Bottom-1e-6));
        }
        public void Dispose(){ source?.Dispose(); source=null; }
        private bool Live => source!=null && canvas.Tool==ToolType.ImageRegion && canvas.ImageRegionReady && !canvas.IsMouseCaptured &&
            ReferenceEquals(canvas.ImageRegionShape,originalShape) && canvas.GraphicsList.Contains(image) && !image.Hidden && !image.Editing &&
            !image.HasEraseMask && image.OpacityPercent==100 && image.FrameWidth==0 && image.FrameGlow==0 && !image.DropShadowEffect && !canvas.IsOverlayMode &&
            image.BitmapFilePath==oldPath && image.UnrotatedBounds==oldWorld && image.Angle==angle && image.FlipX==flipX && image.FlipY==flipY &&
            (image.Crop.IsEmptyRect()?new PixelRect(0,0,source.Width,source.Height):image.Crop)==crop;
        private Rect World(Rect r)=>RegionShape.BoundsOf(new[]{r.TopLeft,r.TopRight,r.BottomRight,r.BottomLeft}.Select(image.ObscureToCanvas).ToArray());
        private bool Safe(Rect px)
        {
            if(!crop.ToRect().Contains(px))return false;
            var radius=Math.Min(image.CornerRadius,Math.Min(crop.Width,crop.Height)/2d);
            if(radius>0&&!InsideRoundedCrop(crop.ToRect(),px,radius))return false;
            if(image.HasCursor && image.CursorVisible && image.CursorPosition.ToRect().Intersects(px))return false;
            if((image.ObscuredShapes??Array.Empty<GraphicImage.ObscuredShape>()).Any(s=>RegionShape.BoundsOf(GraphicImage.ShapePoints(s)).Inflate(Math.Max(2,s.BlurRadius*4)).Intersects(px)))return false;
            var world=World(px);
            return !canvas.GraphicsList.SkipWhile(x=>!ReferenceEquals(x,image)).Skip(1).Any(x=>!x.Hidden && x is not GraphicSelectionRectangle &&
                x.Bounds.Inflate(x.DropShadowEffect?SceneRenderer.ShadowPad(x.LineWidth)+2:1).Intersects(world));
        }
        private bool Pixel(Point p,out SKPointI px)
        {
            var v=image.CanvasToObscure(p);px=new((int)Math.Floor(v.X),(int)Math.Floor(v.Y));
            return crop.ToRect().Contains(new Point(px.X+.5,px.Y+.5)) && !bounds.Contains(px.X,px.Y);
        }
        public bool TryReference(Point world,out Rect card)
        {
            card=default;
            if(!Live || !cardCompatible || !Pixel(world,out var p) || !RasterCardStyle.TryReference(source,bounds,p,out var s))return false;
            var r=new Rect(s.Left,s.Top,s.Width,s.Height);
            if(!Safe(r))return false;
            card=World(r);return true;
        }
        public RegionStyleOutcome ApplyBackground(Point world,string newPath)
        {
            if(!Live)return RegionStyleOutcome.Stale;
            if(!cardCompatible || !Pixel(world,out var p) || !TryReference(world,out _)) return RegionStyleOutcome.Uncertain;
            if(!Safe(localShape.Bounds))return RegionStyleOutcome.Protected;
            using var changed=RasterCardStyle.Apply(source,bounds,p,jpegBlock);
            return Save(changed,newPath);
        }
        public RegionStyleOutcome ApplyText(Color color,string newPath)
        {
            if(!Live)return RegionStyleOutcome.Stale;
            if(!Safe(localShape.Bounds))return RegionStyleOutcome.Protected;
            var sk=new SKColor(color.R,color.G,color.B);
            using var card=cardCompatible ? RasterCardStyle.Text(source,bounds,sk) : null;
            if(card!=null)return Save(card,newPath);
            // R081 ordinary raster text, using only the actual selected contour/mask.
            var result=RasterColorReplace.OnRegionCompleted(source,default,localShape,sk);
            using var ink=result.Bitmap;
            if(!result.Choices.Confident || (ink!=null && !PlausibleLettering(ink)))return RegionStyleOutcome.Uncertain;
            return Save(ink,newPath);
        }
        // R081 also has a legitimate "solid button face" mode. This command is narrowly
        // labelled Text: reject substantial filled bodies even if the generic picker called
        // them confident. Opaque icon silhouettes mixed into letters can still be ambiguous.
        private bool PlausibleLettering(SKBitmap changed)
        {
            int w=bounds.Width,h=bounds.Height;
            if(w<1 || h<1 || (long)w*h>4_000_000L)return false;
            var mark=new byte[w*h];int total=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int xx=x+bounds.Left,yy=y+bounds.Top;
                if(source.GetPixel(xx,yy)!=changed.GetPixel(xx,yy)){mark[y*w+x]=1;total++;}
            }
            if(total==0)return true;
            if(total*100L>w*(long)h*62)return false;
            var q=new int[total];int giantLimit=Math.Max(30,total/120);
            for(int n=0;n<mark.Length;n++){
                if(mark[n]==0)continue;
                int first=0,last=0,left=w,top=h,right=-1,bottom=-1;
                void Take(int k){if(mark[k]==0)return;mark[k]=0;q[last++]=k;}
                Take(n);
                while(first<last){
                    int i=q[first++],y=i/w,x=i-y*w;left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
                    for(int cy=Math.Max(0,y-1);cy<=Math.Min(h-1,y+1);cy++)
                        for(int cx=Math.Max(0,x-1);cx<=Math.Min(w-1,x+1);cx++)Take(cy*w+cx);
                }
                int cw=right-left+1,ch=bottom-top+1;
                if(last>=giantLimit && cw>=12 && ch>=7 && cw>=ch*.5 && last>=cw*(long)ch*.78)return false;
            }
            return true;
        }
        private RegionStyleOutcome Save(SKBitmap changed,string path)
        {
            if(changed==null)return RegionStyleOutcome.Uncertain;
            if(changed.Width!=source.Width || changed.Height!=source.Height)return RegionStyleOutcome.Protected;
            int x0=changed.Width,y0=changed.Height,x1=-1,y1=-1;
            var aa=source.GetPixelSpan();var bb=changed.GetPixelSpan();
            bool bytes=source.ColorType==changed.ColorType && source.AlphaType==changed.AlphaType && source.BytesPerPixel==4;
            for(int y=0;y<source.Height;y++)
            {
                if(bytes && aa.Slice(y*source.RowBytes,source.Width*4).SequenceEqual(bb.Slice(y*changed.RowBytes,changed.Width*4)))continue;
                for(int x=0;x<source.Width;x++)
                {
                    if(bytes ? aa.Slice(y*source.RowBytes+4*x,4).SequenceEqual(bb.Slice(y*changed.RowBytes+4*x,4)) : source.GetPixel(x,y)==changed.GetPixel(x,y))continue;
                    x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
                }
            }
            if(x1<x0)return RegionStyleOutcome.NoChange;
            if(!Live || !Safe(new Rect(x0,y0,x1-x0+1,y1-y0+1)))return RegionStyleOutcome.Protected;
            bool created=false;
            try
            {
                using var data=changed.Encode(SKEncodedImageFormat.Png,100)??throw new InvalidOperationException("PNG encode failed.");
                using(var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;data.SaveTo(fs);}
                using var verify=SKBitmap.Decode(path);
                if(verify is null||verify.Width!=source.Width||verify.Height!=source.Height)throw new IOException("PNG verification failed.");
                image.BitmapFilePath=path;canvas.AddCommandToHistory(false);canvas.GraphicsList.RequestValidation();canvas.SetImageRegion(null,false);
                return RegionStyleOutcome.Applied;
            }
            catch {if(created&&image.BitmapFilePath!=path)try{File.Delete(path);}catch{} throw;}
        }
    }

    public RegionStyleSession BeginRegionAppearance()
    {
        if(IsOverlayMode || Tool!=ToolType.ImageRegion || !ImageRegionReady || IsMouseCaptured || ImageRegionShape is not { } shape)return null;
        var list=GraphicsList.Where(x=>!x.Hidden && x is not GraphicSelectionRectangle).Reverse();
        foreach(var g in list)
        {
            if(!g.Bounds.Inflate(g.DropShadowEffect?SceneRenderer.ShadowPad(g.LineWidth)+2:1).Intersects(shape.Bounds))continue;
            if(g is not GraphicImage img || img.Editing || img.HasEraseMask || img.OpacityPercent!=100 || img.FrameWidth>0 || img.FrameGlow>0 || img.DropShadowEffect || !File.Exists(img.BitmapFilePath))return null;
            using var codec=SKCodec.Create(img.BitmapFilePath);
            if(codec==null || codec.Info.Width<=0 || codec.Info.Height<=0 || (long)codec.Info.Width*codec.Info.Height>4_000_000L)return null;
            int w=codec.Info.Width,h=codec.Info.Height;
            var crop=img.Crop.IsEmptyRect()?new PixelRect(0,0,w,h):img.Crop;
            var pts=shape.Vertices.Select(img.CanvasToObscure).ToArray();
            if(pts.Any(p=>p.X<crop.X-1e-6||p.Y<crop.Y-1e-6||p.X>crop.Right+1e-6||p.Y>crop.Bottom+1e-6))return null;
            if(!RegionShape.TryPolygon(pts,out var inner,.5))return null;
            using var decoded=SKBitmap.Decode(codec);
            if(decoded==null||decoded.Width!=w||decoded.Height!=h)return null;
            var src=decoded.Copy(SKColorType.Bgra8888);
            if(src==null)return null;
            var canCards=!shape.IsPolygon && Math.Abs(img.Angle%360)<1e-8 && img.FlipX>=0 && img.FlipY>=0;
            return new RegionStyleSession(this,img,shape,inner,crop,src,codec.EncodedFormat==SKEncodedImageFormat.Jpeg?8:0,canCards);
        }
        return null;
    }
}
