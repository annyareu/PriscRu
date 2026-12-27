using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Prisc.UI;
using Prisc.UI.Helpers;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class TextClipboardKeyTests
    {
        [AvaloniaFact]
        public async Task TextSelectionCopyAndCut_DoNotRunCanvasCommands()
        {
            var box = new TextBox { Text = "Пример текста", AcceptsReturn = true };
            var window = new Window { Width = 400, Height = 200, Content = box };
            var canvasCommands = 0;
            foreach (var key in new[] { Key.A, Key.C, Key.X }) {
                var command = new RelayCommand { Executed = _ => canvasCommands++ };
                window.KeyBindings.Add(new KeyBinding {
                    Gesture = new KeyGesture(key, KeyModifiers.Control),
                    Command = EditorWindow.GateEditorKeyCommand(command,
                        () => window.FocusManager?.GetFocusedElement() is TextBox),
                });
            }
            window.Show();
            try {
                box.Focus();
                Dispatcher.UIThread.RunJobs();
                window.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                window.KeyRelease(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
                Assert.Equal("Пример текста", box.SelectedText);
                window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
                window.KeyRelease(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("Пример текста", await window.Clipboard.TryGetTextAsync());
                window.KeyPress(Key.X, RawInputModifiers.Control, PhysicalKey.X, "x");
                window.KeyRelease(Key.X, RawInputModifiers.Control, PhysicalKey.X, "x");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.True(System.String.IsNullOrEmpty(box.Text));
                Assert.Equal(0, canvasCommands);
            } finally { window.Close(); }
        }

        [AvaloniaFact]
        public async Task ControlV_RoutesToTextField_NotCanvas_AndReturnsToCanvasAfterEditing()
        {
            var box = new TextBox { AcceptsReturn = true };
            var other = new Button { Content = "canvas" };
            var window = new Window {
                Width = 400, Height = 300,
                Content = new StackPanel { Children = { box, other } },
            };
            var canvasPastes = 0;
            var canvasCommand = new RelayCommand { Executed = _ => canvasPastes++ };
            window.KeyBindings.Add(new KeyBinding {
                Gesture = new KeyGesture(Key.V, KeyModifiers.Control),
                Command = EditorWindow.GateEditorKeyCommand(canvasCommand,
                    () => window.FocusManager?.GetFocusedElement() is TextBox),
            });
            window.Show();
            try {
                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.True(box.IsFocused);
                await window.Clipboard.SetTextAsync("Первая строка\nВторая строка");
                // Exercise the real key route and the native TextBox paste, not Paste() directly.
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("Первая строка\nВторая строка", box.Text);
                Assert.Equal(0, canvasPastes);
                other.Focus();
                Dispatcher.UIThread.RunJobs();
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Assert.Equal(1, canvasPastes);
            } finally { window.Close(); }
        }
    }
}
