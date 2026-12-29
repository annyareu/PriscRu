using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class GeometryStyleBarTests
    {
        private static void Pump() => Dispatcher.UIThread.RunJobs();

        [AvaloniaTheory]
        [InlineData(ToolType.Rectangle)]
        [InlineData(ToolType.FilledRectangle)]
        [InlineData(ToolType.Ellipse)]
        [InlineData(ToolType.Line)]
        [InlineData(ToolType.Arrow)]
        [InlineData(ToolType.Measure)]
        public void ExplicitSelectionOnGeometry_ActualStyleControlsEditOnlyThatObject(ToolType tool)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            // The product has one application; each headless case has fresh resources.
            foreach (var name in new[] { "CompactDropDown", "ThemedDropDown", "CompactSpinner", "ThemedSpinner" })
            {
                var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
                Application.Current.Resources.MergedDictionaries.Add(
                    new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
            }

            var editor = SettingsRoot.Current.Editor;
            var defaults = editor.GetToolSettings(tool);
            defaults.ObjectColor = Colors.Red;
            defaults.LineWidth = 3;
            defaults.DashStyle = LineDashStyle.Solid;
            var canvas = new DrawingCanvas { Tool = tool, KeepDrawingToolSelected = true };
            Action<Color> changeColor = null;
            Color pickerSeed = default;
            var items = EditorWindow.BuildPropertyBarFields(canvas, editor, (_, color, apply) =>
            { pickerSeed = color; changeColor = apply; }).ToArray();
            var bar = new StackPanel { Width = 180, Spacing = 5 };
            foreach (var row in items) bar.Children.Add(row);
            var layout = new DockPanel();
            DockPanel.SetDock(bar, Dock.Left);
            layout.Children.Add(bar);
            layout.Children.Add(canvas);
            var root = new Window { Width = 1020, Height = 680, Content = layout };
            try
            {
                root.Show(); Pump();
                StackPanel Row(Skill skill) => items[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == skill)];
                void Draw(Point from, Point to, KeyModifiers modifiers = KeyModifiers.None)
                {
                    // Same routed pointer events as the image editor's drawing surface.
                    // Moving before release also verifies the gesture isn't a model-only fixture.
                    var surface = canvas.Children[0];
                    var pointer = new Pointer(42, PointerType.Mouse, true);
                    var begin = canvas.TranslatePoint(from, root).Value;
                    var end = canvas.TranslatePoint(to, root).Value;
                    surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, root, begin, 0,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                        modifiers, 1));
                    surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, root, end, 0,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
                    surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, root, end, 0,
                        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                        modifiers, MouseButton.Left));
                    Pump();
                }
                Point Body(GraphicBase shape) => shape is GraphicLine line
                    ? line.LineStart + (line.LineEnd - line.LineStart) * 0.25
                    : ((GraphicRectangle)shape).UnrotatedBounds.Center;

                Draw(new Point(120, 90), new Point(275, 200));
                Draw(new Point(420, 95), new Point(580, 195));
                Assert.Equal(2, canvas.GraphicsList.Count);
                var shape = canvas.GraphicsList[0];
                var other = canvas.GraphicsList[1];
                Assert.False(shape.IsSelected);
                Assert.False(other.IsSelected); // repeat creation is deliberately not auto-selection
                var otherWidth = other.LineWidth;
                var otherDash = other.DashStyle;

                // This UI suite deliberately uses Avalonia's mock drawing backend
                // (UseHeadlessDrawing=true); it cannot stroke-hit a real diagonal line.
                // The Skia-backed StickyEditorToolTests exercise actual canvas clicks on
                // all six shapes. On the mock only, use the production layers-panel
                // selection seam for lines so we can exercise the actual UI controls.
                var probe = new LineGeometry(new Point(0, 0), new Point(100, 50));
                bool strokeHitSupported = probe.StrokeContains(new Pen(Brushes.Black, 8), new Point(25, 12.5));
                if (shape is GraphicLine && !strokeHitSupported)
                {
                    canvas.SetPanelSelection(shape, false);
                    Pump();
                }
                else
                    Draw(Body(shape), Body(shape));
                Assert.Same(shape, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal(tool, canvas.Tool);
                Assert.Equal("Selection", canvas.SubjectType);

                var colorRow = Row(Skill.Color);
                Assert.True(colorRow.IsVisible);
                var swatch = colorRow.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("colorSwatch"));
                // The host normally supplies swatch dimensions with its window chrome styles.
                // This headless bar uses exactly the real field but without that chrome.
                swatch.Width = 22;
                swatch.Height = 18;
                root.UpdateLayout();
                var point = swatch.TranslatePoint(new Point(swatch.Bounds.Width / 2, swatch.Bounds.Height / 2), root).Value;
                root.MouseDown(point, MouseButton.Left);
                root.MouseUp(point, MouseButton.Left);
                Pump();
                Assert.NotNull(changeColor);
                Assert.Equal(Colors.Red, pickerSeed);
                changeColor(Colors.Blue);
                Pump();
                Assert.Equal(Colors.Blue, shape.ObjectColor);
                Assert.Equal(Colors.Red, other.ObjectColor);
                Assert.Equal(Colors.Red, defaults.ObjectColor);

                var strokeRow = Row(Skill.Stroke);
                if (tool == ToolType.FilledRectangle)
                    Assert.False(strokeRow.IsVisible);
                else
                {
                    Assert.True(strokeRow.IsVisible);
                    var spinner = strokeRow.Children.OfType<ThemedSpinner>().Single();
                    var entry = spinner.GetVisualDescendants().OfType<TextBox>()
                        .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
                    Assert.Equal(3d, spinner.Value);
                    entry.Focus();
                    root.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    root.KeyRelease(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    Pump();
                    Assert.Equal(4d, shape.LineWidth);
                    Assert.Equal(otherWidth, other.LineWidth);
                    Assert.Equal(3d, defaults.LineWidth);
                }

                var dashRow = Row(Skill.DashStyle);
                if (tool is ToolType.FilledRectangle or ToolType.Measure)
                    Assert.False(dashRow.IsVisible);
                else
                {
                    Assert.True(dashRow.IsVisible);
                    var picker = dashRow.Children.OfType<ThemedDropDown>().Single();
                    Assert.Equal(LineDashStyle.Solid, picker.SelectedItem);
                    picker.IsModern = true; Pump();
                    var combo = picker.GetVisualDescendants().OfType<ComboBox>().Single();
                    combo.Focus();
                    root.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                    root.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                    Pump();
                    Assert.NotEqual(LineDashStyle.Solid, shape.DashStyle);
                    Assert.Equal(picker.SelectedItem, shape.DashStyle);
                    Assert.Equal(otherDash, other.DashStyle);
                    Assert.Equal(LineDashStyle.Solid, defaults.DashStyle);
                }

                Assert.Same(shape, Assert.Single(canvas.GraphicsList.SelectedItems));
                Draw(new Point(400, 320), new Point(575, 435));
                Assert.Equal(3, canvas.GraphicsList.Count);
                var next = canvas.GraphicsList.Last();
                Assert.False(next.IsSelected);
                Assert.Equal(Colors.Red, next.ObjectColor);
                Assert.Equal(otherWidth, next.LineWidth);
                Assert.Equal(otherDash, next.DashStyle);
                Assert.Equal(tool, canvas.Tool);

                if (tool == ToolType.Rectangle)
                {
                    // The newly fixed multi-selection path uses those exact existing controls.
                    // Ctrl-click both shapes, choose the first shape's color (already blue),
                    // and spin the displayed width. Neither the third object nor the defaults
                    // should be edited, including when the picker returns the same value.
                    Draw(Body(shape), Body(shape));
                    Draw(Body(other), Body(other), KeyModifiers.Control);
                    Assert.Equal(2, canvas.SelectedCount);
                    Assert.Equal("Selection", canvas.SubjectType);
                    Assert.True(colorRow.IsVisible);
                    Assert.True(strokeRow.IsVisible);
                    changeColor = null;
                    root.UpdateLayout();
                    point = swatch.TranslatePoint(new Point(swatch.Bounds.Width / 2, swatch.Bounds.Height / 2), root).Value;
                    root.MouseDown(point, MouseButton.Left);
                    root.MouseUp(point, MouseButton.Left);
                    Pump();
                    Assert.NotNull(changeColor);
                    Assert.Equal(Colors.Blue, pickerSeed);
                    changeColor(Colors.Blue);
                    Pump();
                    Assert.Equal(Colors.Blue, other.ObjectColor);
                    Assert.Equal(Colors.Red, next.ObjectColor);
                    var spinner = strokeRow.Children.OfType<ThemedSpinner>().Single();
                    var entry = spinner.GetVisualDescendants().OfType<TextBox>()
                        .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
                    Assert.Equal(4d, spinner.Value);
                    entry.Focus();
                    root.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    root.KeyRelease(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    Pump();
                    Assert.Equal(5d, shape.LineWidth);
                    Assert.Equal(5d, other.LineWidth);
                    Assert.Equal(3d, next.LineWidth);
                    Assert.Equal(3d, defaults.LineWidth);
                    Assert.Equal(Colors.Red, defaults.ObjectColor);
                }
            }
            finally
            {
                root.Close();
                SettingsRoot.Current = previous;
            }
        }

        [AvaloniaTheory]
        [InlineData("ru", "Тень", "Тип кисти", "Обычная кисть", "Художественная кисть")]
        [InlineData("en", "Shadow", "Brush type", "Solid brush", "Artistic brush")]
        public void Property_bar_drives_one_shadow_and_brush_preference(string language, string shadow, string type, string solid, string artistic)
        {
            var previous = SettingsRoot.Current;
            var culture = CultureInfo.CurrentUICulture;
            SettingsRoot.Current = new SettingsRoot();
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
            // The desktop registers control themes once; each headless case has a new app.
            foreach (var name in new[] { "CompactDropDown", "ThemedDropDown" })
            {
                var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
                Application.Current.Resources.MergedDictionaries.Add(
                    new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
            }
            var editor = SettingsRoot.Current.Editor;
            var canvas = new DrawingCanvas { Tool = ToolType.Rectangle };
            var bar = new StackPanel();
            var items = EditorWindow.BuildPropertyBarFields(canvas, editor, (_, _, _) => { }).ToArray();
            foreach (var item in items) bar.Children.Add(item);
            var root = new Window { Width = 640, Height = 750, Content = bar };
            try
            {
                root.Show(); Pump();
                var toggle = items.SelectMany(i => i.Children).OfType<CheckBox>().Single();
                var box = (StackPanel)toggle.Parent;
                Assert.Equal(shadow, toggle.Content);
                Assert.True(box.IsVisible);
                Assert.True(toggle.IsChecked);
                var index = Array.IndexOf(items, box);
                Assert.Equal(Skill.DashStyle, ToolStyleFields.All[index - 1].Skill);
                var pt = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), root).Value;
                root.MouseDown(pt, MouseButton.Left); root.MouseUp(pt, MouseButton.Left); Pump();
                Assert.False(toggle.IsChecked);
                Assert.False(editor.GetToolSettings(ToolType.Rectangle).DropShadowEffect);
                canvas.Tool = ToolType.Ellipse;
                Assert.True(toggle.IsChecked);
                canvas.Tool = ToolType.FilledRectangle;
                Assert.False(box.IsVisible);

                canvas.Tool = ToolType.Brush;
                var pickerRow = items.Single(i => i.IsVisible && i.Children.OfType<TextBlock>().Any(t => t.Text == type));
                var picker = pickerRow.Children.OfType<ThemedDropDown>().Single();
                Assert.Equal(BrushInkStyle.Solid, picker.SelectedItem);
                Assert.Equal(solid, CompactDropDown.DropdownDisplay(picker.SelectedItem));
                picker.IsModern = true; Pump();
                var combo = picker.GetVisualDescendants().OfType<ComboBox>().Single();
                combo.Focus();
                root.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                root.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                Pump();
                Assert.Equal(BrushInkStyle.Artistic, editor.BrushStyle);
                Assert.Equal(artistic, CompactDropDown.DropdownDisplay(picker.SelectedItem));
                var menu = BrushStyleMenu.Create(editor.BrushStyle, s => editor.BrushStyle = s);
                var choices = menu.Items.OfType<MenuItem>().ToArray();
                Assert.True(choices[1].IsChecked);
                choices[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(BrushInkStyle.Solid, picker.SelectedItem);

                var stroke = new GraphicBrush(Avalonia.Media.Colors.Blue, 4, new Point(5, 5), BrushInkStyle.Artistic);
                canvas.GraphicsList.Add(stroke);
                canvas.Tool = ToolType.Pointer; stroke.IsSelected = true; Pump();
                Assert.False(pickerRow.IsVisible);
                Assert.False(box.IsVisible);
                Assert.Equal(BrushInkStyle.Artistic, stroke.InkStyle);
                var config = new ToolDefaultsList(editor);
                root.Content = config; Pump();
                void Expand(ToolType tool)
                {
                    var name = EditorWindow.GetToolLabel(tool).Value.DisplayName;
                    var header = config.GetVisualDescendants().OfType<Border>()
                        .Single(h => Avalonia.Automation.AutomationProperties.GetName(h) == name);
                    header.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                    Pump();
                }
                Expand(ToolType.Rectangle);
                Assert.False(config.GetVisualDescendants().OfType<CheckBox>().Single(c =>
                    Avalonia.Automation.AutomationProperties.GetName(c) == shadow).IsChecked);
                Expand(ToolType.Brush);
                var sharedPicker = config.GetVisualDescendants().OfType<ThemedDropDown>()
                    .Single(d => d.ItemsSource.Cast<object>().Any(v => v is BrushInkStyle));
                sharedPicker.SetCurrentValue(ThemedDropDown.SelectedItemProperty, BrushInkStyle.Artistic);
                Assert.Equal(BrushInkStyle.Artistic, editor.BrushStyle);
                Assert.True(config.HasChanges);
                config.ResetAll(); Pump();
                Assert.Equal(BrushInkStyle.Solid, editor.BrushStyle);
                Assert.True(editor.GetToolSettings(ToolType.Rectangle).DropShadowEffect);
                Assert.False(config.HasChanges);
            }
            finally
            {
                root.Close();
                SettingsRoot.Current = previous;
                CultureInfo.CurrentUICulture = culture;
            }
        }
    }
}
