using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.UI;
using Prisc.UI.Helpers;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class ToolTextGateIntegrationTests
    {
        [AvaloniaFact]
        public async Task EditorPasteGateLetsRealCanvasTextEditorPasteAndRestoresCanvasCommand()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            var canvas = new DrawingCanvas { Tool = ToolType.Text };
            var window = new Window { Width = 700, Height = 450, Content = canvas };
            int canvasPastes = 0;
            var canvasCommand = new RelayCommand { Executed = _ => canvasPastes++ };
            // Same production gate and condition as EditorWindow.AddKeyBinding, but the
            // focused editor is now created by the actual canvas tool, not a surrogate TextBox.
            window.KeyBindings.Add(new KeyBinding {
                Gesture = new KeyGesture(Key.V, KeyModifiers.Control),
                Command = EditorWindow.GateEditorKeyCommand(canvasCommand,
                    () => window.FocusManager?.GetFocusedElement() is TextBox || canvas.IsTextEditing),
            });
            window.Show();
            try
            {
                var surface = canvas.Children[0];
                var point = canvas.TranslatePoint(new Point(120, 120), window) ?? new Point(120, 120);
                var pointer = new Pointer(42, PointerType.Mouse, true);
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, point, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None, 1));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, point, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                    KeyModifiers.None, MouseButton.Left));
                Dispatcher.UIThread.RunJobs();

                var edit = Assert.Single(canvas.Children.OfType<TextBox>());
                var graphic = Assert.IsType<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.True(edit.IsFocused);
                Assert.True(canvas.IsTextEditing);
                const string text = "Первая строка\nВторая строка";
                await window.Clipboard.SetTextAsync(text);
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal(text, edit.Text);
                Assert.Equal(text, graphic.Body);
                Assert.Equal(0, canvasPastes);
                Assert.Single(canvas.GraphicsList);

                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
                Dispatcher.UIThread.RunJobs();
                Assert.False(canvas.IsTextEditing);
                Assert.Empty(canvas.Children.OfType<TextBox>());
                Assert.Equal(text, graphic.Body);

                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Assert.Equal(1, canvasPastes);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }
    }
}
