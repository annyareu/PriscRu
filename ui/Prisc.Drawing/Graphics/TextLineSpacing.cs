using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Prisc.Drawing.Graphics
{
    internal readonly record struct TextSpacingMetrics(double LineHeight, double TopExtra,
        double BottomExtra, double BodyHeight, double Clearance);

    /// <summary>
    /// Numeric profile of the already-shaped, wrapped text. Vertical resize never changes the
    /// font or wrapping: it changes the advance between lines, down to a measured ink clearance.
    /// The profile can be reused throughout a drag without repeatedly running the text shaper.
    /// </summary>
    internal sealed class LineSpacingProfile
    {
        private const double MinClearance = 0.1; // canvas units between rows of glyph ink
        private const double MaxAdvanceEm = 8;

        private readonly record struct Row(double NaturalHeight, double NaturalBaseline,
            double CompactBaseline, double InkTop, double InkBottom);

        private readonly Row[] _rows;
        internal int Count => _rows.Length;

        internal LineSpacingProfile(string text, Typeface typeface, double fontSize, double wrapWidth)
        {
            // Avalonia 12 TextLine uses the font/fallback ascent and descent, and for automatic
            // line height adds half the line gap to its baseline. For fixed advances <= the
            // natural height it omits that half-gap; above it, it centers the glyphs vertically.
            // Observe both baselines instead of estimating character height from FontSize.
            using var natural = CreateLayout(text, typeface, fontSize, Brushes.Black, wrapWidth, double.NaN);
            using var compact = CreateLayout(text, typeface, fontSize, Brushes.Black, wrapWidth, 0.001);

            // Unlike legacy FormattedText, the custom layout and in-place TextPresenter both
            // retain the empty final line after a line break. It has no ink, but remains editable.
            var count = natural.TextLines.Count;
            _rows = new Row[count];
            for (int i = 0; i < count; i++)
            {
                var line = natural.TextLines[i];
                var compactBaseline = compact.TextLines[i].Baseline;
                double top = double.PositiveInfinity, bottom = double.NegativeInfinity;
                foreach (var run in line.TextRuns)
                {
                    if (run is not DrawableTextRun drawable)
                        continue;
                    // Use the glyph's actual black-box bounds, not an arbitrary fraction of
                    // the nominal font size. The same offset is used by Avalonia TextLine.Draw.
                    var ink = run is ShapedTextRun shaped
                        ? shaped.GlyphRun.InkBounds
                        : new Rect(drawable.Size);
                    if (ink.Width <= 0 || ink.Height <= 0
                        || !double.IsFinite(ink.Top) || !double.IsFinite(ink.Bottom))
                        continue;
                    top = Math.Min(top, ink.Top - drawable.Baseline);
                    bottom = Math.Max(bottom, ink.Bottom - drawable.Baseline);
                }
                _rows[i] = double.IsFinite(line.Height) && double.IsFinite(line.Baseline)
                    && double.IsFinite(compactBaseline)
                    ? new Row(line.Height, line.Baseline, compactBaseline, top, bottom)
                    : new Row(fontSize, fontSize, fontSize, 0, fontSize);
            }
        }

        internal static TextLayout CreateLayout(string text, Typeface typeface, double fontSize,
            IBrush brush, double wrapWidth, double height) => new TextLayout(text, typeface, fontSize, brush,
                textWrapping: wrapWidth > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                textTrimming: TextTrimming.None,
                maxWidth: wrapWidth > 0 ? wrapWidth : double.PositiveInfinity,
                lineHeight: height);

        // Match the fixed line-height baseline calculation in Avalonia 12 (see above).
        // The global vertical ink envelope is conservative even if the same glyphs later wrap
        // differently at device-pixel rounding boundaries in the in-place editor.
        internal TextSpacingMetrics Measure(double lineHeight)
        {
            double top = double.PositiveInfinity, bottom = double.NegativeInfinity;
            double relativeTop = double.PositiveInfinity, relativeBottom = double.NegativeInfinity;
            for (int i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                if (double.IsPositiveInfinity(row.InkTop))
                    continue;

                var baseline = lineHeight <= row.NaturalHeight
                    ? row.CompactBaseline
                    : row.NaturalBaseline + (lineHeight - row.NaturalHeight) / 2;
                var lo = baseline + row.InkTop;
                var hi = baseline + row.InkBottom;
                relativeTop = Math.Min(relativeTop, lo);
                relativeBottom = Math.Max(relativeBottom, hi);
                top = Math.Min(top, i * lineHeight + lo);
                bottom = Math.Max(bottom, i * lineHeight + hi);
            }

            // Even when compact lines are shorter than the font's ascent, keep the first and
            // last glyphs entirely inside the exported fill and the edit control's viewport.
            var topExtra = Math.Max(0, -top);
            var bottomExtra = Math.Max(0, bottom - Count * lineHeight);
            var clearance = double.IsPositiveInfinity(relativeTop) ? double.PositiveInfinity
                : lineHeight - (relativeBottom - relativeTop);
            return new TextSpacingMetrics(lineHeight, topExtra, bottomExtra,
                Count * lineHeight + topExtra + bottomExtra, clearance);
        }

        private double SafeAdvance(double requested, double fontSize)
        {
            double lo = Math.Max(MinClearance, requested);
            if (Measure(lo).Clearance >= MinClearance)
                return lo;

            // Irrespective of fallback metrics, find a verified-safe upper bound, then shrink to
            // the minimum safe advance. Keep the known-safe end of the bracket at every step.
            double hi = Math.Max(lo * 2, fontSize * 2);
            while (Measure(hi).Clearance < MinClearance && hi < double.MaxValue / 4)
                hi *= 2;

            for (int i = 0; i < 32; i++)
            {
                var mid = (lo + hi) / 2;
                if (Measure(mid).Clearance >= MinClearance)
                    hi = mid;
                else
                    lo = mid;
            }
            return hi;
        }

        internal TextSpacingMetrics Effective(double requested, double fontSize)
        {
            var height = SafeAdvance(Math.Min(requested, fontSize * MaxAdvanceEm), fontSize);
            return Measure(height);
        }

        internal double LineHeightForBodyHeight(double desiredHeight, double fontSize)
        {
            double lo = SafeAdvance(MinClearance, fontSize);
            double hi = Math.Max(lo, fontSize * MaxAdvanceEm);
            if (desiredHeight <= Measure(lo).BodyHeight)
                return lo;
            if (desiredHeight >= Measure(hi).BodyHeight)
                return SafeAdvance(hi, fontSize);

            // Actual box height includes any protruding ink at the first/last line, so the drag
            // follows the pointer even after line height becomes smaller than the natural font.
            for (int i = 0; i < 32; i++)
            {
                var mid = (lo + hi) / 2;
                if (Measure(mid).BodyHeight < desiredHeight)
                    lo = mid;
                else
                    hi = mid;
            }
            return SafeAdvance(hi, fontSize);
        }
    }
}
