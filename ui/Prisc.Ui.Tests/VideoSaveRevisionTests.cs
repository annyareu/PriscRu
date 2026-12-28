using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Prisc.Config;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls.Presets;
using Prisc.UI.Services;
using Prisc.UI.VideoEditor;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public sealed class VideoSaveRevisionTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "PriscVideoSaveTest", Guid.NewGuid().ToString("N"));

        public VideoSaveRevisionTests() => Directory.CreateDirectory(_root);
        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch { }
        }

        private static void UnderCulture(string name, Action test)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                test();
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }

        [Theory]
        [InlineData("ru-RU", "Сохранить видео…", "Сохранение видео", "Сохранить", "Готовое видео — ")]
        [InlineData("en-US", "Save video…", "Save video", "Save", "Finished video — ")]
        public void Separate_save_labels_and_generated_prefix_are_localized(string culture, string top,
            string title, string confirm, string prefix)
        {
            UnderCulture(culture, () =>
            {
                Assert.Equal(top, Loc.T("VideoSave_MenuButton"));
                Assert.Equal(title, Loc.T("VideoSave_DialogTitle"));
                Assert.Equal(confirm, Loc.T("VideoSave_ConfirmButton"));
                Assert.Contains("Ctrl+S", Loc.T("VideoSave_MenuTooltip"));
                Assert.Equal(prefix + "Мой файл", VideoRenderManager.GeneratedNameFor("Мой файл"));
            });
        }

        [Fact]
        public void Original_action_uses_recorded_or_imported_source_only_and_checks_existence_again()
        {
            var original = Path.Combine(_root, "original.mp4");
            var imported = Path.Combine(_root, "imported.mp4");
            File.WriteAllBytes(imported, new byte[] { 1 });
            Assert.Equal(original, OriginalVideoActions.ResolvePath(original, imported));
            Assert.False(OriginalVideoActions.CanOpen(original)); // no accidental fallback when moved
            Assert.Equal(imported, OriginalVideoActions.ResolvePath(null, imported));
            Assert.True(OriginalVideoActions.CanOpen(imported));
            File.Delete(imported);
            Assert.False(OriginalVideoActions.CanOpen(imported)); // external deletion after the editor opens
            Assert.Null(OriginalVideoActions.ResolvePath(null, null));
        }

        [Fact]
        public void Legacy_and_new_prefixes_are_recognized_across_ui_cultures_without_mutating_the_session()
        {
            var file = Path.Combine(_root, "session.json");
            var sourcePath = Path.Combine(_root, "source.mp4");
            var renderPath = Path.Combine(_root, "final.mp4");
            using var session = new SessionInfo(file);
            session.EditSourceVideoPath = sourcePath;
            session.VideoPath = renderPath;
            foreach (var oldName in new[] { "Render - Clip", "Finished video — Clip", "Готовое видео — Clip" })
            {
                session.Name = oldName;
                foreach (var culture in new[] { "ru-RU", "en-US" })
                    UnderCulture(culture, () => Assert.Equal("Clip", VideoRenderManager.NameWithoutRenderedPrefix(session)));
                Assert.Equal(oldName, session.Name);
                Assert.Equal(sourcePath, session.EditSourceVideoPath);
                Assert.Equal(renderPath, session.VideoPath);
            }

            session.GeneratedRenderName = "Готовое видео — Clip";
            session.Name = "Готовое видео — My custom name";
            Assert.Equal(session.Name, VideoRenderManager.NameWithoutRenderedPrefix(session));
            session.GeneratedRenderName = null;
            session.EditSourceVideoPath = null;
            session.Name = "Render - This is a recording title";
            Assert.Equal(session.Name, VideoRenderManager.NameWithoutRenderedPrefix(session));
        }

        [Fact]
        public void Re_render_keeps_a_renamed_entry_but_refreshes_a_known_default()
        {
            UnderCulture("ru-RU", () =>
            {
                Assert.Equal("Готовое видео — Clip",
                    VideoRenderManager.NameForNewRender("Clip", "Render - Clip", null));
                Assert.Equal("Готовое видео — New source",
                    VideoRenderManager.NameForNewRender("New source", "Finished video — Old source", "Finished video — Old source"));
                Assert.Equal("Мой монтаж", VideoRenderManager.NameForNewRender("Clip", "Мой монтаж", null));
                Assert.Equal("Готовое видео — Custom",
                    VideoRenderManager.NameForNewRender("Clip", "Готовое видео — Custom", "Готовое видео — Old source"));
                // On an ambiguous pre-marker legacy entry, do not overwrite its current title.
                Assert.Equal("Render - Other", VideoRenderManager.NameForNewRender("Clip", "Render - Other", null));
            });
        }

        [AvaloniaFact]
        public void Video_fields_show_full_russian_labels_and_share_the_dialog_width()
        {
            UnderCulture("ru-RU", () =>
            {
                var styles = new Uri("avares://Prisc.Ui/Assets/AppResources.axaml");
                Application.Current!.Styles.Add(new StyleInclude(styles) { Source = styles });
                // Construct the exact private dialog used by ShowAsync without starting an export
                // or requiring an FFmpeg source. A duplicated layout would miss an XAML regression.
                var constructor = typeof(RenderOptionsDialog).GetConstructor(
                    BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(SettingsVideoEditor), typeof(RenderProjectInfo), typeof(RenderRequest),
                        typeof(string), typeof(string), typeof(bool) }, null);
                Assert.NotNull(constructor);
                var dialog = (RenderOptionsDialog)constructor.Invoke(new object[]
                {
                    new SettingsVideoEditor(),
                    new RenderProjectInfo(1920, 1080, 60, 1, TimeSpan.FromSeconds(5)),
                    new RenderRequest { Crf = 23 },
                    Path.Combine(_root, "final.mp4"), null, true,
                });
                try
                {
                    var layout = dialog.FindControl<PresetOptionsLayout>("layout");
                    Assert.NotNull(layout);
                    var grid = Assert.IsType<Grid>(layout.Fields);
                    Assert.Equal("Сохранение видео", dialog.Title);
                    Assert.Equal("Сохранить", layout.PrimaryButton.Content);
                    Assert.Equal(640d, dialog.Width);
                    Assert.Equal(152d, grid.ColumnDefinitions[0].Width.Value);
                    Assert.Equal(152d, layout.FindControl<Grid>("optionsGrid").ColumnDefinitions[0].Width.Value);
                    var labels = grid.Children.OfType<TextBlock>().Select(t => t.Text).ToArray();
                    Assert.Contains("Частота кадров", labels);
                    Assert.Contains("Кодировщик", labels);
                    Assert.Contains("После сохранения", labels);
                    Assert.All(grid.Children.OfType<TextBlock>(), label =>
                    {
                        Assert.Equal(TextWrapping.Wrap, label.TextWrapping);
                        Assert.Equal(TextTrimming.None, label.TextTrimming);
                    });
                    // A larger font or narrower preset list grows the row rather than trimming the name.
                    grid.Measure(new Size(dialog.Width - 32, double.PositiveInfinity));
                    Assert.True(grid.DesiredSize.Height > 0);
                }
                finally { dialog.Close(); }
            });
        }
    }
}
