using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Prisc.Config;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class CustomizeToolbarPopupTests
    {
        [Fact]
        public void PopupFitsLogicalWorkAreaAtHighDpi()
        {
            Assert.Equal(new Size(620, 832), CustomizeToolbarPopup.SizeForWorkArea(
                new PixelRect(0, 0, 1920, 1080), 1.25));
            Assert.Equal(new Size(368, 368), CustomizeToolbarPopup.SizeForWorkArea(
                new PixelRect(0, 0, 600, 600), 1.5));
        }

        [AvaloniaFact]
        public void NarrowPopupStacksAndWrapsFullToolNamesAndButtons()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            try
            {
                const string region = "Перемещение / удаление выделенной области";
                var popup = new CustomizeToolbarPopup
                {
                    ItemsProvider = () => new[]
                    {
                        new CustomizeToolbarItem("ImageRegion", region, true),
                        new CustomizeToolbarItem("Pointer", "Выделение элементов", true, false),
                    },
                };
                popup.ApplyPopupSize(new Size(620, 650));
                popup.Rebuild();

                var root = popup.FindControl<Border>("popupRoot");
                var scroll = popup.FindControl<ScrollViewer>("popupScroll");
                var settings = popup.FindControl<StackPanel>("settingsColumn");
                var tools = popup.FindControl<StackPanel>("toolsColumn");
                var divider = popup.FindControl<Rectangle>("columnDivider");
                Assert.Equal(620d, root.Width);
                Assert.Equal(2, Grid.GetColumn(settings));
                Assert.Equal(1, Grid.GetRow(tools));
                Assert.True(divider.IsVisible);

                popup.ApplyPopupSize(new Size(330, 420));
                Assert.Equal(330d, root.Width);
                Assert.Equal(420d, root.MaxHeight);
                Assert.Equal(0, Grid.GetColumn(settings));
                Assert.Equal(3, Grid.GetColumnSpan(settings));
                Assert.Equal(2, Grid.GetRow(tools));
                Assert.Equal(3, Grid.GetColumnSpan(tools));
                Assert.False(divider.IsVisible);
                Assert.Equal(ScrollBarVisibility.Auto, scroll.VerticalScrollBarVisibility);
                Assert.Equal(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
                foreach (var name in new[] { "btnResetOrder", "btnEditDefaults" })
                {
                    var button = popup.FindControl<Button>(name);
                    Assert.True(Double.IsNaN(button.Height));
                    Assert.Equal(TextWrapping.Wrap, Assert.IsType<TextBlock>(button.Content).TextWrapping);
                }
                var rows = popup.FindControl<StackPanel>("rowsHost").Children.OfType<Grid>().ToArray();
                var check = Assert.Single(rows[0].Children.OfType<CheckBox>());
                var label = Assert.IsType<TextBlock>(check.Content);
                Assert.Equal(region, label.Text);
                Assert.Equal(TextWrapping.Wrap, label.TextWrapping);
                Assert.Equal(region, AutomationProperties.GetName(check));
                Assert.True(Double.IsNaN(rows[0].Height));
                Assert.Equal(28d, rows[0].MinHeight);
                var pointer = Assert.Single(rows[1].Children.OfType<CheckBox>());
                Assert.False(pointer.IsEnabled);

                // Repeated visibility changes from the same checkbox reach the original host
                // key. The label is its content (not a separate, inert cell).
                var changes = new List<(string, bool)>();
                popup.VisibilityChanged += (_, e) => changes.Add((e.Key, e.IsVisible));
                check.IsChecked = false;
                check.IsChecked = true;
                Assert.Equal(new[] { ("ImageRegion", false), ("ImageRegion", true) }, changes);

                // Restore wide layout using the same rows; reorder grips/keys and controls
                // remain alive, and settings are not recreated or rebuilt on resize.
                popup.ApplyPopupSize(new Size(620, 650));
                Assert.Equal(2, Grid.GetColumn(settings));
                Assert.Equal(1, Grid.GetRow(tools));
                Assert.Equal(1, Grid.GetColumnSpan(tools));
                Assert.True(divider.IsVisible);
                Assert.Same(check, Assert.Single(rows[0].Children.OfType<CheckBox>()));
            }
            finally { SettingsRoot.Current = previous; }
        }
    }
}
