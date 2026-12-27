using System;
using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace Prisc
{
    // Only display text lives here. Provider names, wire values and configuration keys stay as-is.
    internal static class UploadText
    {
        internal static ResourceManager Resources { get; } = new(
            "Prisc.Upload.Localization.UploadExtra", typeof(UploadText).Assembly);

        internal static string T(string key, params object[] arguments)
        {
            var value = Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
            return arguments.Length == 0 ? value : String.Format(CultureInfo.CurrentCulture, value, arguments);
        }

        // The Catbox exception handler originally matched the English HTML-error marker.
        // Match either supported localized marker, including one produced before a UI language change.
        internal static int HtmlErrorIndex(string message)
        {
            foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("ru") })
            {
                var marker = Resources.GetString("UploadExtra_HtmlMarker", culture);
                var index = message.IndexOf(marker, StringComparison.Ordinal);
                if (index >= 0) return index;
            }
            return -1;
        }
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    internal sealed class UploadDescriptionAttribute(string resourceKey) : DescriptionAttribute(resourceKey)
    {
        public override string Description => UploadText.T(base.Description);
    }

    [AttributeUsage(AttributeTargets.Property)]
    internal sealed class UploadDisplayNameAttribute(string resourceKey) : DisplayNameAttribute(resourceKey)
    {
        public override string DisplayName => UploadText.T(base.DisplayName);
    }
}
