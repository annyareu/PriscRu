using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ImageOpacityBarTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaFact]
    public void ActualPropertyBar_OpacitySpinnerEditsOnlySelectedImage_AndIsHiddenForShapes()
    {
        var before = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        foreach (var name in new[] { "CompactDropDown", "ThemedDropDown", "CompactSpinner", "ThemedSpinner" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }

        var dir = Directory.CreateTempSubdirectory();
        // Tiny, valid opaque PNG; no machine-local assets or clipboard required.
        var path = Path.Combine(dir.FullName, "pixel.png");
        File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));
        var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
        var first = new GraphicImage(path, new Rect(0, 0, 30, 30), default, angle: 23);
        var second = new GraphicImage(path, new Rect(40, 0, 30, 30), default) { OpacityPercent = 61 };
        var shape = new GraphicRectangle(Colors.Black, 1, new Rect(80, 0, 30, 30));
        canvas.GraphicsList.Add(first);
        canvas.GraphicsList.Add(second);
        canvas.GraphicsList.Add(shape);

        var fields = EditorWindow.BuildPropertyBarFields(canvas, SettingsRoot.Current.Editor, (_, _, _) => { }).ToArray();
        var bar = new StackPanel { Width = 180, Spacing = 5 };
        foreach (var row in fields) bar.Children.Add(row);
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(canvas);
        var window = new Window { Width = 800, Height = 600, Content = layout };
        var item = fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.ImageOpacity)];
        var spinner = item.Children.OfType<ThemedSpinner>().Single();
        try
        {
            window.Show(); Pump();
            Assert.False(item.IsVisible);
            canvas.SetPanelSelection(first, false); Pump();
            Assert.True(item.IsVisible);
            Assert.Equal(100d, spinner.Value);
            Assert.Equal(0d, spinner.Min);
            Assert.Equal(100d, spinner.Max);
            Assert.Equal("%", spinner.Suffix);
            var entry = spinner.GetVisualDescendants().OfType<TextBox>()
                .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
            Assert.True(entry.Focus()); Pump();
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
            window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
            Pump();
            Assert.Equal(99d, first.OpacityPercent);
            Assert.Equal(61d, second.OpacityPercent);
            Assert.Equal(23d, first.Angle);

            canvas.SetPanelSelection(second, false); Pump();
            Assert.Equal(61d, spinner.Value);
            canvas.SetPanelSelection(shape, false); Pump();
            Assert.False(item.IsVisible);
            canvas.SetPanelSelection(first, false); Pump();
            Assert.Equal(99d, spinner.Value);
        }
        finally
        {
            window.Close();
            dir.Delete(true);
            SettingsRoot.Current = before;
        }
    }
}
