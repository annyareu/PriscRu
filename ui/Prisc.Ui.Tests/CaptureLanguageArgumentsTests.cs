using System;
using System.Globalization;
using System.Linq;
using Prisc;
using Prisc.Config;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class CaptureLanguageArgumentsTests
    {
        [Theory]
        [InlineData("ru-RU", "ru")]
        [InlineData("en-US", "en")]
        [InlineData("de-DE", "en")]
        public void Culture_is_forwarded_to_cold_and_warm_capture(string culture, string expected)
        {
            var root = new SettingsRoot();
            root.General.UseSystemAccentColor = false;
            var uiCulture = CultureInfo.GetCultureInfo(culture);
            var cold = CaptureArguments.Build("session", root, CaptureMode.Region, uiCulture: uiCulture).ToList();
            var warm = CaptureArguments.BuildStandby("sessions", root, uiCulture: uiCulture).ToList();
            foreach (var args in new[] { cold, warm })
            {
                int index = args.IndexOf("--ui-language");
                Assert.True(index >= 0 && index + 1 < args.Count);
                Assert.Equal(expected, args[index + 1]);
                Assert.Equal(1, args.Count(a => a == "--ui-language"));
            }
        }
    }
}
