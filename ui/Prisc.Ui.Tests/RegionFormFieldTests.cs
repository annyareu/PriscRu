using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public sealed class RegionFormFieldTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneActualSharedFormFieldIsVisibleOnlyForOAndGAndRemembersSelection(bool modern)
    {
        var prior = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        foreach (var name in new[] { "CompactDropDown", "ThemedDropDown" })
        {
            var uri = new System.Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }
        var editor = SettingsRoot.Current.Editor;
        var canvas = new DrawingCanvas { Tool = ToolType.Pixelate };
        int saves = 0;
        var row = EditorWindow.BuildRegionFormField(canvas, editor, () => saves++, out var refresh);
        var picker = row.Children.OfType<ThemedDropDown>().Single();
        picker.IsModern = modern;
        var panel = new StackPanel(); panel.Children.Add(row); panel.Children.Add(canvas);
        var window = new Window { Width = 600, Height = 400, Content = panel };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            Assert.True(row.IsVisible);
            Assert.Equal(EditorText.T("Extra_RegionFormRectangle"), picker.SelectedItem.ToString());
            Assert.False(editor.UsePolygonRegions);
            Assert.False(canvas.UsePolygonRegions);
            var options = picker.ItemsSource.Cast<object>().ToArray();
            picker.SelectedItem = options[1]; Dispatcher.UIThread.RunJobs();
            Assert.True(editor.UsePolygonRegions);
            Assert.True(canvas.UsePolygonRegions);
            Assert.Equal(1, saves);
            canvas.Tool = ToolType.ImageRegion;
            Assert.True(row.IsVisible);
            Assert.Equal(EditorText.T("Extra_RegionFormPolygon"), picker.SelectedItem.ToString());
            canvas.Tool = ToolType.Pointer;
            Assert.False(row.IsVisible);
            canvas.Tool = ToolType.Pixelate;
            Assert.True(row.IsVisible);
            editor.UsePolygonRegions = false; canvas.UsePolygonRegions = false; refresh();
            Assert.Equal(EditorText.T("Extra_RegionFormRectangle"), picker.SelectedItem.ToString());
            Assert.Equal(1, saves);
        }
        finally { window.Close(); SettingsRoot.Current = prior; }
    }
}
