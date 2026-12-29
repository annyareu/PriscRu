using System;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Localization;

namespace Prisc.UI.Controls
{
    // One flyout for image-editor and on-screen toolbar; no additional toolbar button.
    internal static class BrushStyleMenu
    {
        internal static MenuFlyout Create(BrushInkStyle current, Action<BrushInkStyle> pick)
        {
            var menu = new MenuFlyout();
            foreach (var (style, key, icon) in new[]
            {
                (BrushInkStyle.Solid, "Brush_Style_Solid", "M4,8 L20,8 A4,4 0 0 1 20,16 L4,16 A4,4 0 0 1 4,8 Z"),
                (BrushInkStyle.Artistic, "Brush_Style_Artistic", "M2,15 C8,2 14,4 22,9 C14,8 8,19 2,15 Z"),
            })
            {
                var item = new MenuItem
                {
                    Header = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            new PathIcon { Data = Geometry.Parse(icon), Width = 20, Height = 20 },
                            new TextBlock { Text = Loc.T(key), VerticalAlignment = VerticalAlignment.Center },
                        },
                    },
                    ToggleType = MenuItemToggleType.Radio,
                    GroupName = "BrushStyle",
                    IsChecked = current == style,
                };
                Avalonia.Automation.AutomationProperties.SetName(item, Loc.T(key));
                item.Click += (_, _) => pick(style);
                menu.Items.Add(item);
            }
            return menu;
        }
    }
}
