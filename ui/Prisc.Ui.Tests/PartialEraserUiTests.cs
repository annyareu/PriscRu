using System;
using System.Linq;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Prisc.Config;
using Prisc.UI.Controls;
using Prisc.UI.DrawOnScreen;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class PartialEraserUiTests
{
    [AvaloniaFact]
    public void OneEraserPerToolbar_ActualModeMenuSwitchesAndWidthDefaultsToPartial()
    {
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        var settings = new SettingsEditor();
        Assert.False(settings.EraserWholeObjects);
        Assert.Equal(24, settings.EraserWidth);
        Assert.Single(ToolbarConfig.ResolveToolbarOrder(settings), x => x == ToolType.Eraser);
        Assert.Single(DrawPalette.Tools, x => x == ToolType.Eraser);
        var registry = (Array)typeof(EditorWindow).GetField("ToolRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var entry = Assert.Single(registry.Cast<object>(), x =>
            (ToolType)x.GetType().GetField("Tool")!.GetValue(x)! == ToolType.Eraser);
        Assert.Equal(Key.X, (Key)entry.GetType().GetField("Shortcut")!.GetValue(entry)!);
        Assert.Equal(Key.X, DrawHotkeys.Tool(ToolType.Eraser).Key);
        int changes = 0;
        var menu = EraserMenu.Create(settings, () => changes++);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.True(items[0].IsChecked);
        items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(settings.EraserWholeObjects); Assert.Equal(1, changes);
        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.False(settings.EraserWholeObjects); Assert.True(settings.EraserAllOverlays);
        Assert.Equal(2, changes);
        var widths = items[3].Items.OfType<MenuItem>().ToArray();
        widths[4].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.False(settings.EraserWholeObjects); Assert.Equal(16, settings.EraserWidth); Assert.True(settings.EraserAllOverlays); Assert.Equal(3, changes);
        widths[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(1,settings.EraserWidth);
        var shapes=items[4].Items.OfType<MenuItem>().ToArray();
        shapes[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(settings.EraserSquare);
        Assert.True(settings.EraserAllOverlays);
    }
    [Fact]
    public void ActualEditorEraserTooltipDescribesTopFields_InRussianAndEnglish()
    {
        var registry=(Array)typeof(EditorWindow).GetField("ToolRegistry", BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        var entry=Assert.Single(registry.Cast<object>(),x=>(ToolType)x.GetType().GetField("Tool")!.GetValue(x)! == ToolType.Eraser);
        var previous=System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            foreach(var name in new[]{"ru-RU","en-US"})
            {
                System.Globalization.CultureInfo.CurrentUICulture=System.Globalization.CultureInfo.GetCultureInfo(name);
                var description=(string)entry.GetType().GetProperty("Description")!.GetValue(entry)!;
                var tips=(string[])entry.GetType().GetProperty("Bullets")!.GetValue(entry)!;
                Assert.Equal(Prisc.Localization.Loc.T("Editor_Eraser_BarDescription"),description);
                Assert.Null(tips);
                if (name == "ru-RU")
                {
                    Assert.Contains("маски", description);
                    Assert.Contains("верхней панели", description);
                }
                else
                {
                    Assert.Contains("effects", description);
                    Assert.Contains("bar above", description);
                }
            }
        }
        finally {System.Globalization.CultureInfo.CurrentUICulture=previous;}
    }

}
