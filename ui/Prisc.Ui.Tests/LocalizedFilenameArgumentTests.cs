using System.Globalization;
using System.Linq;
using Prisc.Config;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    public sealed class LocalizedFilenameArgumentTests
    {
        [Theory]
        [InlineData("ru-RU", "dd.MM.yyyy HH-mm-ss")]
        [InlineData("en-US", null)]
        public void Native_capture_gets_localized_pattern_only_when_needed(string language, string expected)
        {
            var root = new SettingsRoot();
            root.General.UseSystemAccentColor = false;
            var culture = CultureInfo.GetCultureInfo(language);
            var cold = CaptureArguments.Build("session", root, CaptureMode.Region, uiCulture: culture).ToList();
            var warm = CaptureArguments.BuildStandby("sessions", root, uiCulture: culture).ToList();
            foreach (var args in new[] { cold, warm })
            {
                var idx = args.IndexOf("--filename-pattern");
                if (expected == null)
                    Assert.Equal(-1, idx);
                else
                {
                    Assert.True(idx >= 0 && idx + 1 < args.Count);
                    Assert.Equal(expected, args[idx + 1]);
                }
            }

            root.Capture.FilenamePattern = "'project' yyyy-MM-dd";
            var custom = CaptureArguments.Build("session", root, CaptureMode.Region, uiCulture: culture).ToList();
            Assert.Equal("'project' yyyy-MM-dd", custom[custom.IndexOf("--filename-pattern") + 1]);
        }
    }
}
