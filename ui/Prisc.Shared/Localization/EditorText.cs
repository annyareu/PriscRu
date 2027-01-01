using System;
using System.Globalization;
using System.Resources;

namespace Prisc.Localization
{
    /// <summary>Editor-specific display strings, stored separately from the core locale table.
    /// All persisted graphic/tool identities, user text and filenames remain unchanged.</summary>
    public static class EditorText
    {
        public static ResourceManager Resources { get; } = new ResourceManager(
            "Prisc.Localization.EditorExtra", typeof(EditorText).Assembly);

        public static string T(string key, params object[] args)
        {
            var value = Resources.GetString(key, Loc.CurrentUICulture) ?? Loc.T(key);
            return args.Length > 0 ? String.Format(CultureInfo.CurrentCulture, value, args) : value;
        }

        /// <summary>Two compact captions in the image editor's top property strip. The
        /// ordinary tool/layer names continue to use <see cref="DisplayName"/> unchanged.</summary>
        public static string PropertyBarDisplayName(string neutralName) => neutralName switch
        {
            "Filled Rectangle" => T("Extra_BarFilledRectangle"),
            "Step Count" => T("Extra_BarStepCount"),
            _ => DisplayName(neutralName),
        };

        /// <summary>Translate a known graphic or tool identity only at the UI boundary.</summary>
        public static string DisplayName(string neutralName) => neutralName switch
        {
            "Panning" => T("Extra_Panning"),
            "Pointer" => T("Extra_Pointer"),
            "Brush Stroke" => T("Extra_BrushStroke"),
            "Highlighter Stroke" => T("Extra_HighlighterStroke"),
            "Unknown" => T("Extra_Unknown"),
            "Multiple" => T("Extra_Multiple"),
            "Path" => T("Extra_Path"),
            "Polyline" => T("Extra_LineModePolyline"),
            "Tool" => T("Extra_Tool"),
            _ => Loc.Translate(neutralName),
        };
    }
}
