using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class ImageEditorEraserFieldsTests
{
    static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(EditorLayout.Compact)]
    [InlineData(EditorLayout.Modern)]
    public void ActualEditorShowsOnlyWidthShapeStepAndEditsTheSharedSettings(EditorLayout chrome)
    {
        var old = SettingsRoot.Current;
        var culture = CultureInfo.CurrentUICulture;
        var dir = Directory.CreateTempSubdirectory("prisc-editor-eraser-");
        using var session = new SessionInfo(Path.Combine(dir.FullName, "session.json"));
        EditorWindow window = null;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
            SettingsRoot.Current = new SettingsRoot();
            var settings = SettingsRoot.Current.Editor;
            settings.EditorLayout = chrome;
            settings.EraserWidth = 19;
            // Deliberately seed the overlay's old whole-object mode. The editor must not
            // write these mode flags just because it entered the eraser or adjusted a field.
            settings.EraserWholeObjects = true;
            settings.EraserAllOverlays = false;
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
            foreach (var name in new[] { "ToolButton", "CompactSpinner", "ThemedSpinner", "CompactDropDown", "ThemedDropDown" })
            {
                var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
                Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }
            window = new EditorWindow(session) { Width = 1120, Height = 940 };
            window.Show(); Pump();
            var canvas = window.FindControl<DrawingCanvas>("drawingCanvas")!;
            var bar = window.FindControl<DockAndWrapPanel>("PropertiesBar")!;
            var scroll = window.FindControl<ScrollViewer>("PropertyScroll")!;
            var eraser = window.GetVisualDescendants().OfType<ToolButton>()
                .Single(x => Equals(x.CommandParameter, ToolType.Eraser.ToString()));
            var width = bar.GetVisualDescendants().OfType<ThemedSpinner>()
                .Single(s => AutomationProperties.GetName(s) == Loc.T("Eraser_Width"));
            var shape = bar.GetVisualDescendants().OfType<ThemedDropDown>()
                .Single(s => AutomationProperties.GetName(s) == Loc.T("Eraser_Shape"));
            var step = Assert.Single(bar.Children.OfType<KeyboardStrokeStepField>());
            Assert.False(width.IsEffectivelyVisible);
            Assert.False(shape.IsEffectivelyVisible);
            var centre = eraser.TranslatePoint(new Point(eraser.Bounds.Width / 2, eraser.Bounds.Height / 2), window)!.Value;
            var hit = window.InputHitTest(centre) as Visual;
            Assert.True(hit != null && hit.GetSelfAndVisualAncestors().Contains(eraser));
            window.MouseMove(centre);
            window.MouseDown(centre, MouseButton.Left); window.MouseUp(centre, MouseButton.Left); Pump();
            Assert.Equal(ToolType.Eraser, canvas.Tool);
            var right = new PointerPressedEventArgs(eraser, new Pointer(27, PointerType.Mouse, true), window, centre, 0,
                new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
                KeyModifiers.None, 1);
            eraser.RaiseEvent(right); Pump();
            Assert.False(right.Handled);

            Control GroupFor(Control field) => bar.Children.Single(c =>
                ReferenceEquals(c, field) || c.GetVisualDescendants().Contains(field));
            var widthGroup = GroupFor(width);
            var shapeGroup = GroupFor(shape);
            Assert.Equal("Толщина\nластика", widthGroup.GetVisualDescendants().OfType<TextBlock>()
                .First(b => b.Text == Loc.T("Editor_Eraser_WidthBar")).Text);
            Assert.Equal("Форма", shapeGroup.GetVisualDescendants().OfType<TextBlock>()
                .First(b => b.Text == Loc.T("Eraser_Shape")).Text);
            var visibleControls = bar.Children.Where(c => c.IsEffectivelyVisible).ToArray();
            Assert.Equal(new[] { widthGroup, shapeGroup, step },
                visibleControls.Where(c => c.GetVisualDescendants().OfType<ThemedSpinner>().Any() ||
                    c.GetVisualDescendants().OfType<ThemedDropDown>().Any()).ToArray());
            Assert.Equal(new[] { "Круг", "Квадрат" }, shape.ItemsSource.Cast<string>().ToArray());
            Assert.Equal(1d, width.Min); Assert.Equal(512d, width.Max); Assert.Equal(1d, width.SpinAmount);
            Assert.Equal("px", width.Suffix);
            Assert.Equal(19, width.Value);

            void AssertLayout(double windowWidth)
            {
                window.Width = windowWidth; window.UpdateLayout(); Pump();
                Assert.True(width.IsEffectivelyVisible && shape.IsEffectivelyVisible && step.IsEffectivelyVisible);
                Assert.True(width.Bounds.Width > 0 && width.Bounds.Height > 0);
                Assert.True(shape.Bounds.Width > 0 && shape.Bounds.Height > 0);
                var w = widthGroup.TranslatePoint(default, bar)!.Value;
                var s = shapeGroup.TranslatePoint(default, bar)!.Value;
                var k = step.TranslatePoint(default, bar)!.Value;
                Assert.True(w.X < s.X && s.X < k.X);
                foreach (var group in new[] { widthGroup, shapeGroup, step })
                {
                    Assert.True(group.Bounds.Width >= group.DesiredSize.Width - group.Margin.Left - group.Margin.Right - 1);
                    Assert.True(group.Bounds.Height > 0);
                    var pos = group.TranslatePoint(default, scroll)!.Value;
                    Assert.True(pos.X + group.Bounds.Width <= scroll.Extent.Width + 1);
                }
                var label = widthGroup.GetVisualDescendants().OfType<TextBlock>().First(b => b.Text == Loc.T("Editor_Eraser_WidthBar"));
                Assert.True(label.Bounds.Height >= 27);
                Assert.True(label.DesiredSize.Width <= widthGroup.Bounds.Width + 1);
            }
            AssertLayout(1120);
            AssertLayout(550);
            var input = Assert.Single(width.GetVisualDescendants().OfType<TextBox>(), c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
            void EnterWidth(string value)
            {
                Assert.True(input.Focus()); input.SelectAll(); window.KeyTextInput(value);
                window.KeyPress(Key.Enter, 0, PhysicalKey.Enter, "");
                window.KeyRelease(Key.Enter, 0, PhysicalKey.Enter, ""); Pump();
            }
            EnterWidth("37"); Assert.Equal(37, settings.EraserWidth);
            var up = width.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible &&
                (b.Name?.Contains("Increase", StringComparison.OrdinalIgnoreCase) == true ||
                 b.Name?.Contains("Up", StringComparison.OrdinalIgnoreCase) == true));
            up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, up)); Pump();
            Assert.Equal(38, settings.EraserWidth);
            Assert.True(input.Focus());
            var wheel = new PointerWheelEventArgs(input, new Pointer(42, PointerType.Mouse, true), window,
                input.TranslatePoint(new Point(2, 2), window)!.Value, 100, default, 0, new Vector(0, -1));
            input.RaiseEvent(wheel); Pump(); Assert.Equal(37, settings.EraserWidth);
            EnterWidth("1"); Assert.Equal(1, settings.EraserWidth);
            EnterWidth("512"); Assert.Equal(512, settings.EraserWidth);
            if (chrome == EditorLayout.Compact)
                shape.GetVisualDescendants().OfType<CompactDropDown>().Single().SelectedItem = "Квадрат";
            else
                shape.GetVisualDescendants().OfType<ComboBox>().Single().SelectedItem = "Квадрат";
            Pump(); Assert.True(settings.EraserSquare);
            Assert.True(settings.EraserWholeObjects);
            Assert.False(settings.EraserAllOverlays);
            settings.EraserWidth = 64; settings.EraserSquare = false; Pump();
            Assert.Equal(64, width.Value); Assert.Equal("Круг", shape.SelectedItem);
            canvas.Tool = ToolType.Ellipse; Pump();
            Assert.False(width.IsEffectivelyVisible); Assert.False(shape.IsEffectivelyVisible);
            Assert.True(step.IsEffectivelyVisible);
        }
        finally
        {
            window?.Close(); CultureInfo.CurrentUICulture = culture;
            SettingsRoot.Current = old; dir.Delete(true);
        }
    }
}
