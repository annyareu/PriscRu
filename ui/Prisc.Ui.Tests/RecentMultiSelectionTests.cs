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
using Avalonia.Interactivity;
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
            private readonly SettingsRoot _old = SettingsRoot.Current;
            private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
            public readonly string Root = Directory.CreateTempSubdirectory("prisc-recent-test-").FullName;
            public readonly SessionManager Manager;
            public readonly SessionInfo[] Items;
            public readonly RecentSessionsPage Page;
            public readonly Window Window;
            public readonly ListBox List;

            public Fixture(params string[] names)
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
                Page = new RecentSessionsPage(Manager);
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
