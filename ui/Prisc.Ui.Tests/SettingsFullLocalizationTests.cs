using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Prisc.UI;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class SettingsFullLocalizationTests
    {
        [AvaloniaFact]
        public void Recent_filters_and_first_capture_prompt_match_selected_language_without_changing_filter_values()
        {
            var saved = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                // The exact control factory invoked by RecentSessionsPage, not a duplicate label list.
                var russian = RecentSessionsPage.BuildFilterBar();
                var filters = russian.Children.OfType<ToggleButton>().ToArray();
                Assert.Equal(new[] { "Все", "Изображения", "Записи", "Загрузки", "Избранное" },
                    filters.Select(f => f.Content as string));
                Assert.Equal(Enum.GetValues<RecentFilter>(), filters.Select(f => (RecentFilter)f.Tag));
                Assert.Equal("Снимков пока нет", RecentSessionsPage.NoCapturesTitle);
                Assert.Equal("Нажмите PrtScr или используйте значок в трее, чтобы сделать первый снимок экрана.", RecentSessionsPage.BuildEmptyHint("PrtScr"));
                Assert.Contains("Сделайте первый снимок", RecentSessionsPage.BuildEmptyHint(null));
                Assert.All(filters, f => Assert.Matches("[А-Яа-яЁё]", (string)ToolTip.GetTip(f)));

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
                var english = RecentSessionsPage.BuildFilterBar().Children.OfType<ToggleButton>().ToArray();
                Assert.Equal(new[] { "All", "Images", "Recordings", "Uploads", "Starred" }, english.Select(f => f.Content as string));
                Assert.Equal(filters.Select(f => f.Tag), english.Select(f => f.Tag));
                Assert.Equal("No captures yet", RecentSessionsPage.NoCapturesTitle);
                Assert.Equal("Press PrtScr or use the tray icon to take your first screenshot.", RecentSessionsPage.BuildEmptyHint("PrtScr"));
            }
            finally { CultureInfo.CurrentUICulture = saved; }
        }

        [AvaloniaFact]
        public void Enum_dropdown_translates_label_and_keeps_selected_model_value_and_user_text()
        {
            var saved = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                var control = new CompactDropDown { SelectedItem = RecentFilter.Recording };
                Assert.Equal(RecentFilter.Recording, control.SelectedItem);
                control.SelectedItem = Demo.Horizontal;
                Assert.Equal(Demo.Horizontal, control.SelectedItem);
                Assert.Matches("[А-Яа-яЁё]", (string)control.Content);
                control.SelectedItem = "Horizontal";
                Assert.Equal("Horizontal", control.Content); // arbitrary user text is never translated
            }
            finally { CultureInfo.CurrentUICulture = saved; }
        }

        private enum Demo { Horizontal }
    }
}
