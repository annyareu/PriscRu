using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.UI.Controls;
using Xunit;
using SkiaSharp;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class PropertyNumericWidthTests
{
    // Same paths as the actual DrawingCanvas binding, with synthetic numeric values so maximum
    // display lengths may be tested together without selecting unrelated graphics at once.
    public sealed class Numbers
    {
        public double LineWidth { get; set; } = 999;
        public double BlurRadius { get; set; } = 999;
        public double ObjectScale { get; set; } = 3.75;
        public double ObjectAngle { get; set; } = -180;
        public double CornerRadius { get; set; } = 360;
        public double ObjectImageOpacity { get; set; } = 100;
        public double ObjectFillOpacity { get; set; } = 100;
        public double BlurFeatherPercent { get; set; } = 25;
        public double ObjectArrowHeadSizePercent { get; set; } = 200;
        public ObscureMode ObscureMode { get; set; } = ObscureMode.Blur;
    }

    // Avalonia headless's fake font gives every character an entire em of width.
    // Use real glyph advances with the platform UI font (Inter fallback on the Linux runner),
    // while still measuring the live themed control's layout and routed input.
    private static double TextWidth(string text, double fontSize)
    {
        using var face = SKTypeface.FromFamilyName(OperatingSystem.IsWindows() ? "Segoe UI" : "Inter");
        using var font = new SKFont(face, (float)fontSize);
        return font.MeasureText(text);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    [AvaloniaTheory]
    [InlineData(true, "ru-RU", 1.25)]
    [InlineData(false, "ru-RU", 1.25)]
    [InlineData(true, "en-US", 1.0)]
    [InlineData(false, "en-US", 1.0)]
    public void Actual_top_numeric_styles_keep_units_digits_arrows_and_model_values(bool modern, string language, double dpi)
    {
        var old = CultureInfo.CurrentUICulture;
        var oldCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
        foreach (var name in new[] { "CompactSpinner", "ThemedSpinner" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
        }

        var source = new Numbers();
        var factory = new ToolStyleFields(source, new SettingsEditor(), ToolStyleFields.CanvasPaths,
            _ => new Binding { Source = true, Mode = BindingMode.OneWay }, (_, _, _) => { });
        var numericSkills = new[] { Skill.Stroke, Skill.BlurRadius, Skill.Scale, Skill.Angle, Skill.Radius,
            Skill.ImageOpacity, Skill.FillOpacity, Skill.BlurFeather, Skill.ArrowHeadSize };
        var fields = ToolStyleFields.All.Where(f => numericSkills.Contains(f.Skill)).ToArray();
        var items = fields.Select(factory.BuildBarItem).ToArray();
        var bar = new DockAndWrapPanel { Name = "PropertiesBar", Orientation = Orientation.Horizontal,
            ItemHeight = 60 };
        foreach (var item in items)
        {
            item.Orientation = Orientation.Horizontal; // the existing bar's direct-child layout
            bar.Children.Add(item);
        }

        var grid = new Grid { Children = { bar } };
        grid.Classes.Add(modern ? "modern" : "compact");
        var styles = new Uri("avares://Prisc.Ui/Assets/EditorPropertyNumericStyles.axaml");
        grid.Styles.Add(new StyleInclude(styles) { Source = styles });
        var window = new Window { Width = 1500, Height = 300, FontSize = 13, Content = grid };
        try
        {
            window.Show();
            window.SetRenderScaling(dpi);
            Pump();

            for (var i = 0; i < items.Length; i++)
            {
                var field = fields[i];
                var item = items[i];
                var spinner = item.Children.OfType<ThemedSpinner>().Single();
                Assert.True(spinner.IsEffectivelyVisible);
                var hasUnit = !String.IsNullOrEmpty(spinner.Suffix);
                var wideUnit = hasUnit && field.Skill != Skill.BlurFeather;
                Assert.Contains(wideUnit ? "unitNumeric" : "shortNumeric", spinner.Classes);
                Assert.Contains("shortNumericField", item.Classes);
                var expectedWidth = field.Skill is Skill.FillOpacity or Skill.ImageOpacity ? (modern ? 57d : 45d) : wideUnit ? (modern ? 80d : 62d) : (modern ? 66d : 52d);
                Assert.Equal(expectedWidth, spinner.Width);
                Assert.Equal(expectedWidth, spinner.Bounds.Width, 0.8);
                Assert.Equal(modern, spinner.IsModern);

                var entry = spinner.GetVisualDescendants().OfType<TextBox>()
                    .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
                Assert.False(String.IsNullOrWhiteSpace(entry.Text));
                var presenter = entry.GetVisualDescendants().OfType<TextPresenter>()
                    .Single(p => p.IsEffectivelyVisible);
                var scroll = presenter.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
                var available = scroll?.Viewport.Width > 0 ? scroll.Viewport.Width :
                    entry.Bounds.Width - entry.Padding.Left - entry.Padding.Right
                    - entry.BorderThickness.Left - entry.BorderThickness.Right;
                var textWidth = TextWidth(entry.Text, entry.FontSize);
                Assert.True(available + .5 >= textWidth, $"{language} {field.Skill} '{entry.Text}' needs {textWidth:F1}, actual viewport {available:F1}; entry={entry.Bounds}, scroll={scroll?.Bounds}, v={scroll?.Viewport}, padding={entry.Padding}; spinner={spinner.Bounds}; descendants={String.Join("|", spinner.GetVisualDescendants().Where(v => v.IsEffectivelyVisible && v is TextBlock or TextBox or ScrollViewer or Button).Select(v => v.GetType().Name+":"+v.Bounds))}");
                if (hasUnit)
                {
                    if (modern)
                    {
                        var unit = spinner.GetVisualDescendants().OfType<TextBlock>()
                            .Single(t => t.IsEffectivelyVisible && t.Text == spinner.Suffix);
                        Assert.True(unit.Bounds.Width + .5 >= TextWidth(unit.Text, unit.FontSize));
                    }
                    else
                        Assert.EndsWith(" " + spinner.Suffix, entry.Text);
                }
                var arrows = spinner.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0).ToArray();
                Assert.True(arrows.Length >= 2, $"{field.Skill} lost spinner arrows");
                foreach (var arrow in arrows)
                {
                    var point = arrow.TranslatePoint(new Point(), spinner);
                    Assert.NotNull(point);
                    Assert.True(point.Value.X >= -1 && point.Value.X + arrow.Bounds.Width <= spinner.Bounds.Width + 1,
                        $"{field.Skill} arrow outside spinner");
                }
            }

            var strokeRow = items[Array.FindIndex(fields, f => f.Skill == Skill.Stroke)];
            var strokeLabel = strokeRow.Children.OfType<TextBlock>().Single();
            var expectedStrokeLabel = language.StartsWith("ru") ? "Толщина\nлинии" : "Line\nwidth";
            Assert.Equal(expectedStrokeLabel, strokeLabel.Text);
            Assert.Equal(TextAlignment.Center, strokeLabel.TextAlignment);
            Assert.Equal(13d, strokeLabel.FontSize); // unchanged, no font shrink
            Assert.InRange(strokeLabel.Bounds.Height, 25, 30);
            var flatStroke = new TextBlock { Text = expectedStrokeLabel.Replace('\n',' '), FontSize = strokeLabel.FontSize };
            flatStroke.Measure(Size.Infinity);Assert.True(strokeLabel.Bounds.Width < flatStroke.DesiredSize.Width);
            var fillRow=items[Array.FindIndex(fields,f=>f.Skill==Skill.FillOpacity)];
            Assert.Equal(109d,fillRow.Children.OfType<FillOpacitySlider>().Single().Bounds.Width,.8);
            var imageRow = items[Array.FindIndex(fields,f=>f.Skill==Skill.ImageOpacity)];
            var imageSlider = imageRow.GetVisualDescendants().OfType<FillOpacitySlider>().Single();
            Assert.Equal(120d, imageSlider.Width);
            Assert.Equal(120d, imageSlider.Bounds.Width, .8);
            Assert.Equal("", imageRow.Children.OfType<ThemedSpinner>().Single().Suffix);
            var stroke = items[Array.FindIndex(fields, f => f.Skill == Skill.Stroke)].Children.OfType<ThemedSpinner>().Single();
            Assert.Equal(0d, stroke.Min);
            Assert.Null(stroke.Max);
            Assert.Equal(1d, stroke.SpinAmount);
            Assert.Equal("", stroke.Suffix);
            Assert.Equal(Prisc.Localization.Loc.T("Stroke_ImagePixelsTip"), ToolTip.GetTip(stroke));
            var strokeEntry = stroke.GetVisualDescendants().OfType<TextBox>()
                .Single(c => c.Name == "PART_TextBox" && c.IsEffectivelyVisible);
            Assert.True(strokeEntry.Focus());
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
            window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, "");
            Pump();
            Assert.Equal(998d, source.LineWidth);
            strokeEntry.SelectAll();
            window.KeyTextInput("123");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
            Pump();
            Assert.Equal(123d, source.LineWidth);

            // The same builder's regular settings mode must not carry property-bar classes.
            var settingsEditor = factory.BuildEditor(fields.Single(f => f.Skill == Skill.Stroke));
            Assert.DoesNotContain("unitNumeric", settingsEditor.Classes);
            Assert.DoesNotContain("shortNumeric", settingsEditor.Classes);
        }
        finally
        {
            window.Close();
            CultureInfo.CurrentUICulture = old;
            CultureInfo.CurrentCulture = oldCulture;
        }
    }
}
