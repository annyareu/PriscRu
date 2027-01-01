using Avalonia;
using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media;

namespace Prisc.Drawing.Rendering
{
    /// <summary>
    /// The single retained visual for the whole artwork (final-design §A.1): background fill,
    /// drop shadows, graphics and selection chrome all record in one
    /// <see cref="SceneRenderer"/> pass. Replaces the per-graphic GraphicVisuals and the
    /// ArtworkBackgroundVisual — one InvalidateVisual per frame re-records the document; pan
    /// re-records nothing (transform-only), zoom re-records once.
    /// </summary>
    internal sealed class ArtworkView : Control
    {
        private readonly DrawingCanvas _canvas;

        public ArtworkView(DrawingCanvas canvas)
        {
            _canvas = canvas;

            // visual-only child (no logical parent): it cannot inherit the canvas Cursor, so it
            // must not win pointer hit-tests or the cursor resets to the system default within
            // the artwork bounds. Mouse input is handled by the _clickable surface instead
            // (final-design §A.1 / contract #13); graphic hit-testing stays geometry-based.
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            var list = _canvas.GraphicsList;
            if (list == null)
                return;

            var options = new SceneRenderOptions(
                UiScale: list.Dpi with { SelectionMarkerSize = _canvas.SelectionMarkerSize },
                DrawChrome: true,
                Offset: default,
                Background: null,
                ArtworkBackground: _canvas.ArtworkBackground,
                // no-raise read: Render must stay pure (a PropertyChanged here could re-enter
                // invalidation mid-render); the pending validator tick performs the raise
                ContentBounds: list.GetContentBoundsForRender(),
                Hovered: _canvas.HoveredGraphic,
                HoveredSet: _canvas.HoveredGraphics);

            SceneRenderer.Render(context, list.GraphicsSnapshot(), in options);
            _canvas.LineTool?.DrawPreview(_canvas, context, list.Dpi);
            if (_canvas.KeyboardStrokeIndicator is { } p)
            {
                // Screen-only crosshair: the hardware cursor stays parked during keyboard steps.
                var d = list.Dpi.DpiScaleX;
                foreach (var pen in new[] { RenderResources.GetPen(Colors.White, 3*d), RenderResources.GetPen(Colors.Black, d) })
                {
                    context.DrawLine(pen, p - new Vector(5*d, 0), p + new Vector(5*d, 0));
                    context.DrawLine(pen, p - new Vector(0, 5*d), p + new Vector(0, 5*d));
                }
            }
            // The raster region is ephemeral UI chrome, never part of GraphicsList or export.
            if (_canvas.ImageRegionOutline is { } outline)
            {
                outline.Draw(context, list.Dpi);
                if (_canvas.ImageRegionReady) outline.DrawHandles(context, list.Dpi);
            }
            if (_canvas.RegionPolygonPreview is { HasPending: true } draft)
            {
                var points = draft.Points.Concat(draft.Preview is { } tip ? new[] { tip } : Array.Empty<Point>()).ToArray();
                var path = RegionShape.GeometryOf(points, false);
                var w = list.Dpi.DpiScaleX;
                context.DrawGeometry(null, RenderResources.GetPen(Colors.White, w), path);
                context.DrawGeometry(null, RenderResources.GetPen(Colors.Black, w, RenderResources.Dash4x4), path);
                foreach (var vertex in draft.Points)
                    context.DrawEllipse(Brushes.White, RenderResources.GetPen(Colors.Black, w),
                        vertex, 3 * w, 3 * w);
            }
        }
    }
}
