using System;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;

namespace Prisc.Localization
{
    /// <summary>Additional UI captions discovered at dynamic rendering boundaries. Keep names and
    /// enum identities in the model; call this helper only when displaying app-generated text.</summary>
    public static class UiCorrectionText
    {
        public static ResourceManager Resources { get; } = new ResourceManager(
            "Prisc.Localization.UiCorrectionExtra", typeof(UiCorrectionText).Assembly);

        private static readonly Lazy<Dictionary<string, string>> _keys = new(() =>
        {
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry item in Resources.GetResourceSet(CultureInfo.InvariantCulture, true, true))
                if (item.Key is string key && item.Value is string text
                    && (key.StartsWith("Mode", StringComparison.Ordinal) || key.StartsWith("Harmony", StringComparison.Ordinal)))
                    keys.TryAdd(text, key);
            return keys;
        });

        public static string T(string key, params object[] args)
        {
            var value = Resources.GetString(key, Loc.CurrentUICulture) ?? Loc.T(key);
            return args.Length > 0 ? String.Format(CultureInfo.CurrentCulture, value, args) : value;
        }

        /// <summary>For exact neutral text in app-authored metadata, not imported filenames or
        /// user-authored strings; fall back to the original shared table for registered captions.</summary>
        public static string Translate(string neutralText) => neutralText != null && _keys.Value.TryGetValue(neutralText, out var key)
            ? T(key) : Loc.Translate(neutralText);
        /// <summary>Contextual enum labels. A font's Black is a weight, not a color; a Solid
        /// obscuring mode is a filled box, not a solid stroke.</summary>
        public static string EnumLabel(Enum value)
        {
            if (value == null)
                return null;
            if (value is BrushInkStyle ink)
                return Loc.T(ink == BrushInkStyle.Solid ? "Brush_Style_Solid" : "Brush_Style_Artistic");
            if (value is ArrowHeadStyle arrow)
                return Loc.T(arrow switch { ArrowHeadStyle.Open => "Draw_ArrowStyle_Open", ArrowHeadStyle.DoubleEnded => "Draw_ArrowStyle_Double", ArrowHeadStyle.StraightFilled => "Draw_ArrowStyle_StraightFilled", _ => "Draw_ArrowStyle_Tapered" });
            if (Loc.CurrentUICulture.TwoLetterISOLanguageName != "ru")
                return value.ToString();
            return value switch
            {
                Avalonia.Media.FontWeight weight => ((int)weight) switch
                {
                    100 => Loc.T("SettingsExtra_dd246e673c83"),
                    200 => T("WeightExtraLight"),
                    300 => Loc.T("SettingsExtra_082d0b850cda"),
                    350 => T("WeightSemiLight"),
                    400 => Loc.Translate("Normal"),
                    500 => Loc.T("SettingsExtra_45071a5253d1"),
                    600 => Loc.T("SettingsExtra_2bf10bd93047"),
                    700 => Loc.T("SettingsExtra_d9e0c418e412"),
                    800 => T("WeightExtraBold"),
                    900 => Loc.T("SettingsExtra_4334d7a873a0"),
                    950 => T("WeightExtraBlack"),
                    _ => value.ToString(),
                },
                CapturerTipsMode.Hints => T("CaptureHints"),
                CapturerTipsMode.Tips => T("CaptureTips"),
                CapturerTipsMode.Off => T("CaptureTipsOff"),
                TimeOptionUnit.Seconds => T("TimeSeconds"),
                TimeOptionUnit.Minutes => T("TimeMinutes"),
                TimeOptionUnit.Hours => T("TimeHours"),
                TimeOptionUnit.Days => T("TimeDays"),
                TimeOptionUnit.Weeks => T("TimeWeeks"),
                TimeOptionUnit.Months => T("TimeMonths"),
                TimeOptionUnit.Years => T("TimeYears"),
                EllipseForm.Full => Loc.T("EllipseForm_Full"),
                EllipseForm.HalfArc => Loc.T("EllipseForm_HalfArc"),
                EllipseForm.QuarterArc => Loc.T("EllipseForm_QuarterArc"),
                LineDashStyle.Solid => T("StyleDashSolid"),
                LineDashStyle.Dashed => T("StyleDashDashed"),
                LineDashStyle.Dotted => T("StyleDashDotted"),
                ObscureMode.Solid => T("StyleObscureSolid"),
                ObscureMode.Blur => Loc.T("Ui_Blur_cd83e673"),
                ObscureMode.Mosaic => Loc.T("VideoExtra_Mosaic_eede504"),
                _ => Loc.Translate(value.ToString()),
            };
        }
    }
}
