using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Prisc.Drawing.Graphics;

namespace Prisc.Drawing
{
    public partial class DrawingCanvas
    {
        public static readonly DirectProperty<DrawingCanvas, bool> ImageRegionReadyProperty =
            AvaloniaProperty.RegisterDirect<DrawingCanvas, bool>(nameof(ImageRegionReady), x => x.ImageRegionReady);

        private bool _imageRegionReady;
        public bool ImageRegionReady => _imageRegionReady;

        // Only ArtworkView draws this rect. It is not a graphic, not serialized, and never
        // changes the artwork bounds, current history node, or object selection.
        internal ImageRegionMarquee ImageRegionOutline { get; private set; }
        internal Rect? ImageRegion => ImageRegionOutline?.UnrotatedBounds;
        internal RegionShape ImageRegionShape => ImageRegionOutline?.Shape;

        internal void SetImageRegionShape(RegionShape shape, bool ready)
        {
            if (!ReferenceEquals(shape, ImageRegionShape))
                ImageRegionOutline = shape == null ? null : new ImageRegionMarquee(shape);
            SetAndRaise(ImageRegionReadyProperty, ref _imageRegionReady, shape != null && ready);
            InvalidateArtwork();
        }

        internal void SetImageRegion(Rect? rect, bool ready)
        {
            if (ImageRegionShape?.IsPolygon == true || ImageRegion != rect)
                ImageRegionOutline = rect is { } r ? new ImageRegionMarquee(r) : null;
            SetAndRaise(ImageRegionReadyProperty, ref _imageRegionReady, rect.HasValue && ready);
            InvalidateArtwork();
        }

        // Undo/Redo can discard this tool's draft while the physical button is still down.
        // Release ownership before capture-loss is raised, and ignore the stale button-up.
        internal void EndPendingImageRegionDrag()
        {
            _isToolMouseDown = false;
            _skipCancelledRepeatRelease = true;
            ReleaseMouseCapture();
        }

        /// <summary>Copy or cut visible pixels into a new independent editable image, in place.
        /// The destination is a unique PNG in this editor session so undo/redo and reopen can use
        /// exactly the same bytes. Cut is a non-destructive solid-color layer below that image,
        /// not a mutation of the original screenshot.</summary>
        public bool ApplyImageRegion(string pngPath, bool cut, Color? manualFill = null)
        {
            if (Tool != ToolType.ImageRegion || !ImageRegionReady || ImageRegion is not { } region || IsToolDragActive)
                return false;
            // Revalidate against live document geometry (e.g. side-panel edits after selection).
            if (RegionCapture.ClipToArtwork(region, GraphicsList.ContentBounds) is not { } bounds)
                return false;

            var brush = new ImmutableSolidColorBrush(ArtworkBackground);
            // I/O and bitmap decoding must finish before the history/document changes.
            var polygon = ImageRegionShape is { IsPolygon: true } shape ? shape : null;
            // Do not silently crop an adjusted contour when the artwork changed under it.
            if (polygon != null && !bounds.Contains(polygon.Bounds))
                return false;
            var fill = polygon == null
                ? RegionCapture.WriteRegion(GraphicsList, bounds, brush, ArtworkBackground, pngPath, cut, manualFill)
                : RegionCapture.WritePolygon(GraphicsList, polygon, bounds, brush, ArtworkBackground, pngPath, cut, manualFill);
            var image = new GraphicImage(pngPath, bounds, new PixelRect()) { IsSelected = true };
            UnselectAll();

            // Switching tools clears only the transient region. GraphicList.Add does not commit
            // history; cover and fragment are added in one history step, without recentering.
            Tool = ToolType.Pointer;
            if (cut)
                GraphicsList.Add(GraphicFilledRectangle.CreateRegionCover(fill, bounds, polygon));
            GraphicsList.Add(image);
            AddCommandToHistory(false);
            return true;
        }

        /// <summary>Dominant background suggestion used by the manual-fill chooser.</summary>
        public Color SuggestImageRegionFill()
        {
            if (!ImageRegionReady || ImageRegion is not { } region)
                return RegionCapture.OpaqueFallback(ArtworkBackground);
            return ImageRegionShape is { IsPolygon: true } shape
                ? RegionCapture.SuggestPolygonBackground(GraphicsList, shape, new ImmutableSolidColorBrush(ArtworkBackground), ArtworkBackground)
                : RegionCapture.SuggestBackground(GraphicsList, region,
                new ImmutableSolidColorBrush(ArtworkBackground), ArtworkBackground);
        }
    }
}
