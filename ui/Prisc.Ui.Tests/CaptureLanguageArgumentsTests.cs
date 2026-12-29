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
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Telegram_and_cloud_upload_are_independent_for_cold_and_warm_capture(bool cloud, bool telegram)
        {
            var root = new SettingsRoot();
            root.General.UseSystemAccentColor = false;
            root.Uploads.Mode = cloud ? UploadsMode.On : UploadsMode.Off;
            root.Uploads.TelegramEnabled = telegram;
            root.Capture.UploadButtonVisible = true;
            var culture = CultureInfo.GetCultureInfo("ru-RU");
            var cold = CaptureArguments.Build("session", root, CaptureMode.Region, uiCulture: culture).ToList();
            var warm = CaptureArguments.BuildStandby("sessions", root, uiCulture: culture).ToList();
            foreach (var args in new[] { cold, warm })
            {
                Assert.Equal(!telegram, args.Contains("--no-telegram"));
                Assert.Equal(!cloud, args.Contains("--no-upload"));
            }
        }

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
