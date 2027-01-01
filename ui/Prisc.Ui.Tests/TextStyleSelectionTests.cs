using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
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
using Prisc.UI.Dialogs;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class TextStyleSelectionTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaTheory]
    [InlineData(ToolType.Text, true)]
    [InlineData(ToolType.StickyNote, true)]
    [InlineData(ToolType.Text, false)]
    [InlineData(ToolType.StickyNote, false)]
    public void ExplicitSelectedTextUsesPropertyBarWithoutChangingToolDefaults(ToolType tool, bool persistentTool)
    {
        var previous = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach (var name in new[] { "CompactSpinner", "ThemedSpinner" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }
        var settings = SettingsRoot.Current.Editor;
        var defaults = settings.GetToolSettings(tool);
        defaults.ObjectColor = Colors.Red;
        defaults.FillColor = Colors.Transparent;
        var canvas = new DrawingCanvas { Tool = tool, KeepDrawingToolSelected = true };
        Action<Color> change = null;
        Color seed = default;
        var fields = EditorWindow.BuildPropertyBarFields(canvas, settings, (_, color, apply) =>
        {
            seed = color;
            change = apply;
        }).ToArray();
        var bar = new StackPanel { Width = 180, Spacing = 5 };
        foreach (var row in fields) bar.Children.Add(row);
        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Left);
        layout.Children.Add(bar);
        layout.Children.Add(new Border { Child = canvas, ClipToBounds = true });
        var window = new Window { Width = 1020, Height = 680, Content = layout };
        try
        {
            window.Show(); Pump();
            StackPanel Row(Skill skill) => fields[Array.FindIndex(ToolStyleFields.All.ToArray(), f => f.Skill == skill)];
            void Click(Point point, KeyModifiers modifiers = KeyModifiers.None)
            {
                var surface = canvas.Children[0];
                var pointer = new Pointer(42, PointerType.Mouse, true);
                var screen = canvas.TranslatePoint(point, window).Value;
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, screen, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    modifiers, 1));
                surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, pointer, window, screen, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), modifiers));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, screen, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                    modifiers, MouseButton.Left));
                Pump();
            }
            void Create(Point p, string content)
            {
                Click(p);
                Assert.True(canvas.IsTextEditing);
                window.KeyTextInput(content);
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
                Pump();
                Assert.False(canvas.IsTextEditing);
            }
            Create(new Point(160, 140), "First");
            Assert.Equal(tool, canvas.Tool);
            Assert.Equal("First", ((GraphicText)Assert.Single(canvas.GraphicsList)).Body);
            Create(new Point(470, 140), "Second");
            Assert.Equal(2, canvas.GraphicsList.Count);
            var first = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[0]);
            var second = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList[1]);
            var firstPaper = first.ObjectColor;
            var secondPaper = second.ObjectColor;
            var secondInk = second.Foreground;
            if (!persistentTool) { canvas.Tool = ToolType.Pointer; Pump(); }
            // The persistent ordinary text tool now opens text from a bare body press.
            // Explicit object selection for property styling is the existing Ctrl gesture
            // (or a plain pointer click in Pointer mode). The previous text retains its
            // frame, so clear that previous selection before testing a single Ctrl selection.
            if (persistentTool && tool == ToolType.Text) { canvas.UnselectAll(); Pump(); }
            Click(first.UnrotatedBounds.Center, persistentTool && tool == ToolType.Text ? KeyModifiers.Control : KeyModifiers.None);
            Assert.Same(first, Assert.Single(canvas.GraphicsList.SelectedItems));
            Assert.Equal(persistentTool ? tool : ToolType.Pointer, canvas.Tool);
            Assert.Equal("Selection", canvas.SubjectType);

            void Pick(Skill skill, Color expected, Color chosen)
            {
                var row = Row(skill);
                Assert.True(row.IsEffectivelyVisible);
                var swatch = row.GetVisualDescendants().OfType<Border>().Single(x => x.Classes.Contains("colorSwatch"));
                swatch.Width = 22;
                swatch.Height = 18;
                window.UpdateLayout();
                var point = swatch.TranslatePoint(new Point(swatch.Bounds.Width / 2, swatch.Bounds.Height / 2), window).Value;
                change = null;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Pump();
                Assert.NotNull(change);
                Assert.Equal(expected, seed);
                change(chosen);
                Pump();
            }
            if (tool == ToolType.Text)
            {
                Pick(Skill.Color, first.Foreground, Colors.Blue);
                Assert.Equal(Colors.Blue, first.Foreground);
                Assert.Equal(firstPaper, first.ObjectColor);
            }
            else
                Assert.False(Row(Skill.Color).IsEffectivelyVisible);
            Pick(Skill.Fill, firstPaper, Colors.PaleGreen);
            Assert.Equal(Colors.PaleGreen, first.ObjectColor);
            if (tool == ToolType.Text) Assert.Equal(Colors.Blue, first.Foreground);
            Assert.Equal(secondInk, second.Foreground);
            Assert.Equal(secondPaper, second.ObjectColor);
            Assert.Equal(Colors.Red, defaults.ObjectColor);
            Assert.Equal(Colors.Transparent, defaults.FillColor);

            // Open the existing font picker through its real button. Plain text offers
            // size and style; notes intentionally offer only family and separate Scale.
            var oldFamily = second.FontName;
            var oldSize = second.FontSize;
            var oldWeight = second.FontWeight;
            var fontRow = Row(tool == ToolType.Text ? Skill.Font : Skill.FontFamily);
            Assert.True(fontRow.IsEffectivelyVisible);
            var fontButton = fontRow.Children.OfType<Button>().Single();
            fontButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var dialog = Assert.Single(window.OwnedWindows.OfType<FontDialog>());
            var fontList = dialog.FindControl<ListBox>("FontList");
            var family = fontList.Items.Cast<string>().FirstOrDefault(f => f != oldFamily);
            Assert.NotNull(family);
            fontList.SelectedItem = family;
            if (tool == ToolType.Text)
            {
                dialog.FindControl<ScrollableUrsaSpinner>("SizeBox").Value = 40;
                dialog.FindControl<ToggleButton>("BoldToggle").IsChecked = true;
                dialog.FindControl<ToggleButton>("ItalicToggle").IsChecked = true;
            }
            else Assert.False(dialog.FindControl<StackPanel>("SizeStylePanel").IsVisible);
            dialog.FindControl<Button>("OkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.Equal(family, first.FontName);
            Assert.Equal(oldFamily, second.FontName);
            Assert.Equal(oldFamily, defaults.FontFamily);
            if (tool == ToolType.Text)
            {
                Assert.Equal(40, first.FontSize);
                Assert.Equal(FontWeight.Bold, first.FontWeight);
                Assert.Equal(FontStyle.Italic, first.FontStyle);
                Assert.Equal(oldSize, second.FontSize);
                Assert.Equal(oldWeight, second.FontWeight);
                Assert.Equal(oldSize, defaults.FontSize);
            }
            else
            {
                var scaleRow = Row(Skill.Scale);
                var spinner = scaleRow.Children.OfType<ThemedSpinner>().Single();
                Assert.True(scaleRow.IsEffectivelyVisible);
                Assert.Equal(1d, spinner.Value);
                var entry = spinner.GetVisualDescendants().OfType<TextBox>()
                    .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
                entry.Focus();
                window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                window.KeyRelease(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, "");
                Pump();
                Assert.Equal(1.1, ((GraphicStickyNote)first).Scale, 8);
                Assert.Equal(1d, ((GraphicStickyNote)second).Scale);
                Assert.Equal(1d, defaults.Scale);
            }

            // New creation must read the tool settings, not the previously selected colors.
            if (!persistentTool) { canvas.Tool = tool; Pump(); }
            Create(new Point(470, 390), "Third");
            var third = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList.Last());
            Assert.NotEqual(Colors.Blue, third.Foreground);
            Assert.NotEqual(Colors.PaleGreen, third.ObjectColor);
            Assert.Equal(oldFamily, third.FontName);
            if (tool == ToolType.Text)
            {
                Assert.Equal(Colors.Red, third.Foreground);
                Assert.Equal(oldSize, third.FontSize);
            }
            else
            {
                Assert.Equal(1d, ((GraphicStickyNote)third).Scale);
                Assert.False(Row(Skill.Fill).IsEffectivelyVisible);
            }

            // A committed ordinary text now visibly returns to its selected frame. Deselect
            // explicitly before testing the existing empty-selection default editors.
            if (tool == ToolType.Text)
            {
                Assert.Same(third, Assert.Single(canvas.GraphicsList.SelectedItems));
                canvas.UnselectAll(); Pump();
            }
            // In the empty selection, the very same bar edits defaults and never
            // changes already-created objects. The next actual annotation inherits them.
            Assert.Equal(0, canvas.SelectedCount);
            if (tool == ToolType.Text)
            {
                Pick(Skill.Color, Colors.Red, Colors.Orange);
                Assert.Equal(Colors.Orange, defaults.ObjectColor);
                Assert.Equal(Colors.Blue, first.Foreground);
                Assert.Equal(Colors.Red, third.Foreground);
                Create(new Point(130, 430), "Fourth");
                var fourth = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList.Last());
                Assert.Equal(Colors.Orange, fourth.Foreground);
            }
            else
            {
                // Existing explicit style commands remain deliberate and same-type.
                Click(first.UnrotatedBounds.Center);
                Assert.Same(first, Assert.Single(canvas.GraphicsList.SelectedItems));
                Assert.Equal(2, canvas.CopyStyleToSimilar());
                Assert.Equal(Colors.PaleGreen, second.ObjectColor);
                Assert.Equal(Colors.PaleGreen, third.ObjectColor);
                var auto = defaults.AutoFill;
                Assert.True(canvas.CopyStyleToSettings(defaults));
                Assert.Equal(auto, defaults.AutoFill);
                Assert.Equal(Colors.Transparent, defaults.FillColor);
                Assert.Equal(first.FontName, defaults.FontFamily);
                Assert.Equal(((GraphicStickyNote)first).Scale, defaults.Scale);
            }

            if (persistentTool)
            {
                // Explicit multi-selection (including mixed text/note) must not show
                // future-tool defaults as though they belonged to these objects.
                canvas.UnselectAll(); Pump();
                Click(first.UnrotatedBounds.Center, tool == ToolType.Text ? KeyModifiers.Control : KeyModifiers.None);
                Click(second.UnrotatedBounds.Center, KeyModifiers.Control);
                Assert.Equal(2, canvas.SelectedCount);
                Assert.Equal("Selection", canvas.SubjectType);
                Assert.Equal(Skill.None, canvas.SubjectSkill);

                canvas.Tool = tool == ToolType.Text ? ToolType.StickyNote : ToolType.Text;
                Pump();
                Create(new Point(690, 390), "Mixed");
                var mixed = Assert.IsAssignableFrom<GraphicText>(canvas.GraphicsList.Last());
                canvas.Tool = tool; Pump();
                canvas.UnselectAll(); Pump();
                Click(first.UnrotatedBounds.Center, tool == ToolType.Text ? KeyModifiers.Control : KeyModifiers.None);
                Click(mixed.UnrotatedBounds.Center, KeyModifiers.Control);
                Assert.Equal(2, canvas.SelectedCount);
                Assert.Equal("Selection", canvas.SubjectType);
                Assert.Equal(Skill.None, canvas.SubjectSkill);
                canvas.UnselectAll(); Pump();
                Assert.Equal("Tool", canvas.SubjectType);
                Assert.True(Row(tool == ToolType.Text ? Skill.Color : Skill.Scale).IsEffectivelyVisible);
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            SettingsRoot.Current = previous;
        }
    }
}
