using System;
using System.Runtime.InteropServices;
using System.IO;
using Avalonia.Media;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Prisc.Drawing.Graphics
{
    /// <summary>A rectangular grid anchored to source pixels. Every cell contains the mean of
    /// all its pixels, not a resampling kernel around the center of the cell. The last row/column
    /// can be smaller; averaging premultiplied components avoids halos on transparent bitmaps.</summary>
    internal static class MosaicPixelAverage
    {
        internal static int BlockSize(double size, int width, int height) =>
            !double.IsFinite(size) || size <= 0 ? 8 :
                (int)Math.Clamp(Math.Round(size), 1, Math.Max(width, height));

        internal static PixelRect AlignRegion(PixelRect region, int width, int height, int block)
        {
            int x = region.X / block * block, y = region.Y / block * block;
            int right = (int)Math.Min(width, ((long)region.Right + block - 1) / block * block);
            int bottom = (int)Math.Min(height, ((long)region.Bottom + block - 1) / block * block);
            return new PixelRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
        }

        // The array holds RGBA or BGRA; no color-channel ordering assumptions besides alpha last.
        internal static bool AverageInPlace(byte[] pixels, int width, int height, int block, AlphaFormat alpha)
        {
            bool transparent = false;
            int stride = checked(width * 4);
            for (int by = 0; by < height; by += block)
            for (int bx = 0; bx < width; bx += block)
            {
                int right = Math.Min(width, bx + block), bottom = Math.Min(height, by + block);
                long a = 0, c0 = 0, c1 = 0, c2 = 0;
                long n = (long)(right - bx) * (bottom - by);
                for (int y = by; y < bottom; y++)
                {
                    int offset = y * stride + bx * 4;
                    for (int x = bx; x < right; x++, offset += 4)
                    {
                        int pa = alpha == AlphaFormat.Opaque ? 255 : pixels[offset + 3];
                        a += pa;
                        if (alpha == AlphaFormat.Unpremul)
                        {
                            // Sum exact component*alpha products and divide once, with rounding.
                            c0 += (long)pixels[offset] * pa;
                            c1 += (long)pixels[offset + 1] * pa;
                            c2 += (long)pixels[offset + 2] * pa;
                        }
                        else
                        {
                            c0 += pixels[offset]; c1 += pixels[offset + 1]; c2 += pixels[offset + 2];
                        }
                    }
                }
                long divisor = alpha == AlphaFormat.Unpremul ? n * 255 : n;
                byte aa = (byte)((a + n / 2) / n);
                byte v0 = (byte)Math.Min(aa, (c0 + divisor / 2) / divisor);
                byte v1 = (byte)Math.Min(aa, (c1 + divisor / 2) / divisor);
                byte v2 = (byte)Math.Min(aa, (c2 + divisor / 2) / divisor);
                transparent |= aa != 255;
                for (int y = by; y < bottom; y++)
                {
                    int offset = y * stride + bx * 4;
                    for (int x = bx; x < right; x++, offset += 4)
                    {
                        pixels[offset] = v0; pixels[offset + 1] = v1; pixels[offset + 2] = v2;
                        pixels[offset + 3] = aa;
                    }
                }
            }
            return transparent;
        }

        internal static bool TryCreate(Bitmap source, PixelRect bounds, double radius,
            out Bitmap mosaic, out PixelRect region, out bool transparent)
        {
            mosaic = null;
            transparent = false;
            region = bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return true;
            var size = source.PixelSize;
            int block = BlockSize(radius, size.Width, size.Height);
            region = AlignRegion(bounds, size.Width, size.Height, block);
            if (region.Width <= 0 || region.Height <= 0) return true;
            if (TryAverageReadable(source, region, block, out mosaic, out transparent)) return true;

            // A platform bitmap can draw even when its native format/copy operation is not
            // readable as RGBA/BGRA. Render the aligned source cell range once at 1:1 into the
            // normal premultiplied surface, not into a smaller sampling surface.
            using var normalized = new RenderTargetBitmap(region.Size, new Vector(96, 96));
            var local = new PixelRect(region.Size);
            var sx = source.Size.Width / size.Width;
            var sy = source.Size.Height / size.Height;
            using (var ctx = normalized.CreateDrawingContext())
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                ctx.DrawImage(source, new Rect(region.X * sx, region.Y * sy, region.Width * sx, region.Height * sy),
                    local.ToRect());
            if (TryAverageReadable(normalized, local, block, out mosaic, out transparent)) return true;

            // Some backends can save the draw surface but not read it directly. The same lossless
            // conversion used by GraphicImage's decode cache yields an immutable readable bitmap.
            using var png = new MemoryStream();
            normalized.Save(png, PngBitmapEncoderOptions.Default);
            png.Position = 0;
            using var readable = new Bitmap(png);
            return TryAverageReadable(readable, local, block, out mosaic, out transparent);
        }

        private static bool TryAverageReadable(Bitmap source, PixelRect region, int block,
            out Bitmap mosaic, out bool transparent)
        {
            mosaic = null;
            transparent = false;
            if (source.Format is not { } format ||
                !(format == PixelFormat.Bgra8888 || format == PixelFormat.Rgba8888) ||
                source.AlphaFormat is not { } alpha) return false;
            int stride = checked(region.Width * 4);
            var bytes = new byte[checked(stride * region.Height)];
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                source.CopyPixels(region, pin.AddrOfPinnedObject(), bytes.Length, stride);
                transparent = AverageInPlace(bytes, region.Width, region.Height, block, alpha);
                mosaic = new Bitmap(format, AlphaFormat.Premul, pin.AddrOfPinnedObject(), region.Size,
                    new Vector(96, 96), stride);
                return true;
            }
            catch (NotSupportedException) { return false; }
            finally { pin.Free(); }
        }
    }
}
