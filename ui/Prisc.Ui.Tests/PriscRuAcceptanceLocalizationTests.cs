using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.VideoEditor;
using Prisc.VideoSDK.Editing;
using Prisc.VideoSDK.Model;
using Xunit;

namespace Prisc.Ui.Tests
{
    // These are adversarial acceptance checks for paths that a paired-resource key count
    // cannot cover: data-driven labels, actual controls constructed in code, formatted
    // previews and physical shortcut display. Do not equate headless checks with every
    // Windows screen rendered on a live machine.
    [Collection(HeadlessApp.Collection)]
    public class PriscRuAcceptanceLocalizationTests
    {
        private const string Cyrillic = "[А-Яа-яЁё]";

        private static void UnderCulture(string name, Action body)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                body();
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }

        internal static void IncludeApplicationResources()
        {
            // HeadlessApp supplies Semi only. The color chooser also consumes these exact
            // production resources (including the bundled MonoFontFamily).
            var app = Application.Current;
            var styles = new Uri("avares://Prisc.Ui/Assets/AppResources.axaml");
            app.Styles.Add(new StyleInclude(styles) { Source = styles });
            foreach (var name in new[] { "VectorGeometries.axaml", "VectorIcons.axaml" })
            {
                var uri = new Uri("avares://Prisc.Ui/Assets/" + name);
                app.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }
        }

        [Fact]
        public void ActualImageToolRegistryUsesRussianLabelsAndLatinShortcutLegends()
        {
            var type = typeof(EditorWindow);
            var entries = (Array)type.GetField("ToolRegistry", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var shortcut = type.GetMethod("ShortcutLabel", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.True(entries.Length > 10);
            foreach (var culture in new[] { "ru-RU", "en-US" })
                UnderCulture(culture, () =>
                {
                    foreach (var entry in entries)
                    {
                        var t = entry.GetType();
                        var named = (string)t.GetProperty("DisplayName").GetValue(entry);
                        var description = (string)t.GetProperty("Description").GetValue(entry);
                        var bullets = (string[])t.GetProperty("Bullets").GetValue(entry) ?? Array.Empty<string>();
                        var key = (Key)t.GetField("Shortcut").GetValue(entry);
                        var display = (string)shortcut.Invoke(null, new object[] { key });
                        Assert.False(String.IsNullOrWhiteSpace(display));
                        Assert.DoesNotMatch(Cyrillic, display);
                        var all = new[] { named, description }.Concat(bullets);
                        Assert.All(all, text =>
                        {
                            Assert.False(String.IsNullOrWhiteSpace(text));
                            if (culture == "ru-RU") Assert.Matches(Cyrillic, text);
                            else Assert.DoesNotMatch(Cyrillic, text);
                        });
                    }
                });
        }

        [AvaloniaFact]
        public void TextAndEraserTooltipsMatchTheActualClickAnchorAndTopFields()
        {
            IncludeApplicationResources();
            var entries = (Array)typeof(EditorWindow).GetField("ToolRegistry",
                BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            string Description(ToolType tool)
            {
                var entry=entries.Cast<object>().Single(e=>(ToolType)e.GetType().GetField("Tool").GetValue(e)==tool);
                return (string)entry.GetType().GetProperty("Description").GetValue(entry);
            }
            UnderCulture("ru-RU",() =>
            {
                Assert.Contains("середину левого края",Description(ToolType.Text));
                Assert.Equal(Loc.T("Editor_Eraser_BarDescription"),Description(ToolType.Eraser));
                Assert.Contains("форма",Description(ToolType.Eraser));
                Assert.Contains("маски скрытия",Description(ToolType.Eraser));
                Assert.Contains("Исходный снимок",Description(ToolType.Eraser));
            });
            UnderCulture("en-US",() =>
            {
                Assert.Contains("midpoint of the left edge",Description(ToolType.Text));
                Assert.Equal(Loc.T("Editor_Eraser_BarDescription"),Description(ToolType.Eraser));
                Assert.Contains("shape",Description(ToolType.Eraser));
                Assert.Contains("obscuring effects",Description(ToolType.Eraser));
                Assert.Contains("original image",Description(ToolType.Eraser));
            });
        }

        [AvaloniaFact]
        public void ActualPalettePresetTooltipsAndCurrentHarmonyCaptionAreLocalized()
        {
            IncludeApplicationResources();
            UnderCulture("ru-RU", () =>
            {
                var tab = new ColorPaletteTab();
                var buttons = tab.FindControl<Grid>("presetGrid").Children.OfType<RadioButton>().ToArray();
                var label = tab.FindControl<TextBlock>("harmonyLabel");
                var presets = ColorHarmony.Presets.ToArray();
                Assert.Equal(presets.Length, buttons.Length);
                Assert.All(buttons, b => Assert.Matches(Cyrillic, Assert.IsType<string>(ToolTip.GetTip(b))));
                for (var i = 0; i < presets.Length; i++)
                {
                    tab.SetPreset(presets[i]); // the actual UI update used when a radio tile is chosen
                    Assert.Equal(presets[i], tab.Preset);
                    var current = String.Concat(label.Inlines.OfType<Run>().Select(run => run.Text));
                    Assert.Matches(Cyrillic, current);
                    Assert.DoesNotContain("Harmony", current);
                    Assert.EndsWith((string)ToolTip.GetTip(buttons[i]), current);
                }
            });
            UnderCulture("en-US", () =>
            {
                var tab = new ColorPaletteTab();
                var buttons = tab.FindControl<Grid>("presetGrid").Children.OfType<RadioButton>().ToArray();
                Assert.All(buttons, b => Assert.DoesNotMatch(Cyrillic, Assert.IsType<string>(ToolTip.GetTip(b))));
                var label = tab.FindControl<TextBlock>("harmonyLabel");
                Assert.Contains("Harmony", String.Concat(label.Inlines.OfType<Run>().Select(run => run.Text)));
            });
        }

        [AvaloniaFact]
        public void ActualColorPickerFooterKeepsOriginalLatinKeysAndCancelActs()
        {
            IncludeApplicationResources();
            UnderCulture("ru-RU", () =>
            {
                var window = new ColorDialog(Colors.CornflowerBlue, true);
                try
                {
                    var effectiveKey = typeof(AcceleratedButton).GetField("_key",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(effectiveKey);
                    Assert.Equal(Key.O, Assert.IsType<Key>(effectiveKey.GetValue(window.FindControl<AcceleratedButton>("btnOK"))));
                    Assert.Equal(Key.C, Assert.IsType<Key>(effectiveKey.GetValue(window.FindControl<AcceleratedButton>("btnCancel"))));
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    // Use the real owning window's handler, not ParseKey in isolation.
                    window.KeyPress(Key.C, RawInputModifiers.Alt, PhysicalKey.C, "c");
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(false, window.MyDialogResult);
                }
                finally { window.Close(); }
            });
        }

        [AvaloniaFact]
        public void ActualMissingMediaDialogRowButtonsUseRussianButFileNamesStayOriginal()
        {
            var missingPath = Path.Combine(Path.GetTempPath(), "priscru-localization-" + Guid.NewGuid().ToString("N") + "-MissingClip.mp4");
            var sourceId = Guid.NewGuid();
            var trackId = Guid.NewGuid();
            var project = new Project
            {
                Output = new OutputSettings { WidthPx = 1920, HeightPx = 1080, FpsNum = 30, FpsDen = 1, SampleRate = 48000 },
                Sources =
                {
                    new Source
                    {
                        Id = sourceId, Path = missingPath,
                        Streams = { new SourceStream { Index = 0, Kind = StreamKind.Video,
                            Width = 1920, Height = 1080, AvgFrameRateNum = 30, AvgFrameRateDen = 1,
                            DurationTicks = TimeSpan.TicksPerSecond * 30 } },
                    }
                },
                Tracks = { new Track { Id = trackId, Kind = TrackKind.Video, Name = "Screen", Order = 0 } },
                Items =
                {
                    new Item { Id = Guid.NewGuid(), TrackId = trackId, TimelineStartTicks = 0,
                        DurationTicks = TimeSpan.TicksPerSecond, Content = new MediaContent { SourceId = sourceId, StreamIndex = 0 } }
                },
            };
            var session = new EditorSession(project, null, null);
            Assert.Single(session.GetMissingSources());
            var constructor = typeof(MissingMediaDialog).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EditorSession) }, null);
            Assert.NotNull(constructor);
            foreach (var culture in new[] { "ru-RU", "en-US" })
                UnderCulture(culture, () =>
                {
                    var dialog = (MissingMediaDialog)constructor.Invoke(new object[] { session });
                    try
                    {
                        var rows = dialog.FindControl<StackPanel>("RowsPanel");
                        var row = Assert.IsType<Border>(Assert.Single(rows.Children));
                        var children = Assert.IsType<StackPanel>(row.Child).Children;
                        Assert.Equal(Path.GetFileName(missingPath), Assert.IsType<TextBlock>(children[0]).Text);
                        Assert.Equal(missingPath, Assert.IsType<TextBlock>(children[1]).Text);
                        var buttons = Assert.IsType<StackPanel>(children[2]).Children.OfType<Button>().ToArray();
                        Assert.Equal(3, buttons.Length);
                        if (culture == "ru-RU")
                            Assert.All(buttons, b => Assert.Matches(Cyrillic, Assert.IsType<string>(b.Content)));
                        else
                            Assert.Equal(new[] { "Locate…", "Remove", "Skip" }, buttons.Select(b => b.Content.ToString()));
                    }
                    finally { dialog.Close(); }
                });
        }

        [Fact]
        public void FilenamePreviewFormatsActualFilenameAndLocalizesOnlyTheCaption()
        {
            var method = typeof(SettingsControlFactory).GetMethod("FormatFilenamePreview", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);
            UnderCulture("ru-RU", () =>
            {
                var preview = Assert.IsType<string>(method.Invoke(null, new object[] { "yyyyMMdd", "png" }));
                Assert.Matches(Cyrillic, preview);
                Assert.DoesNotContain("Example:", preview);
                Assert.Matches(@"\d{8}\.png$", preview);
            });
            UnderCulture("en-US", () =>
            {
                var preview = Assert.IsType<string>(method.Invoke(null, new object[] { "yyyyMMdd", "png" }));
                Assert.StartsWith("Example:", preview);
                Assert.Matches(@"\d{8}\.png$", preview);
            });
        }
    }
}
