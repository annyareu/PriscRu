using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using System.Threading.Tasks;
using Prisc.UI.Helpers;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.UI;
using Prisc.UI.Dialogs;
using Prisc.UI.Services;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RecentMultiSelectionTests
    {
        private sealed class Fixture : IDisposable
        {
            public bool ClipboardForeground = true;
            public int ClipboardWrites { get; private set; }
            private readonly SettingsRoot _old = SettingsRoot.Current;
            private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
            public readonly string Root = Directory.CreateTempSubdirectory("prisc-recent-test-").FullName;
            public readonly SessionManager Manager;
            public readonly SessionInfo[] Items;
            public readonly RecentSessionsPage Page;
            public readonly Window Window;
            public readonly ListBox List;

            public Fixture(params string[] names) : this(null, names) { }

            public Fixture(Func<SessionManager, SessionInfo, Predicate<SessionInfo>, bool> tryDeleteCleanup,
                params string[] names)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
                SettingsRoot.Current = new SettingsRoot();
                var styles = new Uri("avares://Prisc.Ui/Assets/AppResources.axaml");
                Application.Current.Styles.Add(new StyleInclude(styles) { Source = styles });
                foreach (var n in new[] { "VectorGeometries.axaml", "VectorIcons.axaml" })
                {
                    var uri = new Uri("avares://Prisc.Ui/Assets/" + n);
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
                }
                var path = Directory.CreateDirectory(Path.Combine(Root, "sessions")).FullName;
                Manager = new SessionManager(path); // never opens a real profile or runs retention
                var now = DateTime.UtcNow;
                Items = names.Select((n, i) =>
                {
                    var dir = Directory.CreateDirectory(Path.Combine(path, n)).FullName;
                    var item = Manager.CreateSessionInDirectory(dir);
                    item.Name = n;
                    item.CreatedUtc = now.AddDays(-i);
                    File.WriteAllText(Path.Combine(dir, "owned.bin"), "synthetic");
                    return item;
                }).ToArray();
                var clipboard = new FocusedTextClipboard.Backend(
                    window => ClipboardForeground && window.IsActive && window.IsVisible,
                    async (window, allowed) => allowed() ? await window.Clipboard.TryGetTextAsync() : null,
                    async (window, text, allowed) =>
                    {
                        if (!allowed()) return false;
                        ClipboardWrites++;
                        await window.Clipboard.SetTextAsync(text);
                        return true;
                    });
                Page = new RecentSessionsPage(Manager, tryDeleteCleanup == null ? null
                    : (item, guard) => tryDeleteCleanup(Manager, item, guard), clipboard);
                Window = new Window { Width = 820, Height = 880, Content = Page };
                Window.Show();
                Pump();
                List = Page.FindControl<ListBox>("SessionList");
            }

            public void Click(int i, RawInputModifiers mods = RawInputModifiers.None)
            {
                var item = Items[i];
                List.ScrollIntoView(item);
                Pump();
                var row = Assert.IsType<ListBoxItem>(List.ContainerFromItem(item));
                var card = row.GetVisualDescendants().OfType<Grid>().Single(c => c.Name == "SessionCard");
                ClickControl(Window, card, new Point(14, card.Bounds.Height * .53), mods);
            }

            public void Delete()
            {
                Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                Window.KeyRelease(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                Pump();
            }

            public MessageDialog Dialog => Assert.Single(Window.OwnedWindows.OfType<MessageDialog>());
            public void Choose(string name)
            {
                var dlg = Dialog;
                var b = dlg.FindControl<Button>(name);
                ClickControl(dlg, b, new Point(b.Bounds.Width / 2, b.Bounds.Height / 2));
            }

            public void Expect(params int[] indices) =>
                Assert.Equal(indices.Order().ToArray(), List.SelectedItems.OfType<SessionInfo>()
                       .Select(s => Array.IndexOf(Items, s)).Order().ToArray());
            public bool FolderExists(int n) => Directory.Exists(Path.GetDirectoryName(Items[n].FilePath));

            public void Dispose()
            {
                foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
                Window.Close(); Manager.Dispose();
                foreach (var s in Manager.Sessions.ToArray()) s.Dispose();
                Pump();
                SettingsRoot.Current = _old; CultureInfo.CurrentUICulture = _culture;
                Directory.Delete(Root, true);
            }
        }

        private static void Pump() => Dispatcher.UIThread.RunJobs();

        private static void ClickControl(Window w, Control c, Point p, RawInputModifiers mods = RawInputModifiers.None)
        {
            var point = c.TranslatePoint(p, w);
            Assert.True(point.HasValue);
            w.MouseMove(point.Value, mods);
            w.MouseDown(point.Value, MouseButton.Left, mods);
            w.MouseUp(point.Value, MouseButton.Left, mods);
            Pump();
        }

        [AvaloniaFact]
        public void Session_settings_are_moved_to_collapsible_recent_header_and_keep_original_model()
        {
            using var f = new Fixture("one", "two");
            var root = SettingsRoot.Current;
            var settings = root.Editor;
            var factory = new SettingsControlFactory(() => f.Window, settings);
            var content = factory.GetSessionSettingsContent();
            f.Page.SetSessionSettingsContent(content);
            Pump();

            var toggle = f.Page.FindControl<ToggleButton>("SessionSettingsToggle");
            var body = f.Page.FindControl<ContentControl>("SessionSettingsBody");
            Assert.True(toggle.IsEffectivelyVisible);
            Assert.False(body.IsVisible);
            ClickControl(f.Window, toggle, new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2));
            Assert.True(body.IsVisible);
            Assert.Equal(180d, Assert.IsType<Avalonia.Media.RotateTransform>(
                f.Page.FindControl<PathIcon>("SessionSettingsChevron").RenderTransform).Angle);

            var restoreLabel = Prisc.Localization.Loc.T("Ui_RestoreSessionsOnStartup_9e22bc08");
            var retentionLabel = Prisc.Localization.Loc.T("Ui_DeleteSessionsAfter_14d4bf9c");
            var labels = content.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains(restoreLabel, labels);
            Assert.Contains(retentionLabel, labels);
            var checkbox = Assert.Single(content.GetLogicalDescendants().OfType<CheckBox>());
            var number = Assert.Single(content.GetLogicalDescendants().OfType<ScrollableUrsaSpinner>());
            var unit = Assert.Single(content.GetLogicalDescendants().OfType<ComboBox>());
            Assert.True(settings.RestoreSessionsOnPriscStart);
            Assert.Equal(30, settings.DeleteSessionsAfter.Number);
            Assert.Equal(TimeOptionUnit.Days, settings.DeleteSessionsAfter.Unit);

            ClickControl(f.Window, checkbox, new Point(checkbox.Bounds.Width / 2, checkbox.Bounds.Height / 2));
            Assert.False(settings.RestoreSessionsOnPriscStart);
            number.Value = 42;
            unit.SelectedItem = TimeOptionUnit.Weeks;
            Pump();
            Assert.Equal(42, settings.DeleteSessionsAfter.Number);
            Assert.Equal(TimeOptionUnit.Weeks, settings.DeleteSessionsAfter.Unit);

            // The same settings object is serialized under its existing keys, not a migrated
            // duplicate; no real user profile and no retention timer are touched by this fixture.
            var path = Path.Combine(f.Root, "synthetic-settings.json");
            SettingsService.Save(root, path);
            var restored = SettingsService.Load(path);
            Assert.False(restored.Editor.RestoreSessionsOnPriscStart);
            Assert.Equal(42, restored.Editor.DeleteSessionsAfter.Number);
            Assert.Equal(TimeOptionUnit.Weeks, restored.Editor.DeleteSessionsAfter.Unit);

            var editorPage = factory.GetEditorSettingsPanel();
            var editorLabels = editorPage.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.DoesNotContain(restoreLabel, editorLabels);
            Assert.DoesNotContain(retentionLabel, editorLabels);
            Assert.Contains(Prisc.Localization.Loc.Translate("Layout"), editorLabels);
            Assert.Equal("Настройки редактора", Prisc.Localization.Loc.T("Ui_EditorSessions_95a2f786"));
            ClickControl(f.Window, toggle, new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2));
            Assert.False(body.IsVisible);
            Assert.All(Enumerable.Range(0, 2), i => Assert.True(f.FolderExists(i)));
        }

        private static void OpenCleanup(Fixture f)
        {
            f.Page.SetSessionSettingsContent(new SettingsControlFactory(() => f.Window, SettingsRoot.Current.Editor)
                .GetSessionSettingsContent());
            Pump();
            var toggle = f.Page.FindControl<ToggleButton>("SessionSettingsToggle");
            ClickControl(f.Window, toggle, new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2));
            Assert.True(f.Page.FindControl<ContentControl>("SessionSettingsBody").IsVisible);
        }

        private static DateTime AtLocalDay(DateTime day, int hours = 12) =>
            DateTime.SpecifyKind(day.Date.AddHours(hours), DateTimeKind.Local).ToUniversalTime();

        private static void ClickCleanup(Fixture f, string name)
        {
            var button = f.Page.FindControl<Button>(name);
            Pump();
            Assert.True(button.IsEffectivelyEnabled);
            ClickControl(f.Window, button, new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
        }

        [AvaloniaFact]
        public void Cleanup_cutoff_includes_entire_local_day_and_keeps_newer_starred_busy_linked_and_external_files()
        {
            using var f = new Fixture("old", "boundary", "new", "favorite", "busy", "old-source", "new-output");
            var cutoff = DateTime.Today.AddDays(-7);
            f.Items[0].CreatedUtc = AtLocalDay(cutoff.AddDays(-1));
            f.Items[1].CreatedUtc = AtLocalDay(cutoff, 23).AddMinutes(59);
            f.Items[2].CreatedUtc = AtLocalDay(cutoff.AddDays(1), 0);
            f.Items[3].CreatedUtc = AtLocalDay(cutoff.AddDays(-2));
            f.Items[4].CreatedUtc = AtLocalDay(cutoff.AddDays(-3));
            f.Items[5].CreatedUtc = AtLocalDay(cutoff.AddDays(-4));
            f.Items[6].CreatedUtc = AtLocalDay(cutoff.AddDays(2));
            f.Items[3].Starred = true;
            f.Items[4].OpenEditor = new SessionOpenEditor { IsVideoEditor = true };
            f.Items[5].ContentKind = "video";
            f.Items[5].VideoPath = Path.Combine(Path.GetDirectoryName(f.Items[5].FilePath), "source.mp4");
            File.WriteAllText(f.Items[5].VideoPath, "synthetic");
            f.Items[6].SourceVideoPath = f.Items[5].VideoPath;
            var outside = Path.Combine(f.Root, "external.png");
            File.WriteAllText(outside, "keep outside");
            f.Items[0].SaveDestination = outside;

            // Date cleanup is across all sessions, not only the current Recent filter.
            ((Prisc.UI.Controls.CollapsingSegmentedBar)f.Page.HeaderContent).SelectedValue = RecentFilter.Starred;
            Pump();
            OpenCleanup(f);
            f.Page.FindControl<CalendarDatePicker>("CleanupThrough").SelectedDate = cutoff;
            Pump();
            Assert.Contains("Папок к удалению: 2", f.Page.FindControl<TextBlock>("CleanupPreview").Text);
            ClickCleanup(f, "CleanupRangeButton");
            Assert.Contains(cutoff.ToString("dd.MM.yyyy"), f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Pump();
            Assert.All(Enumerable.Range(0, 7), i => Assert.True(f.FolderExists(i)));

            ClickCleanup(f, "CleanupRangeButton");
            f.Choose("TrueButton");
            Assert.Contains("Папок удалено: 2", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.False(f.FolderExists(0)); Assert.False(f.FolderExists(1));
            Assert.All(Enumerable.Range(2, 5), i => Assert.True(f.FolderExists(i)));
            Assert.Equal("keep outside", File.ReadAllText(outside));
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Cleanup_bounded_range_or_explicit_all_uses_same_confirmation_and_keep_rules(bool all)
        {
            using var f = new Fixture("earlier", "selected", "newer", "favorite");
            var day = DateTime.Today.AddDays(-7);
            f.Items[0].CreatedUtc = AtLocalDay(day.AddDays(-1));
            f.Items[1].CreatedUtc = AtLocalDay(day);
            f.Items[2].CreatedUtc = AtLocalDay(day.AddDays(1));
            f.Items[3].CreatedUtc = AtLocalDay(day);
            f.Items[3].Starred = true;
            OpenCleanup(f);
            Assert.False(f.Page.FindControl<Button>("CleanupRangeButton").IsEnabled);
            if (!all)
            {
                var from = f.Page.FindControl<CalendarDatePicker>("CleanupFrom");
                var through = f.Page.FindControl<CalendarDatePicker>("CleanupThrough");
                through.SelectedDate = day;
                from.SelectedDate = day.AddDays(1);
                Pump();
                Assert.False(f.Page.FindControl<Button>("CleanupRangeButton").IsEnabled);
                from.SelectedDate = day;
                Pump();
            }
            ClickCleanup(f, all ? "CleanupAllButton" : "CleanupRangeButton");
            var text = f.Dialog.FindControl<TextBlock>("ContentText").Text;
            Assert.Contains(all ? "За всё время" : day.ToString("dd.MM.yyyy"), text);
            Assert.All(Enumerable.Range(0, 4), i => Assert.True(f.FolderExists(i)));
            f.Choose("TrueButton");
            f.Choose("TrueButton"); // summary reports the intentionally preserved favorite
            Assert.Equal(!all, f.FolderExists(0));
            Assert.False(f.FolderExists(1));
            Assert.Equal(!all, f.FolderExists(2));
            Assert.True(f.FolderExists(3));
        }

        [AvaloniaFact]
        public void Cleanup_rechecks_authorized_snapshot_after_prompt_without_enlarging_it()
        {
            using var f = new Fixture("first", "newly-starred", "moved-to-newer");
            var day = DateTime.Today.AddDays(-7);
            foreach (var item in f.Items)
                item.CreatedUtc = AtLocalDay(day);
            OpenCleanup(f);
            f.Page.FindControl<CalendarDatePicker>("CleanupThrough").SelectedDate = day;
            Pump();
            ClickCleanup(f, "CleanupRangeButton");
            Assert.Contains("Папок к удалению: 3", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Items[1].Starred = true;
            f.Items[2].CreatedUtc = AtLocalDay(day.AddDays(1));
            var newFolder = Directory.CreateDirectory(Path.Combine(f.Manager.SessionRoot, "incoming")).FullName;
            var newSession = f.Manager.CreateSessionInDirectory(newFolder);
            newSession.CreatedUtc = AtLocalDay(day);
            f.Choose("TrueButton");
            Assert.Contains("Папок удалено: 1", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.False(f.FolderExists(0)); Assert.True(f.FolderExists(1)); Assert.True(f.FolderExists(2));
            Assert.True(Directory.Exists(newFolder));
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Cleanup_failed_or_skipped_child_protects_older_sources_even_if_entry_disappears(bool ioFailure)
        {
            var attempted = new List<string>();
            using var f = new Fixture((manager, item, guard) =>
            {
                attempted.Add(item.Name);
                if (item.Name != "child")
                    return manager.TryDeleteSession(item, guard);

                Assert.True(guard(item)); // actual child is visited before its source
                if (!ioFailure)
                    return false; // a new busy/otherwise ineligible condition
                // Match the manager's real failure boundary: entry disposed and removed, but
                // its directory survives an IO error. The live graph alone loses this link.
                manager.Sessions.Remove(item);
                item.Dispose();
                throw new IOException("Synthetic directory deletion failure.");
            }, "grandparent", "parent", "child", "independent");
            var day = DateTime.Today.AddDays(-7);
            // Deliberately reverse creation times: a timestamp sort would delete source first.
            f.Items[0].CreatedUtc = AtLocalDay(day, 23);
            f.Items[1].CreatedUtc = AtLocalDay(day, 22);
            f.Items[2].CreatedUtc = AtLocalDay(day, 1);
            f.Items[3].CreatedUtc = AtLocalDay(day, 12);
            foreach (var item in f.Items.Take(3))
            {
                item.ContentKind = "video";
                item.VideoPath = Path.Combine(Path.GetDirectoryName(item.FilePath), "video.mp4");
                File.WriteAllText(item.VideoPath, "synthetic");
            }
            f.Items[1].SourceVideoPath = f.Items[0].VideoPath;
            f.Items[2].SourceVideoPath = f.Items[1].VideoPath;

            OpenCleanup(f);
            ClickCleanup(f, "CleanupAllButton");
            Assert.Contains("Папок к удалению: 4", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            var result = f.Dialog.FindControl<TextBlock>("ContentText").Text;
            Assert.Contains("Папок удалено: 1", result);
            Assert.Contains(ioFailure ? "Не удалось удалить полностью: 1" : "Не удалось удалить полностью: 0", result);
            f.Choose("TrueButton");

            Assert.Equal(2, attempted.Count);
            Assert.Contains("child", attempted);
            Assert.Contains("independent", attempted);
            Assert.All(Enumerable.Range(0, 3), i => Assert.True(f.FolderExists(i)));
            Assert.False(f.FolderExists(3));
        }

        [AvaloniaFact]
        public void Cleanup_cyclic_sources_are_not_offered_for_removal()
        {
            using var f = new Fixture("left", "right");
            var day = DateTime.Today.AddDays(-7);
            foreach (var item in f.Items)
            {
                item.CreatedUtc = AtLocalDay(day);
                item.ContentKind = "video";
                item.VideoPath = Path.Combine(Path.GetDirectoryName(item.FilePath), "video.mp4");
                File.WriteAllText(item.VideoPath, "synthetic");
            }
            f.Items[0].SourceVideoPath = f.Items[1].VideoPath;
            f.Items[1].SourceVideoPath = f.Items[0].VideoPath;
            OpenCleanup(f);
            f.Page.FindControl<CalendarDatePicker>("CleanupThrough").SelectedDate = day;
            Pump();
            Assert.Contains("Папок к удалению: 0", f.Page.FindControl<TextBlock>("CleanupPreview").Text);
            Assert.False(f.Page.FindControl<Button>("CleanupRangeButton").IsEnabled);
            ClickCleanup(f, "CleanupAllButton");
            Assert.Contains("ничего не удалено", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.True(f.FolderExists(0)); Assert.True(f.FolderExists(1));
        }

        [AvaloniaFact]
        public void Native_click_Ctrl_toggle_Shift_reversed_cross_dates_and_single_replace()
        {
            using var f = new Fixture("a", "b", "c", "d", "e");
            Assert.NotEqual(f.Items[0].RecentGroupHeading, f.Items[1].RecentGroupHeading);
            f.Click(0); f.Expect(0);
            f.Click(2, RawInputModifiers.Control); f.Expect(0, 2);
            f.Click(0, RawInputModifiers.Control); f.Expect(2);
            f.Click(3); f.Click(0, RawInputModifiers.Shift); f.Expect(0, 1, 2, 3);
            var button = f.Page.FindControl<Button>("DeleteSelectionButton");
            Assert.True(button.IsVisible);
            Assert.Equal("Удалить выбранные (4)", button.Content);
            f.Click(4); f.Expect(4); Assert.False(button.IsVisible);
        }

        [AvaloniaFact]
        public void Delete_key_cancel_and_confirm_only_selected_temp_folders_never_export_or_prefix_sibling()
        {
            using var f = new Fixture("foo", "foo2", "other");
            var external = Path.Combine(f.Root, "export.png");
            File.WriteAllText(external, "keep outside");
            f.Items[0].SaveDestination = external;
            f.Click(0); f.Click(2, RawInputModifiers.Control); f.Expect(0, 2);
            f.Delete();
            var prompt = f.Dialog;
            Assert.Contains("Папок к удалению: 2", prompt.FindControl<TextBlock>("ContentText").Text);
            prompt.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
            Assert.All(Enumerable.Range(0, 3), i => Assert.True(f.FolderExists(i)));
            var button = f.Page.FindControl<Button>("DeleteSelectionButton");
            ClickControl(f.Window, button, new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
            f.Choose("TrueButton");
            Assert.False(f.FolderExists(0)); Assert.True(f.FolderExists(1)); Assert.False(f.FolderExists(2));
            Assert.Contains(f.Items[1], f.Manager.Sessions);
            Assert.Equal("keep outside", File.ReadAllText(external));
        }

        [AvaloniaFact]
        public void Enter_confirms_existing_multi_delete_and_focused_cancel_still_cancels()
        {
            using var f = new Fixture("one", "two", "three");
            f.Click(0); f.Click(2, RawInputModifiers.Control);
            f.Delete();
            var prompt = f.Dialog;
            prompt.FindControl<Button>("FalseButton").Focus();
            Pump();
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            if (prompt.IsVisible)
                prompt.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.Empty(f.Window.OwnedWindows.OfType<MessageDialog>());
            Assert.All(Enumerable.Range(0, 3), i => Assert.True(f.FolderExists(i)));

            f.Click(0); f.Click(2, RawInputModifiers.Control);
            f.Delete();
            prompt = f.Dialog;
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            if (prompt.IsVisible)
                prompt.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.Empty(f.Window.OwnedWindows.OfType<MessageDialog>());
            Assert.False(f.FolderExists(0)); Assert.True(f.FolderExists(1)); Assert.False(f.FolderExists(2));
        }

        [AvaloniaFact]
        public void Enter_confirms_existing_single_delete_and_modified_Delete_does_not_open_a_prompt()
        {
            using var f = new Fixture("one", "two");
            f.Click(0);
            f.Window.KeyPress(Key.Delete, RawInputModifiers.Control, PhysicalKey.Delete, null);
            f.Window.KeyRelease(Key.Delete, RawInputModifiers.Control, PhysicalKey.Delete, null);
            Pump();
            Assert.Empty(f.Window.OwnedWindows.OfType<MessageDialog>());
            f.Delete();
            var prompt = f.Dialog;
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            if (prompt.IsVisible)
                prompt.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.False(f.FolderExists(0)); Assert.True(f.FolderExists(1));
        }

        [AvaloniaTheory]
        [InlineData("TrueButton", MessageDialogChoice.Primary)]
        [InlineData("AltButton", MessageDialogChoice.Alternate)]
        [InlineData("FalseButton", MessageDialogChoice.Cancel)]
        public async Task Enter_in_three_way_confirmation_uses_the_focused_choice(string buttonName, MessageDialogChoice choice)
        {
            using var f = new Fixture("one");
            var prompt = new MessageDialog(NiceDialogIcon.Warning, "synthetic", "Test",
                "Remove entry only", "Cancel", altTxt: "Remove entry and outside file");
            var result = prompt.ShowDialog<bool?>(f.Window);
            Pump();
            var button = prompt.FindControl<Button>(buttonName);
            Assert.True(button.Focus());
            Pump();
            prompt.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            if (prompt.IsVisible)
                prompt.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.True(result.IsCompleted);
            Assert.Equal(choice, prompt.Choice);
            Assert.Equal(choice == MessageDialogChoice.Primary, await result);
            Assert.True(f.FolderExists(0));
        }

        [AvaloniaFact]
        public async Task Ctrl_C_and_Copy_button_copy_same_selected_image_and_multi_selection_does_not_replace_clipboard()
        {
            // The Windows implementation deliberately uses native CF_DIB rather than the
            // headless clipboard. This deterministic fixture verifies the real non-Windows path.
            Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows native image clipboard not available in headless fixture.");
            using var f = new Fixture("first", "second");
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aF8sAAAAASUVORK5CYII=");
            var image = Path.Combine(Path.GetDirectoryName(f.Items[0].FilePath), "preview.png");
            File.WriteAllBytes(image, png);
            f.Items[0].PreviewImgPath = image;
            f.Click(0);
            f.Window.KeyPress(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            f.Window.KeyRelease(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            Pump();
            await Task.Yield();
            var format = DataFormat.CreateBytesPlatformFormat(OperatingSystem.IsMacOS() ? "public.png" : "image/png");
            using (var data = await f.Window.Clipboard.TryGetDataAsync())
                Assert.Equal(png, await data.TryGetValueAsync(format));

            await f.Window.Clipboard.SetTextAsync("sentinel");
            f.Click(1, RawInputModifiers.Control);
            f.Window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
            f.Window.KeyRelease(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
            Pump();
            Assert.Equal("sentinel", await f.Window.Clipboard.TryGetTextAsync());

            f.Click(0);
            var row = (ListBoxItem)f.List.ContainerFromItem(f.Items[0]);
            var copy = row.GetVisualDescendants().OfType<Button>().Single(b =>
                (string)Avalonia.Automation.AutomationProperties.GetName(b) == "Копировать в буфер");
            ClickControl(f.Window, copy, new Point(copy.Bounds.Width / 2, copy.Bounds.Height / 2));
            await Task.Yield();
            using (var data = await f.Window.Clipboard.TryGetDataAsync())
                Assert.Equal(png, await data.TryGetValueAsync(format));
        }

        [AvaloniaFact]
        public async Task Ctrl_C_on_focused_upload_link_copies_url_not_parent_session()
        {
            using var f = new Fixture("first", "second");
            var record = new UploadRecord { Url = "https://example.invalid/synthetic" };
            f.Items[0].Uploads = new[] { record };
            f.Click(0);
            var row = (ListBoxItem)f.List.ContainerFromItem(f.Items[0]);
            var link = row.GetVisualDescendants().OfType<HyperlinkButton>()
                .Single(x => ReferenceEquals(x.DataContext, record));
            Assert.True(link.Focus());
            Pump();
            await f.Window.Clipboard.SetTextAsync("sentinel");
            f.Window.KeyPress(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            f.Window.KeyRelease(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            Pump();
            await Task.Yield();
            Assert.Equal(record.Url, await f.Window.Clipboard.TryGetTextAsync());
            Assert.Equal(1, f.ClipboardWrites);
            f.Expect(0);

            // The same routed key with a stale native foreground must not reach
            // the clipboard or fall through to copying the parent session.
            f.ClipboardForeground = false;
            await f.Window.Clipboard.SetTextAsync("foreign sentinel");
            bool? deniedKeyHandled = null;
            f.Window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.PhysicalKey == PhysicalKey.C)
                    deniedKeyHandled = e.Handled;
            }, RoutingStrategies.Bubble, handledEventsToo: true);
            f.Window.KeyPress(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            f.Window.KeyRelease(Key.None, RawInputModifiers.Control, PhysicalKey.C, "с");
            Pump();
            await Task.Yield();
            Assert.Equal("foreign sentinel", await f.Window.Clipboard.TryGetTextAsync());
            Assert.Equal(1, f.ClipboardWrites);
            Assert.Equal(true, deniedKeyHandled);
            f.Expect(0);
            Assert.Empty(f.Window.OwnedWindows.OfType<MessageDialog>());
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Rename_Enter_saves_from_text_but_cancels_when_Cancel_button_has_focus(bool cancelFocused)
        {
            using var f = new Fixture("one", "two");
            f.Click(0);
            var row = (ListBoxItem)f.List.ContainerFromItem(f.Items[0]);
            var button = row.GetVisualDescendants().OfType<Button>()
                .Single(b => (string)Avalonia.Automation.AutomationProperties.GetName(b)
                    == Prisc.Localization.Loc.T("Ui_Rename_3064d79a"));
            var rename = f.Page.FindControl<Prisc.UI.Controls.RenameSessionPopup>("renamePopup");
            ClickControl(f.Window, button, new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
            Assert.True(rename.IsOpen);
            var name = rename.FindControl<TextBox>("txtName");
            var cancel = rename.FindControl<Button>("btnCancel");
            name.Text = "changed";
            Control target = cancelFocused ? cancel : name;
            Assert.True(target.Focus());
            Pump();
            TopLevel.GetTopLevel(target).KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.False(rename.IsOpen);
            Assert.Equal(cancelFocused ? "one" : "changed", f.Items[0].Name);
        }

        [AvaloniaFact]
        public void Ctrl_A_selects_only_visible_entries_even_on_Cyrillic_keyboard()
        {
            using var f = new Fixture("first", "video", "third");
            f.Items[1].ContentKind = "video";
            ((Prisc.UI.Controls.CollapsingSegmentedBar)f.Page.HeaderContent).SelectedValue = RecentFilter.Image;
            Pump();
            f.Click(0);
            f.Window.KeyPress(Key.None, RawInputModifiers.Control, PhysicalKey.A, "ф");
            f.Window.KeyRelease(Key.None, RawInputModifiers.Control, PhysicalKey.A, "ф");
            Pump();
            f.Expect(0, 2);
            Assert.True(f.Page.FindControl<Button>("DeleteSelectionButton").IsVisible);
        }

        [AvaloniaFact]
        public void Filter_drops_hidden_rows_restores_anchor_and_range_only_uses_visible_order()
        {
            using var f = new Fixture("first", "video", "third", "fourth");
            f.Items[1].ContentKind = "video";
            f.Click(0); f.Click(1, RawInputModifiers.Control); f.Click(2, RawInputModifiers.Control);
            ((Prisc.UI.Controls.CollapsingSegmentedBar)f.Page.HeaderContent).SelectedValue = RecentFilter.Image;
            Pump();
            f.Expect(0, 2);
            f.Click(3, RawInputModifiers.Shift); f.Expect(2, 3);
            f.Delete();
            Assert.Contains("Папок к удалению: 2", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.True(f.FolderExists(0)); Assert.True(f.FolderExists(1));
            Assert.False(f.FolderExists(2)); Assert.False(f.FolderExists(3));
        }

        [AvaloniaFact]
        public void Hidden_active_render_protects_its_source_and_is_never_cancelled()
        {
            using var f = new Fixture("source", "busy-render", "spare");
            f.Items[1].ContentKind = "video";
            f.Items[1].EditSourceVideoPath = f.Items[0].RenderSourceKey;
            var render = new VideoRender(f.Items[1], null);
            f.Items[1].ActiveRender = render;
            ((Prisc.UI.Controls.CollapsingSegmentedBar)f.Page.HeaderContent).SelectedValue = RecentFilter.Image;
            Pump();
            f.Click(0); f.Click(2, RawInputModifiers.Shift); f.Expect(0, 2);
            f.Delete();
            Assert.Contains("Папок к удалению: 1", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.Contains("Папок удалено: 1", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.True(f.FolderExists(0)); Assert.True(f.FolderExists(1));
            Assert.False(f.FolderExists(2)); Assert.False(render.IsCanceled);
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void Row_trash_targets_the_selected_set_only_if_invoked_on_a_selected_card(bool selected)
        {
            using var f = new Fixture("one", "two", "three");
            f.Click(0); f.Click(2, RawInputModifiers.Control);
            var row = (ListBoxItem)f.List.ContainerFromItem(f.Items[selected ? 0 : 1]);
            var trash = row.GetVisualDescendants().OfType<Button>().Single(b =>
                (string)Avalonia.Automation.AutomationProperties.GetName(b) == "Удалить");
            ClickControl(f.Window, trash, new Point(trash.Bounds.Width / 2, trash.Bounds.Height / 2));
            if (selected) Assert.Contains("Папок к удалению: 2", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            else Assert.DoesNotContain("Папок к удалению", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.Equal(!selected, f.FolderExists(0));
            Assert.Equal(selected, f.FolderExists(1));
            Assert.Equal(!selected, f.FolderExists(2));
        }

        [AvaloniaFact]
        public void Date_caption_is_not_a_selectable_entry()
        {
            using var f = new Fixture("one", "two", "three");
            f.Click(0); f.Click(2, RawInputModifiers.Control);
            var row = (ListBoxItem)f.List.ContainerFromItem(f.Items[1]);
            var caption = row.GetVisualDescendants().OfType<TextBlock>()
                .Single(x => x.Text == f.Items[1].RecentGroupHeading);
            ClickControl(f.Window, caption, new Point(4, caption.Bounds.Height / 2));
            f.Expect(0, 2);
        }

        [AvaloniaFact]
        public void Stale_instance_cannot_delete_a_replacement_with_the_same_path()
        {
            using var f = new Fixture("one", "two");
            var old = f.Items[0];
            var dir = Path.GetDirectoryName(old.FilePath);
            Assert.True(f.Manager.TryDeleteSession(old));
            Directory.CreateDirectory(dir);
            var replacement = f.Manager.CreateSessionInDirectory(dir);
            f.Manager.ForgetDeletedDirectory(dir); // delayed event for the previous occupant
            Pump();
            Assert.False(f.Manager.TryDeleteSession(old));
            Assert.True(File.Exists(replacement.FilePath));
            Assert.Contains(replacement, f.Manager.Sessions);
        }

        [AvaloniaFact]
        public void Locked_temp_folder_reports_partial_failure_and_continues_with_other_selected_folder()
        {
            Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.UserName == "root",
                "Unix root bypasses the file-permission fixture.");
            using var f = new Fixture("locked", "deletable", "untouched");
            var sub = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(f.Items[0].FilePath), "media")).FullName;
            var file = Path.Combine(sub, "part.bin");
            File.WriteAllText(file, "synthetic");
            FileStream held = null;
            if (OperatingSystem.IsWindows())
                held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            else
                File.SetUnixFileMode(sub, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                f.Click(0); f.Click(1, RawInputModifiers.Control);
                f.Delete(); f.Choose("TrueButton");
                var body = f.Dialog.FindControl<TextBlock>("ContentText").Text;
                Assert.Contains("Папок удалено: 1", body);
                Assert.Contains("Не удалось удалить полностью: 1", body);
                f.Choose("TrueButton");
                Assert.True(File.Exists(file)); Assert.False(f.FolderExists(1)); Assert.True(f.FolderExists(2));
            }
            finally
            {
                held?.Dispose();
                if (!OperatingSystem.IsWindows() && Directory.Exists(sub))
                    File.SetUnixFileMode(sub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        [AvaloniaFact]
        public void Batch_rechecks_snapshot_after_prompt_and_never_promotes_busy_entries_or_new_capture()
        {
            using var f = new Fixture("first", "second", "third", "fourth");
            f.Items[2].OpenEditor = new SessionOpenEditor { IsVideoEditor = true };
            f.Click(0); f.Click(2, RawInputModifiers.Shift); f.Expect(0, 1, 2);
            f.Delete();
            Assert.Contains("Будет пропущено: 1", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Items[2].OpenEditor = null; // not in original eligible snapshot
            f.Items[1].ActiveUpload = new ActiveUpload("busy", f.Items[1]);
            var incoming = Directory.CreateDirectory(Path.Combine(f.Manager.SessionRoot, "incoming")).FullName;
            var incomingSession = f.Manager.CreateSessionInDirectory(incoming);
            f.Choose("TrueButton");
            Assert.Contains("Папок удалено: 1", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            Assert.Contains("Пропущено (заняты или недоступны): 2", f.Dialog.FindControl<TextBlock>("ContentText").Text);
            f.Choose("TrueButton");
            Assert.False(f.FolderExists(0)); Assert.True(f.FolderExists(1)); Assert.True(f.FolderExists(2));
            Assert.True(f.FolderExists(3)); Assert.Contains(incomingSession, f.Manager.Sessions);
        }
    }
}
