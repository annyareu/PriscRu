using System;
using Prisc.PlatformUtil;

namespace Prisc.UI
{
    /// <summary>Recording bounds and deltas use the same capture coordinates as the recorder,
    /// not pointer DIPs. Unlike a shared region, moving or freely resizing does not round to even.</summary>
    public static class RecordingFrameGeometry
    {
        private const int Minimum = RecordingResolutionGuard.MinimumOutputDimension;

        // Reduce before choosing a whole-number scale, so e.g. 1920:1080 behaves like 16:9.
        private static bool TryRatio((int W, int H) ratio, out int p, out int q)
        {
            p = ratio.W;
            q = ratio.H;
            if (p <= 0 || q <= 0) return false;
            int a = p, b = q;
            while (b != 0) (a, b) = (b, a % b);
            p /= a;
            q /= a;
            return true;
        }

        // Source pixels are even; Windows also aligns encoded width to four. Snap the single
        // scale factor, never the two dimensions independently: 9:16 must not encode as 1:2.
        private static int ScaleStep(int p, int q) => Math.Max((p % 4) switch { 0 => 1, 2 => 2, _ => 4 }, q % 2 == 0 ? 1 : 2);
        private static long MinimumScale(int p, int q, int step) =>
            (Minimum + (long)step * Math.Min(p, q) - 1) / ((long)step * Math.Min(p, q)) * step;
        private static bool Usable(ScreenRect r) => r.Width > 0 && r.Height > 0 &&
            (long)r.X + r.Width <= int.MaxValue && (long)r.Y + r.Height <= int.MaxValue;

        // Preserve the center to within half a pixel. At a desktop edge the secondary axis
        // slides just enough to stay on screen. Signed desktop coordinates may be negative.
        private static int Centered(int origin, int extent, long newExtent, int boundary, int length) =>
            (int)Math.Clamp(origin + (extent - newExtent) / 2, boundary, (long)boundary + length - newExtent);

        /// <summary>Choose the largest whole-pixel exact ratio within the current area. Only grow
        /// beyond it if the minimum recordable size requires it. Free does not reset the frame.</summary>
        public static ScreenRect FitRatio(ScreenRect area, ScreenRect bounds, (int W, int H) ratio)
        {
            ArgumentNullException.ThrowIfNull(area);
            ArgumentNullException.ThrowIfNull(bounds);
            if (!Usable(area) || !Usable(bounds) || !TryRatio(ratio, out int p, out int q)) return area;
            int step = ScaleStep(p, q);
            long min = MinimumScale(p, q, step), max = Math.Min(bounds.Width / p, bounds.Height / q) / step * step;
            if (max < min) return area; // No usable exact-ratio rectangle fits on this desktop.
            long k = Math.Clamp((long)Math.Min(area.Width / p, area.Height / q) / step * step, min, max);
            long w = k * p, h = k * q;
            return new ScreenRect(Centered(area.X, area.Width, w, bounds.X, bounds.Width),
                Centered(area.Y, area.Height, h, bounds.Y, bounds.Height), (int)w, (int)h);
        }

        /// <summary>Always apply total delta to the press-time rectangle, not the last move.
        /// An edge cannot cross the fixed opposite edge; a body drag never changes dimensions.</summary>
        public static ScreenRect ApplyDrag(ScreenRect anchor, int handle, int dx, int dy, ScreenRect bounds, (int W, int H) ratio)
        {
            ArgumentNullException.ThrowIfNull(anchor);
            ArgumentNullException.ThrowIfNull(bounds);
            if (handle < ShareRegionGeometry.HandleTopLeft || handle > ShareRegionGeometry.HandleBody)
                throw new ArgumentOutOfRangeException(nameof(handle));
            if (!Usable(anchor) || !Usable(bounds) || (dx == 0 && dy == 0)) return anchor;
            int x = anchor.X, y = anchor.Y, w = anchor.Width, h = anchor.Height;
            if (handle == ShareRegionGeometry.HandleBody)
            {
                if (w > bounds.Width || h > bounds.Height) return anchor;
                return new ScreenRect((int)Math.Clamp((long)x + dx, bounds.X, (long)bounds.Right - w),
                    (int)Math.Clamp((long)y + dy, bounds.Y, (long)bounds.Bottom - h), w, h);
            }
            // A monitor may disappear mid-gesture: never resize against a now unreachable anchor.
            if (x < bounds.X || y < bounds.Y || anchor.Right > bounds.Right || anchor.Bottom > bounds.Bottom) return anchor;
            int sx = handle switch
            {
                ShareRegionGeometry.HandleTopLeft or ShareRegionGeometry.HandleBottomLeft or ShareRegionGeometry.HandleLeft => -1,
                ShareRegionGeometry.HandleTopRight or ShareRegionGeometry.HandleBottomRight or ShareRegionGeometry.HandleRight => 1,
                _ => 0,
            };
            int sy = handle switch
            {
                ShareRegionGeometry.HandleTopLeft or ShareRegionGeometry.HandleTopRight or ShareRegionGeometry.HandleTop => -1,
                ShareRegionGeometry.HandleBottomLeft or ShareRegionGeometry.HandleBottomRight or ShareRegionGeometry.HandleBottom => 1,
                _ => 0,
            };
            if ((sx == 0 || dx == 0) && (sy == 0 || dy == 0)) return anchor;
            long maxW = sx < 0 ? (long)anchor.Right - bounds.X : sx > 0 ? (long)bounds.Right - x : bounds.Width;
            long maxH = sy < 0 ? (long)anchor.Bottom - bounds.Y : sy > 0 ? (long)bounds.Bottom - y : bounds.Height;
            long requestedW = w + (long)sx * dx, requestedH = h + (long)sy * dy;
            long newW, newH;
            if (ratio == (0, 0))
            {
                if ((sx != 0 && maxW < Minimum) || (sy != 0 && maxH < Minimum)) return anchor;
                newW = sx == 0 ? w : Math.Clamp(requestedW, Minimum, maxW);
                newH = sy == 0 ? h : Math.Clamp(requestedH, Minimum, maxH);
            }
            else
            {
                if (!TryRatio(ratio, out int p, out int q)) return anchor;
                int step = ScaleStep(p, q);
                long min = MinimumScale(p, q, step), max = Math.Min(maxW / p, maxH / q) / step * step;
                if (max < min) return anchor;
                // Nearest point on the preset diagonal. Side handles take their own axis only.
                double scale = sx == 0 ? (double)requestedH / q : sy == 0 ? (double)requestedW / p :
                    (requestedW * (double)p + requestedH * (double)q) / (p * (double)p + q * (double)q);
                long k = Math.Clamp((long)Math.Round(scale / step, MidpointRounding.AwayFromZero) * step, min, max);
                newW = k * p;
                newH = k * q;
            }
            return new ScreenRect(sx < 0 ? anchor.Right - (int)newW : sx > 0 ? x : Centered(x, w, newW, bounds.X, bounds.Width),
                sy < 0 ? anchor.Bottom - (int)newH : sy > 0 ? y : Centered(y, h, newH, bounds.Y, bounds.Height), (int)newW, (int)newH);
        }
    }
}
