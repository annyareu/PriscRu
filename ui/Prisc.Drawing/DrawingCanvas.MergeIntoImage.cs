using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.Rendering;
using SkiaSharp;

namespace Prisc.Drawing;

public enum ImageMergeBlock
{
    None, SelectObject, NoSource, LockedObject, SourceEdit, SourceTransform, OutsideSource,
    LayerOrder, CursorOverlap, ProtectedSource, VisualConflict
}

public partial class DrawingCanvas
{
    private readonly record struct MergePlan(GraphicBase Overlay, Rect SourceBounds, PixelRect Crop, Rect Affected);

    public ImageMergeBlock CheckMergeIntoImage(GraphicImage source)
        => GetMergePlan(source, out _);

    private ImageMergeBlock GetMergePlan(GraphicImage source, out MergePlan plan)
    {
        plan = default;
        var selected = GraphicsList.SelectedItems;
        if (IsOverlayMode || selected.Length != 1 || selected[0] == source ||
            selected[0] is GraphicSelectionRectangle or GraphicFilledRectangle { IsRegionCover: true })
            return ImageMergeBlock.SelectObject;

        var overlay = selected[0];
        if (overlay.Hidden || overlay.Locked)
            return ImageMergeBlock.LockedObject;
        if (source == null || !GraphicsList.Contains(source) || source.Hidden || !File.Exists(source.BitmapFilePath))
            return ImageMergeBlock.NoSource;
        if (IsToolDragActive || IsTextEditing || ImageRegionReady || source.Editing || overlay is GraphicImage { Editing: true })
            return ImageMergeBlock.SourceEdit;
        // A source mask belongs to the underlying image and must remain an independently
        // editable operation. Baking the chosen overlay under that mask changes the result.
        if (source.HasEraseMask)
            return ImageMergeBlock.ProtectedSource;

        int baseIndex = GraphicsList.IndexOf(source), overlayIndex = GraphicsList.IndexOf(overlay);
        if (overlayIndex <= baseIndex)
            return ImageMergeBlock.LayerOrder;

        Rect sourceBounds = source.UnrotatedBounds;
        var crop = source.Crop;
        int pixelWidth, pixelHeight;
        try
        {
            pixelWidth = source.BitmapPixelWidth;
            pixelHeight = source.BitmapPixelHeight;
        }
        catch
        {
            return ImageMergeBlock.NoSource;
        }
        if (crop.Width == 0 || crop.Height == 0) crop = new PixelRect(0, 0, pixelWidth, pixelHeight);
        // Keep the crop and all source pixels outside it editable. A stretched/rotated or
        // partially transparent base cannot absorb sharp vector ink in native coordinates
        // without changing its appearance or its editable transform/opacity.
        if (source.Angle != 0 || source.FlipX != 1 || source.FlipY != 1 ||
            source.OpacityPercent != 100 || source.FrameWidth > 0 || source.FrameGlow > 0 || source.DropShadowEffect ||
            sourceBounds.Width != crop.Width || sourceBounds.Height != crop.Height ||
            crop.X < 0 || crop.Y < 0 || crop.Right > pixelWidth || crop.Bottom > pixelHeight ||
            pixelWidth > 16384 || pixelHeight > 16384 || (long)pixelWidth * pixelHeight > 64L * 1024 * 1024)
            return ImageMergeBlock.SourceTransform;

        if (!sourceBounds.Contains(overlay.Bounds))
            return ImageMergeBlock.OutsideSource;

        Rect artwork = Outward(GraphicsList.ContentBounds);
        if (artwork.Width > 16384 || artwork.Height > 16384 || artwork.Width * artwork.Height > 64L * 1024 * 1024)
            return ImageMergeBlock.SourceTransform;
        var affected = Outward(PaintedBounds(overlay)).Intersect(artwork);
        // Shadows outside the original canvas export are already clipped. A shadow still
        // visible outside the source (because another object widened the canvas) cannot
        // become part of it without expanding the source or moving the other objects.
        if (!sourceBounds.Contains(affected) || affected.Width < 1 || affected.Height < 1)
            return ImageMergeBlock.OutsideSource;

        // The captured window may have rounded corners. Keep that editable clipping
        // intact when the selected pixels are wholly inside the opaque portion of its
        // rounded crop. Do not silently crop an overlay that reaches into a corner.
        double radius = source.DrawnCornerRadius(sourceBounds, crop.ToRect());
        if (radius > 0 && !InsideRoundedCrop(sourceBounds, affected, radius))
            return ImageMergeBlock.OutsideSource;

        // Preserve independent existing obscures when they are away from the selected
        // overlay. The proposed source keeps these records verbatim; verify the whole image
        // below since blur/mosaic cache generation can sample across the affected rectangle.
        if (source.ObscuredShapes is { Length: > 0 } shapes)
        {
            foreach (var shape in shapes)
            {
                var corners = GraphicImage.ShapePoints(shape).Select(source.ObscureToCanvas).ToArray();
                var mask = new Rect(new Point(corners.Min(p => p.X), corners.Min(p => p.Y)),
                    new Point(corners.Max(p => p.X), corners.Max(p => p.Y)));
                if (mask.Inflate(2).Intersects(affected))
                    return ImageMergeBlock.ProtectedSource;
            }
        }

        for (int i = baseIndex + 1; i < overlayIndex; i++)
        {
            var between = GraphicsList[i];
            // Hidden layers can be shown later; do not make a concealed overlap change
            // stacking order just because it happened not to render when merging.
            if (between is not GraphicSelectionRectangle &&
                PaintedBounds(between).Intersects(affected))
                return ImageMergeBlock.LayerOrder;
        }

        // The cursor may be shown later. A merged overlay must not move underneath it
        // just because the user had temporarily hidden the cursor.
        if (source.HasCursor)
        {
            var cursor = source.CursorPosition.ToRect().Translate(
                new Vector(sourceBounds.X - crop.X, sourceBounds.Y - crop.Y));
            if (cursor.Intersects(affected))
                return ImageMergeBlock.CursorOverlap;
        }
        plan = new MergePlan(overlay, sourceBounds, crop, affected);
        return ImageMergeBlock.None;
    }

    private static bool InsideRoundedCrop(Rect source, Rect affected, double radius)
    {
        bool Inside(Point p)
        {
            double cx = Math.Clamp(p.X, source.Left + radius, source.Right - radius);
            double cy = Math.Clamp(p.Y, source.Top + radius, source.Bottom - radius);
            // One pixel of slack avoids antialiasing ambiguity at the rounded edge.
            return Math.Pow(p.X - cx, 2) + Math.Pow(p.Y - cy, 2) <= Math.Pow(Math.Max(0, radius - 1), 2);
        }
        return Inside(affected.TopLeft) && Inside(affected.TopRight) &&
            Inside(affected.BottomLeft) && Inside(affected.BottomRight);
    }

    private static Rect Outward(Rect r)
    {
        double left = Math.Floor(r.Left), top = Math.Floor(r.Top);
        return new Rect(left, top, Math.Ceiling(r.Right) - left, Math.Ceiling(r.Bottom) - top);
    }

    private static Rect PaintedBounds(GraphicBase graphic)
        => graphic.Bounds.Inflate(graphic.DropShadowEffect
            ? SceneRenderer.ShadowPad(graphic.LineWidth, graphic.ShadowRadius) + 2
            : Math.Max(2, graphic.LineWidth + 2));

    /// <summary>Absorb exactly one selected overlay into the identified session source.
    /// The original file and native crop/geometry remain untouched; new pixels live in a
    /// separate asset retained by document history. No other objects are flattened.</summary>
    public ImageMergeBlock MergeIntoImage(GraphicImage source, string destination)
    {
        var blocked = GetMergePlan(source, out var plan);
        if (blocked != ImageMergeBlock.None)
            return blocked;

        // A transient source replica excludes the cursor while generating the new working
        // bitmap; the actual source graphic retains that independent cursor data.
        var raw = new GraphicImage(source.BitmapFilePath, plan.SourceBounds, source.Crop);
        using var patch = GraphicCollection.DrawGraphicsRegionToBitmap(
            new GraphicBase[] { raw, plan.Overlay }, plan.Affected, null);

        // Draw the native full bitmap and replace ONLY the affected pixel rectangle.
        // Src rather than SrcOver matters for transparent pixels: no double composition.
        using var full = new RenderTargetBitmap(raw.ImageSource.PixelSize, new Vector(96, 96));
        using (var ctx = full.CreateDrawingContext())
        {
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                ctx.DrawImage(raw.ImageSource, new Rect(raw.ImageSource.Size));
                var target = new Rect(plan.Affected.X - plan.SourceBounds.X + plan.Crop.X,
                    plan.Affected.Y - plan.SourceBounds.Y + plan.Crop.Y,
                    plan.Affected.Width, plan.Affected.Height);
                using (ctx.PushRenderOptions(new RenderOptions
                {
                    BitmapBlendingMode = BitmapBlendingMode.Source,
                    BitmapInterpolationMode = BitmapInterpolationMode.None
                }))
                    ctx.DrawImage(patch, target);
            }
        }

        bool created = false;
        try
        {
            using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                full.Save(stream, PngBitmapEncoderOptions.Default);
            }

            // Prove the current pixels match the proposed scene before touching live state.
            // Highlighter uses multiply/screen and translucent images may blend differently
            // against lower layers. Reject only a genuinely different composite, never silently
            // flatten another object to compensate. One premultiplied channel LSB is allowed
            // for the PNG encoding/reload round trip.
            var replacement = new GraphicImage(destination, plan.SourceBounds, source.Crop,
                cursorFilePath: source.CursorFilePath, cursorPosition: source.CursorPosition,
                cursorVisible: source.CursorVisible) { ObscuredShapes = source.ObscuredShapes, CornerRadius = source.CornerRadius };
            var proposed = GraphicsList.Where(g => g != plan.Overlay)
                .Select(g => g == source ? replacement : g).ToArray();
            var background = new ImmutableSolidColorBrush(ArtworkBackground);
            var verifyBounds = Outward(GraphicsList.ContentBounds);
            // Real bitmap alpha is independent of the image object's opacity setting.
            // Verify transparent output too, so changing canvas background cannot reveal a
            // different composite. A marker is backdrop-dependent even on translucent
            // artwork; check both extrema as well before absorbing its blend result.
            if (!MatchingScenePixels(proposed, null, verifyBounds) ||
                (ArtworkBackground.A != 0 && !MatchingScenePixels(proposed, background, verifyBounds)) ||
                (plan.Overlay is GraphicHighlighter &&
                    (!MatchingScenePixels(proposed, Brushes.Black, verifyBounds) ||
                     !MatchingScenePixels(proposed, Brushes.White, verifyBounds))))
            {
                File.Delete(destination);
                return ImageMergeBlock.VisualConflict;
            }
        }
        catch
        {
            if (created)
            {
                try { File.Delete(destination); } catch { }
            }
            throw;
        }

        // Pending text/drag were ruled out. Keep the same GraphicImage identity and transient
        // lock preference, so Undo/Redo only switches its immutable asset and restored overlay.
        UnselectAll();
        source.BitmapFilePath = destination;
        GraphicsList.Remove(plan.Overlay);
        AddCommandToHistory(false);
        return ImageMergeBlock.None;
    }

    private bool MatchingScenePixels(GraphicBase[] proposed, IBrush background, Rect bounds)
    {
        // Check the whole exported scene, not just the predicted affected rectangle: rounded
        // image corners, shadows and prior editable effects must all stay unchanged. Bound
        // validation memory for large captures by rendering identical pixel-aligned strips.
        int maxRows = Math.Max(1, (8 * 1024 * 1024) / (int)bounds.Width);
        for (double y = bounds.Top; y < bounds.Bottom; y += maxRows)
        {
            var strip = new Rect(bounds.Left, y, bounds.Width, Math.Min(maxRows, bounds.Bottom - y));
            using var before = GraphicsList.DrawGraphicsRegionToBitmap(strip, background);
            using var after = GraphicCollection.DrawGraphicsRegionToBitmap(proposed, strip, background);
            if (!MatchingPixels(before, after))
                return false;
        }
        return true;
    }

    private static bool MatchingPixels(Bitmap a, Bitmap b)
    {
        using var sa = new MemoryStream();
        using var sb = new MemoryStream();
        a.Save(sa, PngBitmapEncoderOptions.Default);
        b.Save(sb, PngBitmapEncoderOptions.Default);
        sa.Position = 0;
        sb.Position = 0;
        using var aa = SKBitmap.Decode(sa);
        using var bb = SKBitmap.Decode(sb);
        if (aa == null || bb == null || aa.Width != bb.Width || aa.Height != bb.Height) return false;
        var pa = aa.Pixels;
        var pb = bb.Pixels;
        static int Premul(byte c, byte alpha) => (c * alpha + 127) / 255;
        for (int i = 0; i < pa.Length; i++)
        {
            var x = pa[i]; var y = pb[i];
            if (Math.Abs(x.Alpha - y.Alpha) > 1 ||
                Math.Abs(Premul(x.Red, x.Alpha) - Premul(y.Red, y.Alpha)) > 1 ||
                Math.Abs(Premul(x.Green, x.Alpha) - Premul(y.Green, y.Alpha)) > 1 ||
                Math.Abs(Premul(x.Blue, x.Alpha) - Premul(y.Blue, y.Alpha)) > 1)
                return false;
        }
        return true;
    }
}
