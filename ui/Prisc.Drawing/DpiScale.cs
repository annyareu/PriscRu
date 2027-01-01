namespace Prisc.Drawing
{
    /// <summary>
    /// Replacement for the WPF DpiScale struct (decision table #13).
    /// </summary>
    public readonly record struct DpiScale(double DpiScaleX, double DpiScaleY)
    {
        // Only annotation rendering supplies a nondefault size, never a hit-test or export.
        internal int SelectionMarkerSize { get; init; } = Config.SettingsEditor.DefaultSelectionMarkerSize;
    }
}
