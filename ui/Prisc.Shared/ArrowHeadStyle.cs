namespace Prisc.Drawing.Graphics
{
    /// <summary>The head and shaft appearance of an arrow. Zero is the historical tapered arrow;
    /// sessions and clipboard payloads written before this enum existed keep their appearance.</summary>
    public enum ArrowHeadStyle
    {
        Tapered,
        Open,
        DoubleEnded,
        // Optional candidate; append only, preserve old numeric and JSON enum values.
        StraightFilled,
    }

    /// <summary>Independent head length relative to the historical default, not shaft width.</summary>
    public static class ArrowHeadSizing
    {
        public const double DefaultPercent = 100;
        public const double MinPercent = 50;
        public const double MaxPercent = 200;
        public static double Normalize(double percent) => double.IsFinite(percent)
            ? System.Math.Clamp(percent, MinPercent, MaxPercent) : DefaultPercent;
    }
}
