using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using SkiaSharp;

namespace Prisc.Drawing;

internal static partial class RasterColorReplace
{
    internal sealed record Ink(int X,int Y,SKColor Color);
    internal sealed record InkChoices(SKColor? Background, Ink[] Candidates, bool Confident);

    internal sealed record DetectedEdit(InkChoices Choices,SKBitmap Bitmap);
    /// <summary>Single operation at gesture completion: the user selected a target color and
    /// outlined the subject. Caller owns Bitmap, or retains the source when Bitmap is null.</summary>
    internal static DetectedEdit OnRegionCompleted(SKBitmap source, Point origin, RegionShape selection,
        SKColor replacement, byte tolerance = DefaultTolerance)
    {
        var guess=SuggestInk(source,origin,selection);
        if (!guess.Confident) return TryFineInk(source,origin,selection,replacement,guess);
        var ink=guess.Candidates[0];
        return new DetectedEdit(guess,Run(source,origin,selection,ink.X,ink.Y,
            replacement,tolerance,false,true,guess.Background,true));
    }

    // Infer a likely ink from an explicit selection. Never commits an edit. Coordinates returned
    // are genuine sample locations in the original bitmap. Always present a preview to the user.
    internal static InkChoices SuggestInk(SKBitmap bitmap,Point origin,RegionShape selection)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(selection);
        ValidateRaster(bitmap,origin);
        var bounds=selection.Bounds.Intersect(new Rect(origin,new Size(bitmap.Width,bitmap.Height)));
        var empty=new InkChoices(null,Array.Empty<Ink>(),false);
        if(!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) || !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) || bounds.Width<=0 || bounds.Height<=0) return empty;
        // Align the raster to the caller's pixel grid, including fractional document origins.
        int left=(int)Math.Floor(bounds.Left-origin.X),top=(int)Math.Floor(bounds.Top-origin.Y);
        int w=(int)Math.Ceiling(bounds.Right-origin.X)-left,h=(int)Math.Ceiling(bounds.Bottom-origin.Y)-top;
        int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt((long)w*h/16384.0)));
        var byColor=new Dictionary<SKColor,(int Count,int Rim,int X,int Y)>();
        int samples=0,rim=0;
        var crop=new Rect(origin.X+left,origin.Y+top,w,h);
        foreach(var (y,l,r) in RegionCapture.PolygonRows(selection,crop))
        {
            if(y%step!=0 && y!=h-1) continue;
            for(int x=l;;)
            {
                bool edge=x==l||x==r-1||y==0||y==h-1;
                var c=bitmap.GetPixel(left+x,top+y);
                if(c.Alpha==255)
                {
                    var v=byColor.GetValueOrDefault(c);
                    byColor[c]=(v.Count+1,v.Rim+(edge?1:0),left+x,top+y);
                    samples++;
                    if(edge) rim++;
                }
                if(x==r-1) break;
                x=Math.Min(x+step,r-1);
            }
        }
        if(samples<3 || byColor.Count<2) return empty;
        // A tight contour often has many ink pixels, but exposes a reliable strip of paper.
        var paper=byColor.Where(p=>(long)p.Value.Rim*2>rim)
            .OrderByDescending(p=>p.Value.Rim).Take(1).ToArray();
        if (paper.Length==0) return empty; // Which color is behind the others remains ambiguous.
        var bg=paper[0];
        if(bg.Value.Count*3<samples*2 &&
            (bg.Value.Count*4<samples || rim<4 || bg.Value.Rim*4<rim*3)) return empty;
        // A tight contour around a solid UI button has the button color on its inner
        // rim and the page color just outside. The label inside is not the selected
        // button. Use unanimous exterior evidence only for axis-aligned tight rectangles.
        // Leave complex/noisy crops to the existing foreground picker.
        if (bg.Value.Count*2>=samples && bg.Value.Rim*4>=rim*3 &&
            selection.Vertices.Count==4 && selection.Vertices.All(p=>
                (Math.Abs(p.X-selection.Bounds.Left)<1e-6||Math.Abs(p.X-selection.Bounds.Right)<1e-6) &&
                (Math.Abs(p.Y-selection.Bounds.Top)<1e-6||Math.Abs(p.Y-selection.Bounds.Bottom)<1e-6)) &&
            left>0 && top>0 && left+w<bitmap.Width && top+h<bitmap.Height)
        {
            var exterior=new Dictionary<SKColor,int>();int exteriorN=0;
            void Edge(int x,int y)
            {
                var c=bitmap.GetPixel(x,y);exteriorN++;
                if(c.Alpha==255)exterior[c]=exterior.GetValueOrDefault(c)+1;
            }
            int stride=Math.Max(1,(w+h)/2048);
            for(int x=left;x<left+w;x+=stride){Edge(x,top-1);Edge(x,top+h);}
            for(int y=top;y<top+h;y+=stride){Edge(left-1,y);Edge(left+w,y);}
            if(exterior.Count>0)
            {
                var external=exterior.OrderByDescending(x=>x.Value).First();
                // If the rim matches a resolved page and almost the entire enclosed area is
                // the button color or its antialias mixture with the page, the area itself is
                // a single contrasting object. A competing hue leaves the original ambiguity.
                if (external.Value*4>=exteriorN*3 && Distance(external.Key,bg.Key)>=32 &&
                    byColor.Where(p=>Coverage(p.Key,bg.Key,external.Key,out _)).Sum(p=>p.Value.Count)*9>=samples*8)
                    return new InkChoices(external.Key,new[]{new Ink(bg.Value.X,bg.Value.Y,bg.Key)},true);
            }
        }
        var matte=bg.Key;
        var groups=new List<(Ink Sample,int D,double Score)>();
        // Start from most saturated/darkest sample on each ink→paper mixing line. The gray
        // shades on an antialiased black glyph are evidence FOR black, not separate choices.
        foreach(var pair in byColor.Where(p=>Distance(p.Key,matte)>=30)
            .OrderByDescending(p=>Distance(p.Key,matte)).ThenByDescending(p=>p.Value.Count))
        {
            int d=Distance(pair.Key,matte), idx=groups.FindIndex(g=>Coverage(pair.Key,g.Sample.Color,matte,out _));
            double score=(double)pair.Value.Count*d*d;
            if(idx>=0)
            {
                var old=groups[idx];groups[idx]=(old.Sample,old.D,old.Score+score);
            }
            else if(groups.Count<64) groups.Add((new Ink(pair.Value.X,pair.Value.Y,pair.Key),d,score));
        }
        var best=groups.OrderByDescending(g=>g.Score).Take(4).ToArray();
        bool confident=best.Length>=1 && (best.Length==1 || best[1].Score<best[0].Score*.15);
        return new InkChoices(matte,best.Select(g=>g.Sample).ToArray(),confident);
    }
}
