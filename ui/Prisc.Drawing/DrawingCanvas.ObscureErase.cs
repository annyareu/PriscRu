using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing;

public partial class DrawingCanvas
{
    /// <summary>Commit one completed gesture to an explicitly chosen effect. If requested,
    /// apply it to the other visible, unlocked records of that same logical operation.
    /// Returned count is changed effect records, not images. Original pixels, object identity,
    /// and all unrelated effects are untouched. For future live preview, the internal
    /// ObscureEraseMask.TryAppend is the pure preparation step.</summary>
    public int EraseObscureStroke(GraphicImage image, int effectIndex,
        IReadOnlyList<Point> points, double width, bool square = false, bool sameOperation = false)
    {
        if (image==null || !GraphicsList.Contains(image) ||
            effectIndex<0 || effectIndex>= (image.ObscuredShapes?.Length??0)) return 0;
        var chosen=image.ObscuredShapes[effectIndex];
        if(image.Hidden || chosen.Locked) return 0;
        return CommitObscureErasure(points,width,square,(img,index,shape)=>
            (ReferenceEquals(image,img) && effectIndex==index) ||
            (sameOperation && chosen.OperationId!=null && shape.OperationId==chosen.OperationId));
    }

    /// <summary>Explicit all-overlays eraser mode: subtract the same gesture from every
    /// genuinely touched effect. Each mask remains an independent operation; empty/locked/
    /// hidden masks produce no change. Caller chooses this scope, never an implicit fallback.</summary>
    public int EraseAllObscureStrokes(IReadOnlyList<Point> points,double width,bool square=false)
        => CommitObscureErasure(points,width,square,(_,_,_)=>true);

    private int CommitObscureErasure(IReadOnlyList<Point> points,double width,bool square,
        Func<GraphicImage,int,GraphicImage.ObscuredShape,bool> target)
    {
        // This is a completed-gesture API, independent of the UI. Integration with
        // ToolEraser should prepare masks inside its existing preview/commit transaction.
        if (IsTextEditing || IsToolDragActive) return 0;
        var changes=new List<(GraphicImage Image,GraphicImage.ObscuredShape[] Shapes)>();
        int changed=0;
        foreach(var img in GraphicsList.OfType<GraphicImage>())
        {
            if(img.Hidden || img.Editing || img.ObscuredShapes is not {Length:>0} shapes) continue;
            GraphicImage.ObscuredShape[] next=null;
            for(int i=0;i<shapes.Length;i++)
                if(target(img,i,shapes[i]) && ObscureEraseMask.TryAppend(img,shapes[i],points,width,square,out var s))
                {
                    next??=shapes.ToArray();next[i]=s;changed++;
                }
            if(next!=null) changes.Add((img,next));
        }
        // Validate/prepare all targets first: a failed preparation cannot leave a
        // previously visited image half-erased.
        foreach(var (image,shapes) in changes) image.ObscuredShapes=shapes;
        if(changed>0) AddCommandToHistory(false);
        return changed;
    }
}
