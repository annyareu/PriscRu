using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Prisc.Localization;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RecordingSizeMenuTests
    {
        private sealed class Fixture : IDisposable
        {
            private readonly CultureInfo _culture = CultureInfo.CurrentUICulture;
            internal readonly RecordingSizeMenu Panel;
            internal readonly Window Window;
            internal MenuFlyout Flyout;
            internal (int W, int H) Current = (0, 0), Shape;
            internal int ShapeWrites, CapWrites, MonitorReads;
            internal (int W, int H)? Monitor = (2560, 1440);
            internal bool AllowRatio = true, Portrait;

            internal Fixture(string language)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                Panel = new RecordingSizeMenu((menu, target) => { Flyout = menu; menu.ShowAt(target); })
                {
                    GetOutputLimit = () => Current,
                    GetMonitorSize = () => { MonitorReads++; return Monitor; },
                    SelectFrameRatio = shape => { ShapeWrites++; if (AllowRatio) Shape = shape; return AllowRatio; },
                    SelectOutputLimit = limit =>
                    {
                        CapWrites++;
                        Current = Portrait ? (limit.Short, limit.Long) : (limit.Long, limit.Short);
                    },
                };
                Panel.SetFrameSize(640, 480);
                Panel.Button.Width = Panel.Button.Height = 40;
                Panel.Button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
                Panel.Button.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
                // Headless renders popup layers inside the owner, unlike desktop popup windows.
                // Give both the dropdown and its submenu real hit-testable space.
                Window = new Window { Width = 960, Height = 720, Content = new Grid { Children = { Panel.Button } } };
                foreach (string part in new[] { "TrayTips", "TrayButton" })
                {
                    var uri = new Uri($"avares://Prisc.Ui/Controls/Tray/{part}.axaml");
                    var resource = new ResourceInclude(uri) { Source = uri };
                    Application.Current.Resources.MergedDictionaries.Add(resource);
                    if (part == "TrayButton")
                    {
                        Assert.True(resource.TryGetResource(Panel.Button.GetType(), null, out var buttonTheme));
                        Panel.Button.Theme = Assert.IsType<ControlTheme>(buttonTheme);
                    }
                }
                var theme = new Uri("avares://Prisc.Ui/Controls/Tray/TrayPopups.axaml");
                Window.Styles.Add(new StyleInclude(theme) { Source = theme });
                Window.Show();
                Window.Activate();
                Pump();
            }

            private static void Pump()
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                Dispatcher.UIThread.RunJobs();
            }

            internal void Open()
            {
                Flyout?.Hide();
                Dispatcher.UIThread.RunJobs();
                Pump();
                Click(Panel.Button);
                var hit = Window.InputHitTest(Panel.Button.TranslatePoint(new Point(18, 18), Window).Value);
                Assert.True(Flyout?.IsOpen == true, $"tile: {Panel.Button.Bounds}, enabled: {Panel.Button.IsEffectivelyEnabled}, template: {Panel.Button.Template != null}, children: {Panel.Button.GetVisualDescendants().Count()}, hit: {hit}, active: {Window.IsActive}");
            }

            internal static void Click(Control control)
            {
                var root = TopLevel.GetTopLevel(control);
                Assert.NotNull(root);
                var p = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root);
                Assert.True(p.HasValue);
                root.UpdateLayout();
                root.MouseMove(p.Value);
                root.MouseDown(p.Value, MouseButton.Left);
                root.MouseUp(p.Value, MouseButton.Left);
                Pump();
            }

            internal string[] OfferedCaps() => Submenu(1).Items.OfType<MenuItem>()
                .Where(row => row.IsEnabled && row.ToggleType == MenuItemToggleType.Radio)
                .Select(row => (string)row.Header).ToArray();

            internal MenuItem Submenu(int index) => Flyout.Items.OfType<MenuItem>().Where(i => i.HasSubMenu).ElementAt(index);
            internal static MenuItem Row(MenuItem group, int index) => (MenuItem)group.Items[index];
            internal static void Select(MenuItem group, int index)
            {
                Click(group);
                Assert.True(group.IsSubMenuOpen);
                Click(Row(group, index));
            }
            public void Dispose()
            {
                Panel.Hide();
                Pump();
                Window.Close();
                Pump();
                CultureInfo.CurrentUICulture = _culture;
            }
        }

        [Fact]
        public void Preview_matches_recorder_for_invalid_limit_small_area_and_ultrawide()
        {
            Assert.Equal((904, 598), RecordingSizeMenu.PredictWindowsOutput((906, 599), (9, 0)));
            Assert.Equal((640, 480), RecordingSizeMenu.PredictWindowsOutput((640, 480), (2560, 1440)));
            Assert.Equal((1920, 822), RecordingSizeMenu.PredictWindowsOutput((2520, 1080), (1920, 1080)));
        }

        [AvaloniaTheory]
        [InlineData("ru", "Область записи: 640 × 480", "Свободные", "Исходное")]
        [InlineData("en", "Capture area: 640 × 480", "Free", "Original")]
        public void Open_two_independent_native_menus_and_pick_ratio_without_altering_cap(string language, string area, string free, string original)
        {
            using var f = new Fixture(language);
            f.Open();
            Assert.Equal(area, ((MenuItem)f.Flyout.Items[0]).Header);
            var shape = f.Submenu(0);
            Assert.Contains(free, (string)shape.Header);
            Assert.Contains(original, (string)f.Submenu(1).Header);
            Assert.Equal(new[] { free, "16:9", "9:16", "4:3", "3:4", "1:1", "4:5", "5:4", "21:9" },
                shape.Items.OfType<MenuItem>().Select(row => (string)row.Header));
            Assert.True(Fixture.Row(shape, 0).IsChecked);
            Assert.Equal((0, 0), (f.ShapeWrites, f.CapWrites));
            Fixture.Select(shape, 4);
            Assert.Equal((3, 4), f.Shape);
            f.Open();
            Assert.True(Fixture.Row(f.Submenu(0), 4).IsChecked);
            f.AllowRatio = false;
            Fixture.Select(f.Submenu(0), 1);
            f.Open();
            Assert.True(Fixture.Row(f.Submenu(0), 4).IsChecked);
            Assert.Equal((2, 0), (f.ShapeWrites, f.CapWrites));
        }

        [AvaloniaFact]
        public void Portrait_caps_do_not_relabel_existing_custom_or_transpose_on_open()
        {
            using var f = new Fixture("ru");
            f.Portrait = true;
            f.Current = (0, 720);
            f.Panel.SetFrameSize(480, 640);
            f.Open();
            var limits = f.Submenu(1);
            Assert.Contains("Свой: ∞ × 720", (string)limits.Header);
            Assert.True(Fixture.Row(limits, 4).IsChecked);
            Assert.False(Fixture.Row(limits, 4).IsEnabled);
            Assert.Equal("1080p · До 1080 × 1920", Fixture.Row(limits, 2).Header);
            Assert.Equal((0, 720), f.Current);
            f.Current = (1920, 1080);
            f.Open();
            Assert.Contains("Свой: 1920 × 1080", (string)f.Submenu(1).Header);
            Assert.Equal(0, f.CapWrites);
            Fixture.Select(f.Submenu(1), 2);
            Assert.Equal((1080, 1920), f.Current);
            f.Open();
            Assert.True(Fixture.Row(f.Submenu(1), 2).IsChecked);
            Fixture.Select(f.Submenu(1), 0);
            Assert.Equal((0, 0), f.Current);
            Assert.Equal(2, f.CapWrites);
        }

        [AvaloniaFact]
        public void Monitor_changes_filter_both_physical_dimensions_not_the_small_capture_area()
        {
            using var f = new Fixture("en"); // area stays 640 × 480 throughout
            const string original = "Original";
            const string p720 = "720p · Up to 1280 × 720";
            const string p1080 = "1080p · Up to 1920 × 1080";
            const string p1440 = "1440p · Up to 2560 × 1440";
            var cases = new ((int W, int H)? Screen, string[] Labels)[]
            {
                ((1366, 768), new[] { original, p720 }),
                ((1920, 1080), new[] { original, p1080, p720 }),
                ((1080, 1920), new[] { original, p1080, p720 }),
                ((2560, 1080), new[] { original, p1080, p720 }),
                ((2560, 1440), new[] { original, p1440, p1080, p720 }),
                ((3840, 2160), new[] { original, p1440, p1080, p720 }),
                ((1024, 600), new[] { original }),
                (null, new[] { original }),
                ((0, 720), new[] { original }),
            };
            foreach (var (screen, labels) in cases)
            {
                f.Monitor = screen;
                var reads = f.MonitorReads;
                f.Open();
                Assert.Equal(labels, f.OfferedCaps());
                Assert.Equal(reads + 1, f.MonitorReads);
                Assert.Equal((0, 0), f.Current);
            }
            Assert.Contains("Monitor size unknown", f.Submenu(1).Items.OfType<MenuItem>().Select(row => (string)row.Header));
            Assert.Equal(0, f.CapWrites);
        }

        [AvaloniaFact]
        public void Moving_to_smaller_monitor_keeps_hidden_cap_and_old_opened_preset_is_not_applied()
        {
            using var f = new Fixture("ru");
            f.Open();
            var high = f.Submenu(1);
            Assert.False(Fixture.Row(high, 1).IsChecked);
            // Change the monitor with the flyout still alive; its old 1440p row is no longer
            // offered. Even a click selecting an unchecked stale row must not send a new cap.
            f.Monitor = (1920, 1080);
            var reads = f.MonitorReads;
            Fixture.Select(high, 1);
            Assert.Equal(reads + 1, f.MonitorReads); // click reached the real handler
            Assert.Equal(0, f.CapWrites);
            Assert.Equal((0, 0), f.Current);

            // A cap saved earlier on the bigger monitor is neither silently reset nor offered
            // as a selectable preset for the smaller monitor.
            f.Current = (2560, 1440);
            f.Open();
            Assert.Contains("Сохранено: 1440p", (string)f.Submenu(1).Header);
            Assert.Equal(new[] { "Исходное", "1080p · До 1920 × 1080", "720p · До 1280 × 720" }, f.OfferedCaps());
            Assert.Equal((2560, 1440), f.Current);

            f.Monitor = (1080, 1920);
            f.Portrait = true;
            f.Panel.SetFrameSize(480, 640);
            f.Open();
            Assert.Contains("Свой: 2560 × 1440", (string)f.Submenu(1).Header);
            Assert.Equal(new[] { "Исходное", "1080p · До 1080 × 1920", "720p · До 720 × 1280" }, f.OfferedCaps());
            Fixture.Select(f.Submenu(1), 1);
            Assert.Equal((1080, 1920), f.Current);
            Assert.Equal(1, f.CapWrites);

            f.Monitor = null;
            f.Open();
            Assert.Contains("Сохранено: 1080p", (string)f.Submenu(1).Header);
            Assert.Equal(new[] { "Исходное" }, f.OfferedCaps());
            Assert.Contains("Разрешение монитора не определено", f.Submenu(1).Items.OfType<MenuItem>().Select(row => (string)row.Header));
            Fixture.Select(f.Submenu(1), 0);
            Assert.Equal((0, 0), f.Current);
            Assert.Equal(2, f.CapWrites);
        }

        [AvaloniaFact]
        public void Start_closes_open_flyout_and_delayed_commands_never_mutate_recording()
        {
            using var f = new Fixture("ru");
            f.Open();
            var staleRatio = Fixture.Row(f.Submenu(0), 1);
            var staleCap = Fixture.Row(f.Submenu(1), 2);
            Assert.True(f.Panel.Hide());
            Assert.False(f.Panel.Button.IsVisible);
            Assert.False(f.Flyout.IsOpen);
            Assert.False(f.Panel.Hide());
            staleRatio.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            staleCap.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            f.Panel.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(f.Flyout.IsOpen);
            Assert.Equal((0, 0), (f.ShapeWrites, f.CapWrites));
        }
    }
}
