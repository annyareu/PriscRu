using System;

namespace Prisc.Drawing.Graphics
{
    // One control changes softness only; the established offset and alpha stay stable.
    public static class AnnotationShadow
    {
        public const double LegacyRadius = 10;
        public const double MaxRadius = 256;
        public static double Normalize(double value) => Double.IsFinite(value)
            ? Math.Clamp(Math.Round(value), 0, MaxRadius) : LegacyRadius;
    }
}
