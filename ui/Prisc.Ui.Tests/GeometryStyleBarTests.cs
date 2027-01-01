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

                var headRow = Row(Skill.ArrowHead);
                var headSizeRow = Row(Skill.ArrowHeadSize);
                Assert.Equal(tool == ToolType.Arrow, headRow.IsVisible);
                Assert.Equal(tool == ToolType.Arrow, headSizeRow.IsVisible);
                if (shape is GraphicArrow selectedArrow)
                {
                    var picker = headRow.Children.OfType<ThemedDropDown>().Single();
                    Assert.Equal(new[]{ ArrowHeadStyle.Tapered, ArrowHeadStyle.Open, ArrowHeadStyle.DoubleEnded, ArrowHeadStyle.StraightFilled }, picker.ItemsSource.Cast<ArrowHeadStyle>().ToArray());
                    Assert.Equal(ArrowHeadStyle.Tapered, picker.SelectedItem);
                    picker.IsModern = true; Pump();
                    var combo = picker.GetVisualDescendants().OfType<ComboBox>().Single();
                    combo.Focus();
                    root.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                    root.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
                    Pump();
                    Assert.Equal(ArrowHeadStyle.Open, selectedArrow.HeadStyle);
                    Assert.Equal(ArrowHeadStyle.Tapered, ((GraphicArrow)other).HeadStyle);
                    Assert.Equal(ArrowHeadStyle.Tapered, defaults.ArrowHeadStyle);
                    Assert.NotEqual(LineDashStyle.Solid, selectedArrow.DashStyle); // separate field
                    var originalDash = selectedArrow.DashStyle;
                    picker.SetCurrentValue(ThemedDropDown.SelectedItemProperty, ArrowHeadStyle.StraightFilled);
                    Pump();
                    Assert.Equal(ArrowHeadStyle.StraightFilled, selectedArrow.HeadStyle);
                    var sizeSpinner = headSizeRow.Children.OfType<ThemedSpinner>().Single();
                    Assert.Equal(50d, sizeSpinner.Min); Assert.Equal(200d, sizeSpinner.Max); Assert.Equal("%", sizeSpinner.Suffix);
                    Assert.Equal(100d, sizeSpinner.Value);
                    var entry = sizeSpinner.GetVisualDescendants().OfType<TextBox>()
                        .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
                    entry.Focus();
                    root.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    root.KeyRelease(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                    Pump(); Assert.Equal(101d, selectedArrow.HeadSizePercent);
                    sizeSpinner.SetCurrentValue(ThemedSpinner.ValueProperty, 175d); Pump();
                    Assert.Equal(175d, selectedArrow.HeadSizePercent);
                    Assert.Equal(4d, selectedArrow.LineWidth); Assert.Equal(originalDash, selectedArrow.DashStyle);
                    Assert.Equal(100d, ((GraphicArrow)other).HeadSizePercent); Assert.Equal(100d, defaults.ArrowHeadSizePercent);
                    var reset = headSizeRow.Children.OfType<ResetDefaultButton>().Single();
                    Assert.Equal(100d, reset.DefaultValue); Assert.True(reset.IsVisible);
                    // Routed reset restores only this selected arrow's head size and leaves its kind/dash unchanged.
                    var resetPoint = reset.TranslatePoint(new Point(reset.Bounds.Width/2,reset.Bounds.Height/2), root)!.Value;
                    root.MouseDown(resetPoint, MouseButton.Left); root.MouseUp(resetPoint, MouseButton.Left); Pump();
                    Assert.Equal(100d, selectedArrow.HeadSizePercent);Assert.Equal(ArrowHeadStyle.StraightFilled,selectedArrow.HeadStyle);Assert.Equal(originalDash,selectedArrow.DashStyle);
                    sizeSpinner.SetCurrentValue(ThemedSpinner.ValueProperty, 175d); Pump();
                }
                Assert.Same(shape, Assert.Single(canvas.GraphicsList.SelectedItems));
                Draw(new Point(400, 320), new Point(575, 435));
                Assert.Equal(3, canvas.GraphicsList.Count);
                var next = canvas.GraphicsList.Last();
                Assert.False(next.IsSelected);
                Assert.Equal(Colors.Red, next.ObjectColor);
                Assert.Equal(otherWidth, next.LineWidth);
                Assert.Equal(otherDash, next.DashStyle);
                if (next is GraphicArrow nextArrow)
                {
                    Assert.Equal(ArrowHeadStyle.Tapered, nextArrow.HeadStyle); Assert.Equal(100d,nextArrow.HeadSizePercent);
                    var picker = headRow.Children.OfType<ThemedDropDown>().Single();
                    Assert.Equal(ArrowHeadStyle.Tapered, picker.SelectedItem);
                    picker.SelectedItem = ArrowHeadStyle.DoubleEnded;
                    Pump();
                    Assert.Equal(ArrowHeadStyle.DoubleEnded, defaults.ArrowHeadStyle);
                    var sizeSpinner=headSizeRow.Children.OfType<ThemedSpinner>().Single();
                    Assert.Equal(100d,sizeSpinner.Value);sizeSpinner.SetCurrentValue(ThemedSpinner.ValueProperty,125d);Pump();
                    Assert.Equal(125d,defaults.ArrowHeadSizePercent);
                    Draw(new Point(400, 500), new Point(575, 540));
                    Assert.Equal(ArrowHeadStyle.DoubleEnded, ((GraphicArrow)canvas.GraphicsList.Last()).HeadStyle);
                    Assert.Equal(125d, ((GraphicArrow)canvas.GraphicsList.Last()).HeadSizePercent);
                    Assert.False(canvas.GraphicsList.Last().IsSelected);
                    Assert.Equal(ArrowHeadStyle.StraightFilled, ((GraphicArrow)shape).HeadStyle);
                    Assert.Equal(175d,((GraphicArrow)shape).HeadSizePercent);
                }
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
            foreach (var name in new[] { "CompactDropDown", "ThemedDropDown", "CompactSpinner", "ThemedSpinner" })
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
                var box = items[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == Skill.Shadow)];
                var radius = box.Children.OfType<ThemedSpinner>().Single();
                Assert.Equal(shadow, Avalonia.Automation.AutomationProperties.GetName(radius));
                Assert.Equal("", radius.Suffix);
                Assert.True(box.IsVisible);
                Assert.Equal(10, radius.Value);
                var shadowEntry=radius.GetVisualDescendants().OfType<TextBox>()
                    .Single(c=>c.Name=="PART_TextBox" && c.IsEffectivelyVisible);
                Assert.True(shadowEntry.Focus()); shadowEntry.SelectAll(); root.KeyTextInput("21");
                root.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
                root.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, ""); Pump();
                Assert.Equal(21, editor.GetToolSettings(ToolType.Rectangle).ShadowRadius);
                root.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                root.KeyRelease(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, ""); Pump();
                Assert.Equal(22,editor.GetToolSettings(ToolType.Rectangle).ShadowRadius);
                shadowEntry.SelectAll(); root.KeyTextInput("0");
                root.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
                root.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, ""); Pump();
                Assert.False(editor.GetToolSettings(ToolType.Rectangle).DropShadowEffect);
                canvas.Tool = ToolType.Ellipse;
                Assert.Equal(10, radius.Value);
                canvas.Tool = ToolType.FilledRectangle;
                Assert.False(box.IsVisible);

                canvas.Tool = ToolType.Brush;
                var pickerRow = items.Single(i => i.IsVisible && i.Children.OfType<ThemedDropDown>()
                    .Any(d => Avalonia.Automation.AutomationProperties.GetName(d) == type));
                Assert.Empty(pickerRow.Children.OfType<TextBlock>());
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
                Assert.Equal(0d, config.GetVisualDescendants().OfType<ThemedSpinner>().Single(c =>
                    Avalonia.Automation.AutomationProperties.GetName(c) == shadow).Value);
                Expand(ToolType.Brush);
                var sharedPicker = config.GetVisualDescendants().OfType<ThemedDropDown>()
                    .Single(d => d.ItemsSource.Cast<object>().Any(v => v is BrushInkStyle));
                sharedPicker.SetCurrentValue(ThemedDropDown.SelectedItemProperty, BrushInkStyle.Artistic);
                Assert.Equal(BrushInkStyle.Artistic, editor.BrushStyle);
                Assert.True(config.HasChanges);
                Expand(ToolType.Arrow);
                var headLabel=language=="ru"?"Наконечник":"Arrowhead";
                var arrowLabel=language=="ru"?"Ровная заполненная":"Straight filled arrow";
                Assert.Equal(arrowLabel, CompactDropDown.DropdownDisplay(ArrowHeadStyle.StraightFilled));
                var arrowPicker = config.GetVisualDescendants().OfType<ThemedDropDown>()
                    .Single(d => d.ItemsSource.Cast<object>().Any(v => v is ArrowHeadStyle));
                var headSize = config.GetVisualDescendants().OfType<ThemedSpinner>().Single(sp=>
                    Avalonia.Automation.AutomationProperties.GetName(sp)==headLabel);
                Assert.Equal(100d,headSize.Value);
                arrowPicker.SetCurrentValue(ThemedDropDown.SelectedItemProperty,ArrowHeadStyle.StraightFilled);
                headSize.SetCurrentValue(ThemedSpinner.ValueProperty,150d); Pump();
                Assert.Equal(ArrowHeadStyle.StraightFilled,editor.GetToolSettings(ToolType.Arrow).ArrowHeadStyle);
                Assert.Equal(150d,editor.GetToolSettings(ToolType.Arrow).ArrowHeadSizePercent);
                config.ResetAll(); Pump();
                Assert.Equal(ArrowHeadStyle.Tapered,editor.GetToolSettings(ToolType.Arrow).ArrowHeadStyle);
                Assert.Equal(100d,editor.GetToolSettings(ToolType.Arrow).ArrowHeadSizePercent);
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
