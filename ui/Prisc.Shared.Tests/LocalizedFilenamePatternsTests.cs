using System;
using System.Globalization;
using System.IO;
using Prisc.Config;
using Xunit;

namespace Prisc.Shared.Tests
{
    public sealed class LocalizedFilenamePatternsTests
    {
        [Fact]
        public void Default_patterns_use_Russian_day_first_without_changing_English()
        {
            var ru = CultureInfo.GetCultureInfo("ru-RU");
            var en = CultureInfo.GetCultureInfo("en-US");
            var sample = new DateTime(2025, 12, 11, 6, 44, 55);
            Assert.Equal("dd.MM.yyyy HH-mm-ss", LocalizedFilenamePatterns.GetDefault(ru));
            Assert.Equal("yyyy-MM-dd HH-mm-ss", LocalizedFilenamePatterns.GetDefault(en));
            Assert.Equal("11.12.2025 06-44-55", sample.ToString(LocalizedFilenamePatterns.StripExtension(LocalizedFilenamePatterns.GetDefault(ru)), CultureInfo.InvariantCulture));
            Assert.Equal("11.12.2025 06-44-55", sample.ToString(LocalizedFilenamePatterns.StripExtension("dd.MM.yyyy HH-mm-ss.mp4"), CultureInfo.InvariantCulture));
            Assert.Equal("11.12.2025", sample.ToString(LocalizedFilenamePatterns.StripExtension("dd.MM.yyyy"), CultureInfo.InvariantCulture));
            Assert.Equal("2025.12.11", sample.ToString(LocalizedFilenamePatterns.StripExtension("yyyy.MM.dd"), CultureInfo.InvariantCulture));
            Assert.Equal("2025-12-11 06-44-55", sample.ToString(LocalizedFilenamePatterns.StripExtension(LocalizedFilenamePatterns.GetDefault(en)), CultureInfo.InvariantCulture));
            var settings = new SettingsRoot();
            LocalizedFilenamePatterns.ApplyLanguage(settings, ru);
            Assert.Equal("dd.MM.yyyy HH-mm-ss", settings.Capture.FilenamePattern);
            Assert.Equal("dd.MM.yyyy HH-mm-ss", settings.Recording.FilenamePattern);
            LocalizedFilenamePatterns.ApplyLanguage(settings, en);
            Assert.Equal("yyyy-MM-dd HH-mm-ss", settings.Capture.FilenamePattern);
            Assert.Equal("yyyy-MM-dd HH-mm-ss", settings.Recording.FilenamePattern);
        }

        [Fact]
        public void Legacy_default_migrates_but_custom_template_survives_language_and_roundtrip()
        {
            var ru = CultureInfo.GetCultureInfo("ru-RU");
            var en = CultureInfo.GetCultureInfo("en-US");
            var dir = Path.Combine(Path.GetTempPath(), "PriscFilenameTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "settings.json");
            var prior = CultureInfo.CurrentUICulture;
            try
            {
                File.WriteAllText(path, """{"Capture":{"FilenamePattern":"yyyy-MM-dd HH-mm-ss"},"Recording":{"FilenamePattern":"'my video' yyyy"}}""");
                var settings = SettingsService.Load(path);
                LocalizedFilenamePatterns.ApplyLanguage(settings, ru);
                Assert.Equal("dd.MM.yyyy HH-mm-ss", settings.Capture.FilenamePattern);
                Assert.Equal("'my video' yyyy", settings.Recording.FilenamePattern);
                Assert.True(settings.Capture.FilenamePatternFollowsLanguage);
                Assert.False(settings.Recording.FilenamePatternFollowsLanguage);

                // Explicitly selecting the English format in Russian UI is a custom setting,
                // even though it equals the old pre-localization default.
                CultureInfo.CurrentUICulture = ru;
                settings.Capture.FilenamePattern = "yyyy-MM-dd HH-mm-ss";
                Assert.False(settings.Capture.FilenamePatternFollowsLanguage);
                SettingsService.Save(settings, path);
                settings = SettingsService.Load(path);
                LocalizedFilenamePatterns.ApplyLanguage(settings, ru);
                Assert.Equal("yyyy-MM-dd HH-mm-ss", settings.Capture.FilenamePattern);
                Assert.False(settings.Capture.FilenamePatternFollowsLanguage);
                LocalizedFilenamePatterns.ApplyLanguage(settings, en);
                Assert.Equal("'my video' yyyy", settings.Recording.FilenamePattern);
            }
            finally
            {
                CultureInfo.CurrentUICulture = prior;
                Directory.Delete(dir, true);
            }
        }
    }
}
