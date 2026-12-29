using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.UI;
using Prisc.UI.Config;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RecordingResolutionGuardTests
    {
        [Fact]
        public void Actual_reported_906_by_599_region_and_9px_cap_predict_8_by_4_video()
        {
            Assert.Equal((8, 4), RecordingResolutionGuard.PredictWindowsOutput(906, 599, 9, 0));
            Assert.Equal(RecordingResolutionProblem.InvalidCap,
                RecordingResolutionGuard.Check(906, 599, 9, 0, windows: true));
            Assert.Equal((904, 598), RecordingResolutionGuard.PredictWindowsOutput(906, 599, 0, 0));
            Assert.Equal(RecordingResolutionProblem.None,
                RecordingResolutionGuard.Check(906, 599, 0, 0, windows: true));
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(9, 0)]
        [InlineData(63, 0)]
        [InlineData(64, 64)]
        [InlineData(720, 720)]
        [InlineData(1920, 1920)]
        [InlineData(16384, 16384)]
        [InlineData(16385, 0)]
        public void Only_invalid_caps_are_normalized(int input, int output)
            => Assert.Equal(output, RecordingResolutionGuard.NormalizeCap(input));

        [Fact]
        public void Actual_settings_writer_protects_the_recorder_even_before_normalizing_persisted_settings()
        {
            var settings = new SettingsRecording { MaxResolutionWidth = 9, MaxResolutionHeight = 720 };
            string path = Path.Combine(Path.GetTempPath(), $"prisc-guard-{Guid.NewGuid():N}.json");
            try
            {
                RecorderArguments.WriteSettingsFile(path, settings);
                using var json = JsonDocument.Parse(File.ReadAllText(path));
                Assert.Equal(0, json.RootElement.GetProperty("max_width").GetInt32());
                Assert.Equal(720, json.RootElement.GetProperty("max_height").GetInt32());
                Assert.Equal(9, settings.MaxResolutionWidth); // no mutation during typing or WAIT configure
                Assert.True(RecordingResolutionGuard.NormalizeSettings(settings));
                Assert.Equal(0, settings.MaxResolutionWidth);
                Assert.Equal(720, settings.MaxResolutionHeight);
                Assert.False(RecordingResolutionGuard.NormalizeSettings(settings));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(8, 4, 0, 0, (int)RecordingResolutionProblem.TinyOutput)]
        [InlineData(1920, 1080, 1920, 1080, (int)RecordingResolutionProblem.None)]
        [InlineData(1920, 1080, 320, 0, (int)RecordingResolutionProblem.None)]
        [InlineData(1920, 100, 64, 0, (int)RecordingResolutionProblem.TinyOutput)]
        public void Guard_checks_actual_windows_geometry_without_rewriting_selection(int w, int h, int maxW, int maxH, int expected)
            => Assert.Equal(expected, (int) RecordingResolutionGuard.Check(w, h, maxW, maxH, windows: true));

        [AvaloniaFact]
        public void Resolution_cap_wheel_has_visible_zero_then_blank_and_manual_clear_persists_unlimited()
        {
            // Load the actual Ursa theme so the template's TextBox, not just Value, is tested.
            Application.Current.Styles.Add(new Ursa.Themes.Semi.UrsaSemiTheme());
            var root = new SettingsRoot();
            root.Recording.MaxResolutionWidth = 1;
            root.Recording.MaxResolutionHeight = 1;
            var factory = new SettingsControlFactory(() => null, root.Recording);
            var method = typeof(SettingsControlFactory).GetMethod("GetRowForProperty", BindingFlags.NonPublic | BindingFlags.Instance);
            Control Row(string property) => (Control)method.Invoke(factory, new object[] { TypeDescriptor.GetProperties(root.Recording)[property] });
            var widthRow = Row(nameof(SettingsRecording.MaxResolutionWidth));
            var heightRow = Row(nameof(SettingsRecording.MaxResolutionHeight));
            var other = new TextBox();
            var panel = new StackPanel { Children = { widthRow, heightRow, other } };
            var window = new Window { Width = 600, Height = 400, Content = panel };
            string path = Path.Combine(Path.GetTempPath(), $"prisc-cap-blank-{Guid.NewGuid():N}.json");
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var pointer = new Avalonia.Input.Pointer(45, PointerType.Mouse, true);
                foreach (var (row, getCap, setCap) in new (Control, Func<int>, Action<int>)[]
                {
                    (widthRow, () => root.Recording.MaxResolutionWidth, v => root.Recording.MaxResolutionWidth = v),
                    (heightRow, () => root.Recording.MaxResolutionHeight, v => root.Recording.MaxResolutionHeight = v),
                })
                {
                    var spinner = Assert.Single(row.GetLogicalDescendants().OfType<ScrollableUrsaSpinner>());
                    Assert.True(spinner.AllowsBlankAtMinimum);
                    var edit = Assert.Single(spinner.GetVisualDescendants().OfType<TextBox>());
                    edit.Focus();
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(spinner.IsKeyboardFocusWithin);
                    void Wheel(int step)
                    {
                        var evt = new PointerWheelEventArgs(edit, pointer, window, new Point(2, 2), 0,
                            default, KeyModifiers.None, new Vector(0, step));
                        edit.RaiseEvent(evt);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(evt.Handled);
                    }
                    Assert.Equal("1", edit.Text);
                    Wheel(-1);
                    Assert.Equal("0", edit.Text);
                    Assert.Equal(0, getCap());
                    Wheel(-1);
                    Assert.True(String.IsNullOrEmpty(edit.Text));
                    Assert.Null(spinner.Value);
                    Assert.Equal(0, getCap());
                    Wheel(1);
                    Assert.Equal("1", edit.Text);
                    Assert.Equal(1, getCap());
                    setCap(720);
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal("720", edit.Text);
                    edit.SelectAll();
                    window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                    window.KeyRelease(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, "");
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(String.IsNullOrEmpty(edit.Text));
                    Assert.Equal(0, getCap());
                    other.Focus();
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(String.IsNullOrEmpty(edit.Text));
                    Assert.Equal(0, getCap());
                }
                SettingsService.Save(root, path);
                var restored = SettingsService.Load(path);
                Assert.Equal(0, restored.Recording.MaxResolutionWidth);
                Assert.Equal(0, restored.Recording.MaxResolutionHeight);
                Assert.False(new ScrollableUrsaSpinner().AllowsBlankAtMinimum);
            }
            finally { window.Close(); File.Delete(path); }
        }

        [AvaloniaFact]
        public void Real_recording_cap_rows_ignore_unfocused_wheel_and_normal_numeric_rows_retain_default()
        {
            var settings = new SettingsRecording();
            var factory = new SettingsControlFactory(() => null, settings);
            var factoryMethod = typeof(SettingsControlFactory).GetMethod("GetRowForProperty", BindingFlags.NonPublic | BindingFlags.Instance);
            Control Row(string property) => (Control)factoryMethod.Invoke(factory, new object[] { TypeDescriptor.GetProperties(settings)[property] });

            var widthRow = Row(nameof(SettingsRecording.MaxResolutionWidth));
            var heightRow = Row(nameof(SettingsRecording.MaxResolutionHeight));
            var width = Assert.Single(widthRow.GetLogicalDescendants().OfType<ScrollableUrsaSpinner>());
            var height = Assert.Single(heightRow.GetLogicalDescendants().OfType<ScrollableUrsaSpinner>());
            Assert.True(width.RequiresFocusForWheel);
            Assert.True(height.RequiresFocusForWheel);
            Assert.False(new ScrollableUrsaSpinner().RequiresFocusForWheel);

            var other = new TextBox();
            var panel = new StackPanel { Children = { other, widthRow, heightRow } };
            var window = new Window { Width = 500, Height = 400, Content = panel };
            window.Show();
            try
            {
                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.False(width.IsKeyboardFocusWithin);
                Assert.False(height.IsKeyboardFocusWithin);
                var pointer = new Avalonia.Input.Pointer(42, PointerType.Mouse, true);
                int passedThrough = 0;
                panel.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => ++passedThrough);
                foreach (var cap in new[] { width, height })
                {
                    var wheel = new PointerWheelEventArgs(cap, pointer, window, new Point(2, 2), 0,
                        default, KeyModifiers.None, new Vector(0, 9));
                    cap.RaiseEvent(wheel);
                    Assert.False(wheel.Handled);
                }
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, passedThrough);
                Assert.Equal(0, settings.MaxResolutionWidth);
                Assert.Equal(0, settings.MaxResolutionHeight);

                // When the user explicitly focuses the field, its normal wheel increment is
                // still available. Focusing one field must not unprotect the other.
                width.Focusable = true;
                width.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.True(width.IsKeyboardFocusWithin);
                Assert.False(height.IsKeyboardFocusWithin);
                var focused = new PointerWheelEventArgs(width, pointer, window, new Point(2, 2), 0,
                    default, KeyModifiers.None, new Vector(0, 1));
                width.RaiseEvent(focused);
                Dispatcher.UIThread.RunJobs();
                Assert.True(focused.Handled);
                Assert.Equal(1, settings.MaxResolutionWidth);
                Assert.Equal(0, settings.MaxResolutionHeight);
                Assert.Equal(2, passedThrough);
            }
            finally { window.Close(); }
        }
    }
}
