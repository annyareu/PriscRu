using System;
using System.Globalization;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.UI;
using Prisc.UI.Controls;
using Prisc.UI.Config;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.VideoEditor;
using Prisc.UI.VideoEditor.Timeline;
using Prisc.Util;
using Prisc.VideoSDK.Composition;
using Prisc.VideoSDK.Editing;
using Prisc.VideoSDK.Model;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class InteractiveLocalizationCorrectionTests
    {
        private static void Culture(string name, Action test)
        {
            var previous = CultureInfo.CurrentUICulture;
            try { CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name); test(); }
            finally { CultureInfo.CurrentUICulture = previous; }
        }

        private static void LoadAppResources()
        {
            var app = Application.Current;
            var styles = new Uri("avares://Prisc.Ui/Assets/AppResources.axaml");
            app.Styles.Add(new StyleInclude(styles) { Source = styles });
            foreach (var name in new[] { "VectorGeometries.axaml", "VectorIcons.axaml" })
            {
                var uri = new Uri("avares://Prisc.Ui/Assets/" + name);
                app.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }
        }

        [AvaloniaFact]
        public void Capture_and_retention_dropdown_templates_localize_all_options_without_changing_values()
        {
            // Call the production row factory and exercise the real item templates, including
            // the nested TimeOption path that used to bypass GetEnumDisplayString.
            var factoryMethod = typeof(SettingsControlFactory).GetMethod("GetRowForProperty", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (var culture in new[] { "en-US", "ru-RU", "en-US" })
            Culture(culture, () =>
            {
                var capture = new SettingsCapture();
                var editor = new SettingsEditor();
                foreach (var (model, propertyName, values) in new (object, string, Enum[])[]
                {
                    (capture, nameof(SettingsCapture.TipsMode), Enum.GetValues<CapturerTipsMode>().Cast<Enum>().ToArray()),
                    (editor, nameof(SettingsEditor.DeleteSessionsAfter), Enum.GetValues<TimeOptionUnit>().Cast<Enum>().ToArray()),
                })
                {
                    var pd = TypeDescriptor.GetProperties(model)[propertyName];
                    var row = (Control)factoryMethod.Invoke(new SettingsControlFactory(() => null, model), new object[] { pd });
                    var combo = Assert.Single(row.GetLogicalDescendants().OfType<ComboBox>());
                    Assert.Equal(values, combo.Items.Cast<Enum>());
                    foreach (var value in values)
                    {
                        var label = Assert.IsType<TextBlock>(combo.ItemTemplate.Build(value)).Text;
                        if (culture == "ru-RU")
                            Assert.Matches("[А-Яа-яЁё]", label);
                        else
                            Assert.Equal(value.ToString(), label);
                    }
                }
                Assert.Equal(CapturerTipsMode.Hints, capture.TipsMode);
                Assert.Equal(TimeOptionUnit.Days, editor.DeleteSessionsAfter.Unit);
            });
        }

        [AvaloniaFact]
        public void Keystroke_tile_labels_switch_language_without_replacing_selected_identity()
        {
            var options = KeystrokeStyleEditor.StyleOptions.Concat(KeystrokeStyleEditor.ThemeOptions).ToArray();
            Assert.Equal(KeystrokeStyles.Styles.Concat(KeystrokeStyles.Themes), options.Select(o => o.Value));
            foreach (var culture in new[] { "en-US", "ru-RU", "en-US" })
            Culture(culture, () =>
            {
                foreach (var option in options)
                {
                    if (culture == "ru-RU")
                        Assert.Matches("[А-Яа-яЁё]", option.Label);
                    else
                        Assert.Equal(char.ToUpperInvariant(option.Value[0]) + option.Value.Substring(1), option.Label);
                }
                Assert.Same(options[1], KeystrokeStyleEditor.StyleOptions[1]);
            });
        }

        [AvaloniaFact]
        public void Actual_settings_mode_banners_translate_eyebrows_titles_and_all_captions()
        {
            foreach (var culture in new[] { "ru-RU", "en-US" })
            Culture(culture, () =>
            {
                foreach (var settings in new object[] { new SettingsRecording(), new SettingsShareRegion(), new SettingsDrawOnScreen(), new SettingsUpload() })
                {
                    var banner = Assert.IsType<ModeSelector>(SettingsControlFactory.CreateModeSelector(settings, "Mode"));
                    Assert.NotEmpty(banner.Options);
                    Assert.All(banner.Options, option =>
                    {
                        Assert.True(option.Value.GetType().IsEnum);
                        Assert.False(String.IsNullOrWhiteSpace(option.Caption));
                        var regex = "[А-Яа-яЁё]";
                        if (culture == "ru-RU")
                        {
                            Assert.Matches(regex, option.Title);
                            Assert.Matches(regex, option.Caption);
                            Assert.Matches(regex, banner.FeatureName);
                        }
                        else
                        {
                            Assert.DoesNotMatch(regex, option.Title);
                            Assert.DoesNotMatch(regex, option.Caption);
                            Assert.DoesNotMatch(regex, banner.FeatureName);
                        }
                    });
                }
                var preview = typeof(SettingsControlFactory).GetMethod("FormatFilenamePreview", BindingFlags.NonPublic | BindingFlags.Static);
                var label = (string)preview.Invoke(null, new object[] { "yyyy-MM-dd", "png" });
                Assert.StartsWith(culture == "ru-RU" ? "Пример: " : "Example: ", label);
                Assert.EndsWith(".png", label);
            });
        }

        [AvaloniaFact]
        public void Actual_color_picker_palette_names_tooltips_and_accessibility_are_localized()
        {
            LoadAppResources();
            foreach (var culture in new[] { "ru-RU", "en-US" })
            Culture(culture, () =>
            {
                var tab = new ColorPaletteTab();
                var buttons = tab.FindControl<Grid>("presetGrid").Children.OfType<RadioButton>().ToArray();
                Assert.Equal(ColorHarmony.Presets.Count, buttons.Length);
                var names = buttons.Select(b => (string)ToolTip.GetTip(b)).ToArray();
                Assert.Equal(names, buttons.Select(AutomationProperties.GetName));
                if (culture == "ru-RU")
                {
                    Assert.Equal(new[] { "Аналоговая", "Монохромная", "Триада", "Комплементарная", "Раздельно-комплементарная", "Квадратная", "Составная", "Оттенки" }, names);
                    Assert.Equal("Гармония · ", Assert.IsType<Run>(tab.FindControl<TextBlock>("harmonyLabel").Inlines[0]).Text);
                }
                else
                {
                    Assert.Equal(ColorHarmony.Presets.Select(ColorHarmony.DisplayName), names);
                    Assert.Equal("Harmony · ", Assert.IsType<Run>(tab.FindControl<TextBlock>("harmonyLabel").Inlines[0]).Text);
                }
            });
        }

        [AvaloniaFact]
        public void Actual_missing_media_dialog_has_localized_action_buttons()
        {
            var source = new Source { Id = Guid.NewGuid(), Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".mp4") };
            source.Streams.Add(new SourceStream { Index = 0, Kind = StreamKind.Video, Width = 1920, Height = 1080 });
            var track = new Track { Id = Guid.NewGuid(), Kind = TrackKind.Video, Name = "missing clip" };
            var item = new Item { Id = Guid.NewGuid(), TrackId = track.Id, DurationTicks = TimeSpan.TicksPerSecond,
                Content = new MediaContent { SourceId = source.Id, StreamIndex = 0 } };
            var project = new Project { Tracks = { track }, Items = { item }, Sources = { source } };
            var session = new EditorSession(project, null, null);
            foreach (var culture in new[] { "ru-RU", "en-US" })
            Culture(culture, () =>
            {
                var dialog = (MissingMediaDialog)Activator.CreateInstance(typeof(MissingMediaDialog),
                    BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { session }, null);
                var row = Assert.IsType<Border>(Assert.Single(dialog.FindControl<StackPanel>("RowsPanel").Children));
                var stack = Assert.IsType<StackPanel>(row.Child);
                var buttons = Assert.Single(stack.Children.OfType<StackPanel>()).Children.OfType<Button>();
                Assert.Equal(culture == "ru-RU" ? new[] { "Найти…", "Удалить", "Пропустить" }
                    : new[] { "Locate…", "Remove", "Skip" }, buttons.Select(b => b.Content as string));
            });
        }

        [AvaloniaFact]
        public void Color_dialog_footer_explicit_Latin_keys_work_for_Russian_symbols()
        {
            LoadAppResources();
            Culture("ru-RU", () =>
            {
                var dialog = new ColorDialog();
                Assert.Equal(Key.O, dialog.FindControl<AcceleratedButton>("btnOK").Accelerator);
                Assert.Equal(Key.C, dialog.FindControl<AcceleratedButton>("btnCancel").Accelerator);
                var button = new AcceleratedButton { Content = "_Отмена", Accelerator = Key.C };
                var label = AcceleratedButton.BuildLabel((string)button.Content, button.Accelerator);
                Assert.Equal("Отмена (C)", String.Concat(label.Inlines.OfType<Run>().Select(r => r.Text)));
                var clicks = 0;
                button.Click += (_, _) => clicks++;
                var window = new Window { Width = 160, Height = 100, Content = button };
                window.Show();
                try
                {
                    button.Focus();
                    Dispatcher.UIThread.RunJobs();
                    window.KeyPress(Key.C, RawInputModifiers.None, PhysicalKey.C, "c");
                    window.KeyRelease(Key.C, RawInputModifiers.None, PhysicalKey.C, "c");
                    window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.C, "с");
                    window.KeyRelease(Key.None, RawInputModifiers.None, PhysicalKey.C, "с");
                    window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.V, "м");
                    window.KeyRelease(Key.None, RawInputModifiers.None, PhysicalKey.V, "м");
                    Assert.Equal(2, clicks);
                }
                finally { window.Close(); }
            });
        }

        [AvaloniaFact]
        public void Actual_drop_down_distinguishes_solid_stroke_and_solid_obscuring_mode_and_font_weight()
        {
            Culture("ru-RU", () =>
            {
                var dropDown = new CompactDropDown { SelectedItem = LineDashStyle.Solid };
                Assert.Equal("Сплошная", dropDown.Content);
                dropDown.SelectedItem = ObscureMode.Solid;
                Assert.Equal("Закрашивание", dropDown.Content);
                dropDown.SelectedItem = Avalonia.Media.FontWeight.Black;
                Assert.Equal("Тяжёлый", dropDown.Content);
                Assert.Equal(Avalonia.Media.FontWeight.Black, dropDown.SelectedItem);
                dropDown.SelectedItem = "Black";
                Assert.Equal("Black", dropDown.Content);
            });
        }

        [Fact]
        public void Relink_stream_notes_translate_only_the_known_app_authored_templates()
        {
            const string missing = "The new file has no Video stream at index 2; keeping the original description.";
            const string extra = "The new file has an extra Audio stream at index 3.";
            Culture("ru-RU", () =>
            {
                Assert.Equal("В новом файле отсутствует видеопоток с индексом 2; сохранено исходное описание.", VideoSdkDisplay.RelinkNote(missing));
                Assert.Equal("В новом файле есть дополнительный аудиопоток с индексом 3.", VideoSdkDisplay.RelinkNote(extra));
                Assert.Equal("external error", VideoSdkDisplay.RelinkNote("external error"));
            });
            Culture("en-US", () => Assert.Equal(missing, VideoSdkDisplay.RelinkNote(missing)));
        }

        [Fact]
        public void Drawn_timeline_gap_and_wallpaper_names_and_generated_track_names_are_localized()
        {
            var gap = new TimelineGap(Guid.NewGuid(), 0, TimeSpan.TicksPerSecond * 3, null, null);
            var track = new Track { Kind = TrackKind.Video, Name = "Cursor copy" };
            var item = new Item { Content = new CursorContent() };
            Culture("ru-RU", () =>
            {
                Assert.Equal("3.0 с", TimelineSurface.GapLabel(gap));
                foreach (var style in BackgroundCatalog.Styles)
                {
                    foreach (var theme in style.Themes)
                    {
                        var label = TimelineSurface.BackgroundLabel(new BackgroundContent { Style = style.Id, Theme = theme.Id });
                        if (style.Label is "Big Sur" or "Monterey" && theme.Id == style.Themes[0].Id)
                            Assert.Equal(style.Label, label); // proper names, not an English UI command
                        else
                            Assert.Matches("[А-Яа-яЁё]", label);
                    }
                }
                Assert.Equal("Курсор (копия)", VideoSdkDisplay.TrackName(track, item, null));
                Assert.Equal("Cursor copy", track.Name); // model identity is untouched
                track.Name = "My Cursor copy";
                Assert.Equal(track.Name, VideoSdkDisplay.TrackName(track, item, null));
                // A real imported file with the same basename as an app-generated name is not translated.
                var source = new Source { Id = Guid.NewGuid(), Path = "Screen.mp4" };
                var project = new Project { Sources = { source } };
                track.Name = "Screen";
                item.Content = new MediaContent { SourceId = source.Id };
                Assert.Equal("Screen", VideoSdkDisplay.TrackName(track, item, project));
            });
            Culture("en-US", () => Assert.Equal("3.0s", TimelineSurface.GapLabel(gap)));
        }
    }
}
