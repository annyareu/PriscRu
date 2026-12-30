using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Input;
using Prisc.Drawing.Tools;
using Prisc.Drawing.Rendering;

namespace Prisc.Drawing.Graphics
{
    /// <summary>
    /// Selection chrome for an embedded redaction. Its data belongs to the source image, so
    /// individual bitmap copies and older viewers still get their concealed pixels, not a
    /// separate optional visible layer. A GraphicSelectionRectangle is omitted from file,
    /// clipboard and undo snapshots by the existing collection/history implementation.
    /// </summary>
    [GraphicDesc("Obscure", Skills = Skill.ObscureMode | Skill.BlurRadius | Skill.BlurFeather)]
    internal sealed class GraphicObscureHandle : GraphicSelectionRectangle
    {
        private readonly DrawingCanvas _canvas;
        private readonly GraphicImage _image;
        private readonly int _index;
        private readonly string _operationId;
        private bool _editingTransform;

        internal GraphicObscureHandle(DrawingCanvas canvas, GraphicImage image, int index)
            : base(BoundsOf(canvas, image, index))
        {
            _canvas = canvas;
            _image = image;
            _index = index;
            _operationId = image.ObscuredShapes[index].OperationId;
            IsSelected = true;
        }

        internal ObscureEraseTarget EraserTarget => new(_image,_index,_operationId);

        internal bool Matches(GraphicImage image, int index)
            => index >= 0 && index < image.ObscuredShapes.Length &&
                (_operationId != null ? image.ObscuredShapes[index].OperationId == _operationId
                                      : ReferenceEquals(image, _image) && index == _index);

        private static IEnumerable<(GraphicImage Image, int Index)> TargetsOf(
            DrawingCanvas canvas, GraphicImage image, int index, string id)
        {
            if (id == null)
            {
                if (canvas.GraphicsList.Contains(image) && index >= 0 && index < image.ObscuredShapes.Length)
                    yield return (image, index);
                yield break;
            }
            foreach (var img in canvas.GraphicsList.OfType<GraphicImage>())
                for (int i = 0; i < (img.ObscuredShapes?.Length ?? 0); i++)
                    if (img.ObscuredShapes[i].OperationId == id)
                        yield return (img, i);
        }

        private (GraphicImage Image, int Index)[] Targets()
            => TargetsOf(_canvas, _image, _index, _operationId).ToArray();

        private static Rect BoundsOf(DrawingCanvas canvas, GraphicImage image, int index)
        {
            var id = image.ObscuredShapes[index].OperationId;
            var pts = TargetsOf(canvas, image, index, id).SelectMany(t =>
                GraphicImage.ShapePoints(t.Image.ObscuredShapes[t.Index]).Select(t.Image.ObscureToCanvas)).ToArray();
            return new Rect(pts.Min(p => p.X), pts.Min(p => p.Y),
                Math.Max(1, pts.Max(p => p.X) - pts.Min(p => p.X)),
                Math.Max(1, pts.Max(p => p.Y) - pts.Min(p => p.Y)));
        }

        private GraphicImage.ObscuredShape Current => _image != null && _index >= 0 && _index < _image.ObscuredShapes.Length
            ? _image.ObscuredShapes[_index] : default;

        public override bool Locked
        {
            get => Current.Locked;
            set
            {
                if (_image == null || value == Locked) return;
                Apply((img, shape) => shape with { Locked = value });
                OnPropertyChanged(nameof(Locked));
            }
        }

        public double BlurRadius
        {
            get => Current.BlurRadius;
            set
            {
                if (Locked || !double.IsFinite(value)) return;
                value = Math.Max(1, value);
                if (value == BlurRadius) return;
                Apply((img, shape) => shape with { BlurRadius = value });
                OnPropertyChanged(nameof(BlurRadius));
            }
        }

        public double BlurFeatherPercent
        {
            get => BlurFeather.Normalize(Current.FeatherPercent);
            set
            {
                if (Locked || Current.Mode != ObscureMode.Blur || !double.IsFinite(value)) return;
                value = BlurFeather.Normalize(value);
                if (value == BlurFeatherPercent) return;
                Apply((img, shape) => shape with { FeatherPercent = value });
                OnPropertyChanged(nameof(BlurFeatherPercent));
            }
        }

        public ObscureMode ObscureMode
        {
            get => Current.Mode;
            set
            {
                if (Locked || value == ObscureMode || !Enum.IsDefined(value)) return;
                Apply((img, shape) => shape with { Mode = value });
                OnPropertyChanged(nameof(ObscureMode));
            }
        }

        private void Apply(Func<GraphicImage, GraphicImage.ObscuredShape, GraphicImage.ObscuredShape> transform)
        {
            foreach (var group in Targets().GroupBy(t => t.Image))
            {
                var img = group.Key;
                var next = img.ObscuredShapes.ToArray();
                foreach (var t in group)
                    next[t.Index] = transform(img, next[t.Index]);
                img.ObscuredShapes = next;
            }
        }

        private bool ApplyGeometry((GraphicImage Image, int Index, GraphicImage.ObscuredShape Original,
            Point[] Points, Func<Point,Point> Map)[] edits)
        {
            if (edits.Any(e => e.Points.Any(p => !Double.IsFinite(p.X) || !Double.IsFinite(p.Y)) ||
                (GraphicImage.HasPolygon(e.Original) && !RegionShape.TryPolygon(e.Points, out _, 1e-12)))) return false;
            // Derive BOTH the outer shape and its holes from the same immutable
            // transform snapshot. A move, rotation or resize cannot leave the holes behind.
            var replacements=new List<(GraphicImage Image,int Index,GraphicImage.ObscuredShape Shape)>();
            foreach(var e in edits)
            {
                if(!ObscureEraseMask.TryTransform(e.Original.EraseStrokes,e.Map,out var holes)) return false;
                replacements.Add((e.Image,e.Index,GraphicImage.WithShapePoints(e.Original,e.Points) with {EraseStrokes=holes}));
            }
            foreach (var group in replacements.GroupBy(t => t.Image))
            {
                var shapes = group.Key.ObscuredShapes.ToArray();
                foreach (var e in group) shapes[e.Index]=e.Shape;
                if (!shapes.SequenceEqual(group.Key.ObscuredShapes)) group.Key.ObscuredShapes=shapes;
            }
            return true;
        }

        private bool Transform(Func<Point, Point> map)
        {
            var edits = Targets().Select(t =>
            {
                var img = t.Image;
                var original=img.ObscuredShapes[t.Index];
                Point Next(Point p) => img.CanvasToObscure(map(img.ObscureToCanvas(p)));
                return (Image:img,t.Index,Original:original,Points:GraphicImage.ShapePoints(original).Select(Next).ToArray(),
                    Map:(Func<Point,Point>)Next);
            }).ToArray();
            return ApplyGeometry(edits);
        }

        internal void RemoveEffect()
        {
            foreach (var group in Targets().GroupBy(t => t.Image))
            {
                var selected = group.Select(t => t.Index).ToHashSet();
                group.Key.ObscuredShapes = group.Key.ObscuredShapes.Where((_, i) => !selected.Contains(i)).ToArray();
            }
        }

        // A normal single-click keeps the existing eight handles. Double-click activates
        // the same rotation/resize chrome as the editor's other rectangular objects.
        // This is transient; the persisted quad itself is the only geometry authority.
        internal override int HandleCount => _editingTransform ? 9 : 8;

        internal bool IsTransformEditing => _editingTransform;

        internal override void Activate(DrawingCanvas canvas)
        {
            if (_editingTransform || Locked || !ReferenceEquals(canvas, _canvas)) return;
            var primary = GraphicImage.ShapePoints(Current).Select(_image.ObscureToCanvas).ToArray();
            var axis = new Vector(primary[1].X-primary[0].X, primary[1].Y-primary[0].Y);
            if (!Double.IsFinite(axis.Length) || axis.Length < 1e-8) return;
            var angle = Math.Atan2(axis.Y,axis.X) * 180 / Math.PI;
            var origin = new EditFrame(primary[0], angle, 1, 1);
            var points = Targets().SelectMany(t => GraphicImage.ShapePoints(t.Image.ObscuredShapes[t.Index])
                .Select(t.Image.ObscureToCanvas)).Select(origin.ToLocal).ToArray();
            if (points.Length == 0 || points.Any(p => !Double.IsFinite(p.X) || !Double.IsFinite(p.Y))) return;
            var left = points.Min(p => p.X); var right = points.Max(p => p.X);
            var top = points.Min(p => p.Y); var bottom = points.Max(p => p.Y);
            if (right-left < 1e-8 || bottom-top < 1e-8) return;
            _editingTransform = true;
            SetFrame(new EditFrame(origin.ToWorld(new Point((left+right)/2,(top+bottom)/2)),
                angle, Math.Max(1,right-left), Math.Max(1,bottom-top)));
            // Entering an editor is a pure selection/chrome change, not a document edit.
            OnPropertyChanged();
        }

        internal readonly record struct EditFrame(Point Center, double Angle, double Width, double Height)
        {
            internal Point ToWorld(Point local)
            {
                double r=Angle*Math.PI/180, c=Math.Cos(r), s=Math.Sin(r);
                return Center+new Vector(local.X*c-local.Y*s,local.X*s+local.Y*c);
            }

            internal Point ToLocal(Point world)
            {
                double r=Angle*Math.PI/180, c=Math.Cos(r), s=Math.Sin(r);
                var d=world-Center;
                return new Point(d.X*c+d.Y*s,-d.X*s+d.Y*c);
            }
        }

        private EditFrame ActiveFrame => new(CenterOfRotation, Angle, Right-Left, Bottom-Top);
        private void SetFrame(EditFrame frame)
        {
            Left=frame.Center.X-frame.Width/2; Right=frame.Center.X+frame.Width/2;
            Top=frame.Center.Y-frame.Height/2; Bottom=frame.Center.Y+frame.Height/2;
            CenterOfRotation=frame.Center;
            Angle=frame.Angle;
        }

        internal sealed record TransformDrag(int Handle, EditFrame Frame, Vector PressOffset,
            (GraphicImage Image,int Index,GraphicImage.ObscuredShape Shape)[] Original);

        internal TransformDrag BeginTransform(int handle, Point pointer, DpiScale dpi)
        {
            if (!_editingTransform || Locked || handle is <1 or >9) return null;
            var grab=ApplyRotation(GetHandle(handle,dpi));
            return new TransformDrag(handle, ActiveFrame, new Vector(pointer.X-grab.X,pointer.Y-grab.Y),
                Targets().Select(t=>(t.Image,t.Index,t.Image.ObscuredShapes[t.Index])).ToArray());
        }

        // All drag samples derive from one immutable snapshot. The opposite resize anchor
        // stays fixed, repeated pointer samples are idempotent, and returning to the grab
        // restores the exact original points instead of accumulating round-trip drift.
        internal void MoveTransformTo(Point pointer, TransformDrag drag, KeyModifiers modifiers)
        {
            if (!_editingTransform || Locked || drag == null) return;
            var start=drag.Frame;
            var p=pointer-drag.PressOffset;
            if (!Double.IsFinite(p.X) || !Double.IsFinite(p.Y)) return;

            EditFrame next;
            if (drag.Handle==9)
            {
                var d=new Vector(p.X-start.Center.X,p.Y-start.Center.Y);
                if (d.Length<1) return;
                double angle=Math.Atan2(d.Y,d.X)*180/Math.PI;
                // The original rectangle tracker lies along the frame's positive X axis.
                if (Math.Abs(Math.IEEERemainder(angle-start.Angle,360))<1e-9)
                    angle=start.Angle;
                next=start with { Angle=angle };
            }
            else
            {
                var local=start.ToLocal(p);
                double l=-start.Width/2,r=start.Width/2,t=-start.Height/2,b=start.Height/2;
                bool west=drag.Handle is 1 or 7 or 8, east=drag.Handle is 3 or 4 or 5;
                bool north=drag.Handle is 1 or 2 or 3, south=drag.Handle is 5 or 6 or 7;
                if (west) local=new Point(Math.Min(local.X,r-1),local.Y);
                if (east) local=new Point(Math.Max(local.X,l+1),local.Y);
                if (north) local=new Point(local.X,Math.Min(local.Y,b-1));
                if (south) local=new Point(local.X,Math.Max(local.Y,t+1));
                if (drag.Handle is 1 or 3 or 5 or 7 && (modifiers & KeyModifiers.Shift)!=0)
                {
                    var anchor=new Point(west?r:l,north?b:t);
                    local=ToolPointer.GetAspectLockedCorner(anchor,local,start.Width/start.Height,drag.Handle);
                }
                if (west) l=local.X; if (east) r=local.X;
                if (north) t=local.Y; if (south) b=local.Y;
                if (Math.Abs(l+start.Width/2)<1e-9 && Math.Abs(r-start.Width/2)<1e-9 &&
                    Math.Abs(t+start.Height/2)<1e-9 && Math.Abs(b-start.Height/2)<1e-9)
                    next=start;
                else next=new EditFrame(start.ToWorld(new Point((l+r)/2,(t+b)/2)),start.Angle,r-l,b-t);
            }
            if (!Double.IsFinite(next.Width) || !Double.IsFinite(next.Height) ||
                !Double.IsFinite(next.Center.X) || !Double.IsFinite(next.Center.Y) ||
                next.Width<1 || next.Height<1) return;
            Point Map(Point world)
            {
                if (next==start) return world;
                var local=start.ToLocal(world);
                return next.ToWorld(new Point(local.X*next.Width/start.Width,local.Y*next.Height/start.Height));
            }

            // Validate every member still belongs to this operation, before mutating any.
            if (drag.Original.Any(t=>!_canvas.GraphicsList.Contains(t.Image) ||
                !Matches(t.Image,t.Index) || t.Image.ObscuredShapes[t.Index].Locked)) return;
            var main=drag.Original.FirstOrDefault(t=>ReferenceEquals(t.Image,_image)&&t.Index==_index);
            if (main.Image==null || !RemainsVisible(main.Shape,Map)) return;
            // Prepare every source-space quad first. Invalid geometry in one image may
            // not leave another member of the same operation partially transformed.
            var edits = drag.Original.Select(original =>
            {
                var img=original.Image;
                Point Next(Point q)=>next==start?q:img.CanvasToObscure(Map(img.ObscureToCanvas(q)));
                var pts=GraphicImage.ShapePoints(original.Shape).Select(Next).ToArray();
                return (Image:img,original.Index,Original:original.Shape,Points:pts,Map:(Func<Point,Point>)Next);
            }).ToArray();
            if (!ApplyGeometry(edits)) return;
            SetFrame(next);
        }


        private bool RemainsVisible(Func<Point, Point> map) => RemainsVisible(Current,map);

        private bool RemainsVisible(GraphicImage.ObscuredShape shape, Func<Point, Point> map)
        {
            var r = _image.UnrotatedBounds;
            var corners = new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft }.Select(_image.ApplyRotation).ToArray();
            return GraphicImage.ShapesOverlap(GraphicImage.ShapePoints(shape).Select(_image.ObscureToCanvas).Select(map).ToArray(), corners, GraphicImage.HasPolygon(shape));
        }

        internal override void Move(double dx, double dy)
        {
            // Selection clicks can include a same-position PointerMoved event. Do not
            // round-trip source points through floating-point transforms for a no-op.
            if (Locked || !Double.IsFinite(dx) || !Double.IsFinite(dy) ||
                (Math.Abs(dx)<1e-8 && Math.Abs(dy)<1e-8) ||
                !RemainsVisible(p => p + new Vector(dx, dy))) return;
            if (Transform(p => p + new Vector(dx, dy))) base.Move(dx, dy);
        }

        internal override void MoveHandleTo(Point point, int handleNumber)
        {
            if (Locked) return;
            // Keep at least one pixel and a non-inverted affine transform. A redaction must
            // not disappear from the image due to dragging a handle through its opposite edge.
            var bounds = UnrotatedBounds;
            var x = handleNumber is 1 or 7 or 8 ? Math.Min(point.X, Right - 1)
                  : handleNumber is 3 or 4 or 5 ? Math.Max(point.X, Left + 1) : point.X;
            var y = handleNumber is 1 or 2 or 3 ? Math.Min(point.Y, Bottom - 1)
                  : handleNumber is 5 or 6 or 7 ? Math.Max(point.Y, Top + 1) : point.Y;
            base.MoveHandleTo(new Point(x, y), handleNumber);
            var next = UnrotatedBounds;
            if (bounds.Width > 0 && bounds.Height > 0 && next != bounds)
            {
                Point Map(Point p) => new Point(next.Left + (p.X - bounds.Left) * next.Width / bounds.Width,
                                               next.Top + (p.Y - bounds.Top) * next.Height / bounds.Height);
                if (!RemainsVisible(Map) || !Transform(Map))
                { Left = bounds.Left; Right = bounds.Right; Top = bounds.Top; Bottom = bounds.Bottom; }
            }
        }

        internal override void Draw(DrawingContext ctx, DpiScale uiscale)
        {
            if (!IsSelected || Locked) return; // common renderer draws locked selection chrome
            if (!_editingTransform)
            {
                base.Draw(ctx, uiscale);
                DrawTrackers(ctx, uiscale);
                return;
            }
            using (ctx.PushTransform(MatrixHelper.Rotation(Angle,CenterOfRotation)))
            {
                // Same dashed marquee and existing author rotation tracker, oriented with the
                // real selection frame instead of drawing an axis-aligned bounding box.
                var lineWidth=uiscale.DpiScaleX;
                var rect=new Rect(Left,Top,Right-Left,Bottom-Top);
                ctx.DrawRectangle(null,RenderResources.GetPen(Colors.White,lineWidth),rect);
                ctx.DrawRectangle(null,RenderResources.GetPen(Colors.Black,lineWidth,RenderResources.Dash4x4),rect);
                DrawTrackers(ctx,uiscale);
            }
        }
    }
}
