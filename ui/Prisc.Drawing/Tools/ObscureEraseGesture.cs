using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing.Tools
{
    // One logical effect (an operation can live on several images). Legacy effects
    // without an OperationId are identified by their actual image + position only
    // for the active tool session; Undo/Redo exits a pinned scope before changing it.
    internal sealed record ObscureEraseTarget(GraphicImage Image,int Index,string OperationId)
    {
        internal static ObscureEraseTarget At(GraphicImage image,int index) =>
            new(image,index,image.ObscuredShapes[index].OperationId);
        internal bool Matches(GraphicImage img,int index,GraphicImage.ObscuredShape shape) =>
            OperationId!=null ? shape.OperationId==OperationId :
            ReferenceEquals(Image,img)&&Index==index;
        internal bool IsAvailable(DrawingCanvas canvas)
        {
            if(!canvas.GraphicsList.Contains(Image) || Image.Hidden || Image.Editing ||
                Image.ObscuredShapes is not {Length:>0} shapes) return false;
            // The chosen member's own lock is authoritative, even if another member
            // with the same operation id happens to be unlocked.
            return Index>=0 && Index<shapes.Length && shapes[Index].OperationId==OperationId && !shapes[Index].Locked;
        }
    }

    /// <summary>Temporary preview of effect-local holes in the existing eraser gesture.
    /// Baselines are immutable; the whole pointer path replaces the one provisional stroke,
    /// never adds one stroke per mouse move. The outer ToolEraser commits one combined
    /// history step for these masks and ordinary overlays.</summary>
    internal sealed class ObscureEraseGesture
    {
        private sealed record Saved(GraphicImage.ObscuredShape[] Original,GraphicImage.ObscuredShape[] Preview,
            HashSet<int> Touched);
        private readonly ObscureEraseTarget _target; // null = explicit all-overlays mode
        private readonly Dictionary<GraphicImage,Saved> _saved=new();
        private readonly HashSet<GraphicImage> _invalidated=new();

        internal ObscureEraseGesture(ObscureEraseTarget target=null)=>_target=target;

        internal void Update(DrawingCanvas canvas,IReadOnlyList<Point> points,double width,bool square)
        {
            if(points.Count==0 || (_target!=null && !_target.IsAvailable(canvas)))return;
            var a=points.Count>1?points[^2]:points[^1];var b=points[^1];
            foreach(var img in canvas.GraphicsList.OfType<GraphicImage>())
            {
                if(_invalidated.Contains(img) || img.Hidden || img.Editing ||
                    img.OpacityPercent<=0 || img.ObscuredShapes is not {Length:>0} current)continue;
                _saved.TryGetValue(img,out var saved);
                if(saved!=null && !ReferenceEquals(saved.Preview,current))
                {
                    // A concurrent property action replaced our preview. Roll back only
                    // our own stroke references, not the unrelated external change.
                    RestoreOwned(img,saved);
                    _saved.Remove(img);_invalidated.Add(img);
                    continue;
                }
                var baseline=saved?.Original??current;
                var touched=saved?.Touched??new HashSet<int>();
                GraphicImage.ObscuredShape[] preview=null;
                for(int i=0;i<baseline.Length;i++)
                {
                    var shape=baseline[i];
                    if(shape.Locked || (_target!=null && !_target.Matches(img,i,shape)))continue;
                    if(!touched.Contains(i))
                    {
                        // Reject a completely transparent region of an inserted bitmap,
                        // outside a crop, an old hole, and the empty part of a polygon.
                        // Alpha is actual rendered image alpha inside the effect, not
                        // the color difference between blur and a flat original.
                        if(!ObscureEraseMask.TryAppend(img,shape,a==b?[a]:[a,b],width,square,out _) ||
                           !EraseCoverage.TouchesEffect(img,baseline,i,a,b,width,square))continue;
                        touched.Add(i);
                    }
                    if(ObscureEraseMask.TryAppend(img,shape,points,width,square,out var next))
                    {
                        preview??=baseline.ToArray();
                        preview[i]=next;
                    }
                }
                if(preview!=null)
                {
                    img.ObscuredShapes=preview;
                    _saved[img]=new Saved(baseline,preview,touched);
                }
            }
        }

        private static void RestoreOwned(GraphicImage img,Saved saved)
        {
            var current=img.ObscuredShapes;
            if(ReferenceEquals(current,saved.Preview)){img.ObscuredShapes=saved.Original;return;}
            if(current==null)return;
            GraphicImage.ObscuredShape[] next=null;
            // Each provisional EraseStrokes array is unique; reference equality means
            // this is still our owned change even if another property was updated.
            for(int i=0;i<current.Length;i++)
                foreach(var k in saved.Touched)
                    if(saved.Preview[k].EraseStrokes!=null &&
                        ReferenceEquals(current[i].EraseStrokes,saved.Preview[k].EraseStrokes))
                    {
                        next??=current.ToArray();
                        next[i]=next[i] with {EraseStrokes=saved.Original[k].EraseStrokes};
                        break;
                    }
            if(next!=null)img.ObscuredShapes=next;
        }

        internal bool Finish(DrawingCanvas canvas,bool commit)
        {
            bool changed=false;
            foreach(var (img,saved) in _saved)
            {
                // Incomplete or invalidated gestures restore only their own preview.
                if(!canvas.GraphicsList.Contains(img) || !commit || img.Hidden || img.Editing || img.OpacityPercent<=0 ||
                    !ReferenceEquals(img.ObscuredShapes,saved.Preview) ||
                    saved.Touched.Any(i=>saved.Preview[i].Locked))
                    RestoreOwned(img,saved);
                else changed|=saved.Touched.Count>0;
            }
            _saved.Clear();_invalidated.Clear();
            return changed;
        }
    }
}
