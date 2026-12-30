using System;
using Avalonia.Controls;
using Prisc.Config;
using Prisc.Localization;

namespace Prisc.UI.Controls
{
    internal static class EraserMenu
    {
        internal static MenuFlyout Create(SettingsEditor settings, Action apply)
        {
            var menu = new MenuFlyout();
            foreach (bool whole in new[] { false, true })
            {
                var item = new MenuItem { Header = Loc.T(whole ? "Eraser_Whole" : "Eraser_Part"),
                    ToggleType = MenuItemToggleType.Radio, GroupName = "EraserMode",
                    IsChecked = settings.EraserWholeObjects == whole && (whole || !settings.EraserAllOverlays) };
                item.Click += (_, _) => { settings.EraserWholeObjects = whole; settings.EraserAllOverlays = false; apply(); };
                menu.Items.Add(item);
            }
            var all = new MenuItem { Header = Loc.T("Eraser_AllOverlays"),
                ToggleType = MenuItemToggleType.Radio, GroupName = "EraserMode",
                IsChecked = !settings.EraserWholeObjects && settings.EraserAllOverlays };
            all.Click += (_, _) => { settings.EraserWholeObjects = false; settings.EraserAllOverlays = true; apply(); };
            menu.Items.Add(all);
            var widths = new MenuItem { Header = Loc.T("Eraser_Width") };
            foreach (double width in new[] { 1d, 2d, 4d, 8d, 16d, 24d, 48d, 96d, 128d, 256d, 512d })
            {
                var item = new MenuItem { Header = width.ToString("0"), ToggleType = MenuItemToggleType.Radio,
                    GroupName = "EraserWidth", IsChecked = settings.EraserWidth == width };
                item.Click += (_, _) => { settings.EraserWidth = width; settings.EraserWholeObjects = false; apply(); };
                widths.Items.Add(item);
            }
            menu.Items.Add(widths);
            var shape = new MenuItem { Header = Loc.T("Eraser_Shape") };
            foreach (bool square in new[] {false,true})
            {
                var item = new MenuItem { Header = Loc.T(square ? "Eraser_Square" : "Eraser_Round"),
                    ToggleType = MenuItemToggleType.Radio, GroupName = "EraserShape", IsChecked = settings.EraserSquare == square };
                item.Click += (_, _) => { settings.EraserSquare = square; settings.EraserWholeObjects = false; apply(); };
                shape.Items.Add(item);
            }
            menu.Items.Add(shape);
            return menu;
        }
    }
}
