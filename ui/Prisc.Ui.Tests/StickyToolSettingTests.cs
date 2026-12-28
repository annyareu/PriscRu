using System.ComponentModel;
using System.Globalization;
using Prisc.Config;
using Prisc.Localization;
using Xunit;

namespace Prisc.Ui.Tests
{
    public sealed class StickyToolSettingTests
    {
        [Fact]
        public void Image_editor_setting_defaults_on_but_can_be_disabled_and_is_localized()
        {
            var settings = new SettingsEditor();
            Assert.True(settings.KeepDrawingToolSelected);
            settings.KeepDrawingToolSelected = false;
            Assert.False(settings.KeepDrawingToolSelected);
            var property = TypeDescriptor.GetProperties(settings)[nameof(SettingsEditor.KeepDrawingToolSelected)];
            Assert.NotNull(property);
            Assert.Equal("Image Editor", property.Category);
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                Assert.Equal("Сохранять выбранный инструмент", Loc.Translate(property.DisplayName));
                Assert.Contains("Escape", Loc.Translate(property.Description));
                Assert.Contains("инструмент", Loc.Translate(property.Description));
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                Assert.Equal(property.DisplayName, Loc.Translate(property.DisplayName));
                Assert.Equal(property.Description, Loc.Translate(property.Description));
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }
    }
}
