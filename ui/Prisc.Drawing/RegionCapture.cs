using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Prisc.Drawing
{
    /// <summary>Pixel-aligned region extraction and local-background estimation. A narrow
    /// EXTERIOR ring, not the contents being cut, decides the best solid fill.</summary>
    internal static class RegionCapture
    {
        private const int RingWidth = 8;
        private const int MaxSideSamples = 256;
        internal const int MaxDimension = 16384;
        internal const long MaxPixels = 64L * 1024 * 1024;

        internal static Rect? ClipToArtwork(Rect region, Rect artwork)
        {
            if (artwork.Width < 1 || artwork.Height < 1 || region.Width <= 0 || region.Height <= 0)
                return null;
            var left = Math.Max(Math.Floor(region.Left), Math.Floor(artwork.Left));
            var top = Math.Max(Math.Floor(region.Top), Math.Floor(artwork.Top));
            var right = Math.Min(Math.Ceiling(region.Right), Math.Ceiling(artwork.Right));
            var bottom = Math.Min(Math.Ceiling(region.Bottom), Math.Ceiling(artwork.Bottom));
            return right - left >= 1 && bottom - top >= 1
                ? new Rect(left, top, right - left, bottom - top)
                : null;
        }

        internal static Color OpaqueFallback(Color artworkBackground) =>
            artworkBackground.A == 255 ? artworkBackground : Colors.White;

        private static Color Opaque(Color color) => Color.FromRgb(color.R, color.G, color.B);

        private static void CheckDimensions(Rect bounds)
        {
            if (!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height)
                || bounds.Width > MaxDimension || bounds.Height > MaxDimension
                || bounds.Width * bounds.Height > MaxPixels)
                throw new InvalidOperationException("The selected raster region exceeds the supported bitmap size.");
        }

        internal static Color WriteRegion(GraphicCollection graphics, Rect region, IBrush background,
            Color artworkBackground, string destination, bool cut, Color? manualFill)
        {
            CheckDimensions(region);
            var fill = OpaqueFallback(artworkBackground);
            if (cut)
                fill = manualFill.HasValue ? Opaque(manualFill.Value)
                    : SuggestBackground(graphics, region, background, artworkBackground);

            using var bitmap = graphics.DrawGraphicsRegionToBitmap(region, background);
            // CreateNew avoids overwriting a source/another fragment unexpectedly.
            bool created = false;
            try
            {
                using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
                bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            }
            catch
            {
                // Remove only a file THIS call created; CreateNew failures must never delete
                // an existing source or fragment, and no document change happened yet.
                if (created)
                {
                    try { File.Delete(destination); } catch { }
                }
                throw;
            }

            return fill;
        }

        // A single, shared pixel-center rasterization is used for both extraction and
        // the opaque cover. The shape may be concave; no bounding-box leak/cut.
        internal static IEnumerable<(int Y, int Left, int Right)> PolygonRows(RegionShape shape, Rect bounds)
        {
            var points = shape.Vertices;
            var crossings = new List<double>(points.Count);
            for (int y = 0; y < (int)bounds.Height; y++)
            {
                double scan = bounds.Y + y + 0.5;
                crossings.Clear();
                for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
                {
                    var a = points[j]; var b = points[i];
                    if ((a.Y > scan) != (b.Y > scan))
                        crossings.Add(a.X + (b.X - a.X) * (scan - a.Y) / (b.Y - a.Y));
                }
                crossings.Sort();
                for (int i = 0; i + 1 < crossings.Count; i += 2)
                {
                    int left = (int)Math.Clamp(Math.Ceiling(crossings[i] - bounds.X - 0.5), 0, bounds.Width);
                    int right = (int)Math.Clamp(Math.Floor(crossings[i + 1] - bounds.X - 0.5) + 1, 0, bounds.Width);
                    if (right > left) yield return (y, left, right);
                }
            }
        }

        internal static StreamGeometry PolygonPixelGeometry(RegionShape shape, Rect bounds)
        {
            var result = new StreamGeometry();
            using var ctx = result.Open();
            foreach (var (y, l, r) in PolygonRows(shape, bounds))
            {
                var rect = new Rect(bounds.X + l, bounds.Y + y, r - l, 1);
                ctx.BeginFigure(rect.TopLeft, true);
                ctx.LineTo(rect.TopRight); ctx.LineTo(rect.BottomRight); ctx.LineTo(rect.BottomLeft);
                ctx.EndFigure(true);
            }
            return result;
        }

        internal static Color WritePolygon(GraphicCollection graphics, RegionShape shape, Rect bounds,
            IBrush background, Color artworkBackground, string destination, bool cut, Color? manualFill)
        {
            CheckDimensions(bounds);
            var fill = cut ? manualFill.HasValue ? Opaque(manualFill.Value)
                : SuggestPolygonBackground(graphics, shape, background, artworkBackground)
                : OpaqueFallback(artworkBackground);
            using var rendered = graphics.DrawGraphicsRegionToBitmap(bounds, background);
            using var encoded = new MemoryStream();
            rendered.Save(encoded, PngBitmapEncoderOptions.Default);
            encoded.Position = 0;
            using var source = SKBitmap.Decode(encoded) ?? throw new InvalidOperationException("The selected polygon could not be decoded.");
            using var fragment = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var ctx = new SKCanvas(fragment))
            {
                ctx.Clear(SKColors.Transparent);
                using var paint = new SKPaint { BlendMode = SKBlendMode.Src, IsAntialias = false };
                foreach (var (y,l,r) in PolygonRows(shape,bounds))
                {
                    var rect = new SKRect(l,y,r,y+1);
                    ctx.DrawBitmap(source, rect, rect, paint);
                }
                ctx.Flush();
            }
            bool created = false;
            try
            {
                using var image = SKImage.FromBitmap(fragment);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                if (png == null) throw new InvalidOperationException("The selected polygon could not be encoded.");
                using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
                png.SaveTo(stream);
            }
            catch
            {
                if (created) { try { File.Delete(destination); } catch { } }
                throw;
            }
            return fill;
        }

        internal static Color SuggestPolygonBackground(GraphicCollection graphics, RegionShape shape,
            IBrush background, Color artworkBackground)
        {
            var outer = ClipToArtwork(shape.Bounds.Inflate(RingWidth), graphics.ContentBounds);
            if (outer is not { } bounds) return OpaqueFallback(artworkBackground);
            CheckDimensions(bounds);
            using var rendered = graphics.DrawGraphicsRegionToBitmap(bounds, background);
            using var encoded = new MemoryStream();
            rendered.Save(encoded, PngBitmapEncoderOptions.Default);
            encoded.Position = 0;
            using var pixels = SKBitmap.Decode(encoded);
            if (pixels == null) return OpaqueFallback(artworkBackground);
            var histogram = new BackgroundHistogram();
            var visited = new HashSet<(int X, int Y)>();
            var points = shape.Vertices;
            var orientation = Math.Sign(RegionShape.SignedArea(points));
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i+1) % points.Count];
                var d = new Vector(b.X-a.X,b.Y-a.Y);
                double length = d.Length;
                if (length <= 0) continue;
                var normal = new Vector(d.Y / length, -d.X / length) * orientation;
                int count = Math.Clamp((int)Math.Ceiling(length),1,MaxSideSamples);
                for (int t = 0; t < count; t++)
                for (int step = 1; step <= RingWidth; step++)
                {
                    var q = a + d * ((t + .5) / count) + normal * step;
                    int x = (int)Math.Floor(q.X - bounds.X), y = (int)Math.Floor(q.Y - bounds.Y);
                    if (x < 0 || y < 0 || x >= pixels.Width || y >= pixels.Height ||
                        shape.Contains(new Point(bounds.X+x+.5,bounds.Y+y+.5)) || !visited.Add((x,y))) continue;
                    var c = pixels.GetPixel(x,y);
                    if (c.Alpha >= 240) histogram.Add(Color.FromRgb(c.Red,c.Green,c.Blue),1);
                }
            }
            return histogram.Dominant(OpaqueFallback(artworkBackground));
        }

        internal static Color SuggestBackground(GraphicCollection graphics, Rect region, IBrush background,
            Color artworkBackground)
        {
            if (ClipToArtwork(region, graphics.ContentBounds) is not { } clipped)
                return OpaqueFallback(artworkBackground);

            // Render just the four outside strips (not the whole canvas AGAIN).
            // No double-counting corners; sample only within the artwork extent.
            var outer = ClipToArtwork(clipped.Inflate(RingWidth), graphics.ContentBounds);
            if (outer is not { } bounds)
                return OpaqueFallback(artworkBackground);
            var strips = new[]
            {
                new Rect(bounds.Left, bounds.Top, bounds.Width, clipped.Top - bounds.Top),
                new Rect(bounds.Left, clipped.Bottom, bounds.Width, bounds.Bottom - clipped.Bottom),
                new Rect(bounds.Left, clipped.Top, clipped.Left - bounds.Left, clipped.Height),
                new Rect(clipped.Right, clipped.Top, bounds.Right - clipped.Right, clipped.Height),
            };
            var histogram = new BackgroundHistogram();
            foreach (var strip in strips)
            {
                if (strip.Width < 1 || strip.Height < 1)
                    continue;
                CheckDimensions(strip);
                using var rendered = graphics.DrawGraphicsRegionToBitmap(strip, background);
                using var encoded = new MemoryStream();
                rendered.Save(encoded, PngBitmapEncoderOptions.Default);
                encoded.Position = 0;
                using var pixels = SKBitmap.Decode(encoded);
                if (pixels != null)
                    AccumulateStrip(histogram, pixels);
            }
            return histogram.Dominant(OpaqueFallback(artworkBackground));
        }

        internal static void AccumulateStrip(BackgroundHistogram histogram, SKBitmap pixels)
        {
            // Each of the four strips is at most 8px thick. Long sides have bounded work,
            // and weights preserve the area represented by subsampled pixels.
            int stepX = Math.Max(1, (pixels.Width + MaxSideSamples - 1) / MaxSideSamples);
            int stepY = Math.Max(1, (pixels.Height + MaxSideSamples - 1) / MaxSideSamples);
            for (int y = 0; y < pixels.Height; y += stepY)
            for (int x = 0; x < pixels.Width; x += stepX)
            {
                var color = pixels.GetPixel(x, y);
                if (color.Alpha < 240)
                    continue; // transparent edges are not reliable solid-background samples
                int weight = Math.Min(stepX, pixels.Width - x) * Math.Min(stepY, pixels.Height - y);
                histogram.Add(Color.FromRgb(color.Red, color.Green, color.Blue), weight);
            }
        }

        /// <summary>Cluster similar colors (5 bits/channel), then return the most common EXACT
        /// RGB value from the winning cluster, not a mean that mixes text with its background.</summary>
        internal sealed class BackgroundHistogram
        {
            private readonly Dictionary<int, int> _bins = new();
            private readonly Dictionary<int, int> _colors = new();

            private static int Bin(int rgb) =>
                (((rgb >> 19) & 31) << 10) | (((rgb >> 11) & 31) << 5) | ((rgb >> 3) & 31);

            internal void Add(Color color, int weight)
            {
                int rgb = (color.R << 16) | (color.G << 8) | color.B;
                int bin = Bin(rgb);
                _bins[bin] = _bins.GetValueOrDefault(bin) + weight;
                _colors[rgb] = _colors.GetValueOrDefault(rgb) + weight;
            }

            internal Color Dominant(Color fallback)
            {
                if (_bins.Count == 0)
                    return fallback;
                int winner = _bins.OrderByDescending(x => x.Value).ThenBy(x => x.Key).First().Key;
                int exact = _colors.Where(x => Bin(x.Key) == winner)
                    .OrderByDescending(x => x.Value).ThenBy(x => x.Key).First().Key;
                return Color.FromRgb((byte)(exact >> 16), (byte)(exact >> 8), (byte)exact);
            }
        }
    }
}
