using System;

namespace Prisc.UI
{
    internal enum RecordingResolutionProblem
    {
        None,
        InvalidCap,
        TinyOutput,
    }

    /// <summary>Detect an accidental near-zero cap before recording loses the screen detail.
    /// This is deliberately a UI guard, not a change to the low-level recorder's size contract.
    /// An out-of-range/accidental tiny cap is reset to 0 at capture/start; valid caps are kept.</summary>
    internal static class RecordingResolutionGuard
    {
        internal const int MinimumCap = 64;
        internal const int MinimumOutputDimension = 16;
        private const int MaximumCap = 16384; // SettingsRecording [Range]

        private static bool ValidCap(int n) => n == 0 || (n >= MinimumCap && n <= MaximumCap);

        internal static int NormalizeCap(int n) => ValidCap(n) ? n : 0;

        // The writer uses NormalizeCap without changing the model on every keystroke. At actual
        // capture/start this resets only invalid persisted caps while leaving valid ones intact.
        internal static bool NormalizeSettings(Prisc.Config.SettingsRecording settings)
        {
            int w = NormalizeCap(settings.MaxResolutionWidth);
            int h = NormalizeCap(settings.MaxResolutionHeight);
            bool changed = w != settings.MaxResolutionWidth || h != settings.MaxResolutionHeight;
            if (w != settings.MaxResolutionWidth) settings.MaxResolutionWidth = w;
            if (h != settings.MaxResolutionHeight) settings.MaxResolutionHeight = h;
            return changed;
        }

        internal static RecordingResolutionProblem Check(int width, int height, int capWidth, int capHeight, bool windows)
        {
            if (!ValidCap(capWidth) || !ValidCap(capHeight))
                return RecordingResolutionProblem.InvalidCap;

            // On macOS the capture region is in logical points and the native plan may scale it
            // up to Retina dimensions. Apply the exact pixel prediction only on Windows.
            if (!windows)
                return RecordingResolutionProblem.None;

            var (w, h) = PredictWindowsOutput(width, height, capWidth, capHeight);
            return w < MinimumOutputDimension || h < MinimumOutputDimension
                ? RecordingResolutionProblem.TinyOutput : RecordingResolutionProblem.None;
        }

        /// <summary>Mirrors prisc_obs_platform::region::{plan_region, compute_output_size} on
        /// Windows: the canvas is even, then aspect-preserving downscale, width aligned down to
        /// a multiple of four, height aligned down even. Used only for preflight, not encoding.</summary>
        internal static (int Width, int Height) PredictWindowsOutput(int width, int height, int capWidth, int capHeight)
        {
            if (width <= 0 || height <= 0)
                return (0, 0);
            int canvasW = Math.Max(2, width & ~1);
            int canvasH = Math.Max(2, height & ~1);
            double scale = 1;
            if (capWidth > 0) scale = Math.Min(scale, (double)capWidth / canvasW);
            if (capHeight > 0) scale = Math.Min(scale, (double)capHeight / canvasH);
            return (Math.Max(4, ((int)(canvasW * scale)) & ~3), Math.Max(2, ((int)(canvasH * scale)) & ~1));
        }
    }
}
