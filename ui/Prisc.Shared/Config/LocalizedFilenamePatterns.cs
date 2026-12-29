using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Prisc.Config
{
    /// <summary>UI-language-specific defaults, not OS formatting: native capture and managed
    /// output still render the explicit .NET filename format with the invariant culture.</summary>
    public static class LocalizedFilenamePatterns
    {
        public const string RussianDefault = "dd.MM.yyyy HH-mm-ss";

        public static string GetDefault(CultureInfo culture = null) =>
            (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "ru"
                ? RussianDefault : SharedDefaults.DefaultFilenamePattern;

        public static string Resolve(string pattern, CultureInfo culture = null) =>
            String.IsNullOrWhiteSpace(pattern) ? GetDefault(culture) : pattern;

        /// <summary>A literal suffix such as .png/.mp4 is removed before rendering.
        /// Date tokens after the last dot are NOT an extension (dd.MM.yyyy HH-mm-ss).
        /// Matches the native capturer's suffix rule.</summary>
        public static string StripExtension(string pattern)
        {
            var name = Path.GetFileName(pattern);
            var extension = Path.GetExtension(name);
            const string dateTokens = "dMyHhmsfFtgzK";
            var suffix = extension?.TrimStart('.');
            if (!String.IsNullOrEmpty(suffix) && suffix.Any(c => dateTokens.Contains(c))
                && suffix.All(c => dateTokens.Contains(c) || Char.IsWhiteSpace(c) || c is '-' or '_' or ':' or '%'))
                return name;
            return Path.GetFileNameWithoutExtension(name);
        }

        internal static bool IsLegacyDefault(string pattern) =>
            String.IsNullOrWhiteSpace(pattern) || pattern == SharedDefaults.DefaultFilenamePattern;

        public static void ApplyLanguage(SettingsRoot root, CultureInfo culture)
        {
            root?.Capture.ApplyFilenamePatternLanguage(culture);
            root?.Recording.ApplyFilenamePatternLanguage(culture);
        }
    }
}
