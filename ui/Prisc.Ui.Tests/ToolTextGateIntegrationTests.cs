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
        [AvaloniaTheory]
        [InlineData(ToolType.Text)]
        [InlineData(ToolType.StickyNote)]
        public async Task SelectedTextReplacementAndEditButtonsKeepTheActualDraft(ToolType tool)
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            var canvas = new DrawingCanvas { Tool = tool };
            var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var button = new Button { Content = "Paste", Focusable = false };
            panel.Children.Add(button);
            var clipped = new Border { ClipToBounds = true, Child = canvas };
            Grid.SetRow(clipped, 1);
            panel.Children.Add(clipped);
            var window = new Window { Width = 700, Height = 450, Content = panel };
            int canvasCommands = 0;
            window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
                EditorWindow.HandleClipboardKey(e, true,
                    e.Source is TextBox || canvas.IsTextEditing, false, false, false,
                    _ => canvasCommands++, _ => { }),
                Avalonia.Interactivity.RoutingStrategies.Tunnel);
            button.Command = new RelayCommand { Executed = _ =>
                EditorWindow.TryExecuteTextEditAction(canvas.Children.OfType<TextBox>().SingleOrDefault(), Key.V) };
            window.Show();
            try
            {
                var surface = canvas.Children[0];
                var point = canvas.TranslatePoint(new Point(120, 120), window) ?? new Point(120, 120);
                var pointer = new Pointer(43, PointerType.Mouse, true);
                surface.RaiseEvent(new PointerPressedEventArgs(surface, pointer, window, point, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None, 1));
                surface.RaiseEvent(new PointerReleasedEventArgs(surface, pointer, window, point, 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                    KeyModifiers.None, MouseButton.Left));
                Dispatcher.UIThread.RunJobs();
                var edit = Assert.Single(canvas.Children.OfType<TextBox>());
                var graphic = Assert.IsAssignableFrom<GraphicText>(Assert.Single(canvas.GraphicsList));
                Assert.True(edit.IsFocused);
                // Exercise typed text and the real caret-selection gestures, not a setter:
                // the user's text tool must keep that selection despite live graphic resizing.
                window.KeyTextInput("До старое после");
                Dispatcher.UIThread.RunJobs();
                void SelectWord(int length)
                {
                    window.KeyPress(Key.Home, RawInputModifiers.Control, PhysicalKey.Home, "");
                    window.KeyRelease(Key.Home, RawInputModifiers.Control, PhysicalKey.Home, "");
                    for (int i = 0; i < 3; i++)
                    {
                        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
                        window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, "");
                    }
                    for (int i = 0; i < length; i++)
                    {
                        window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, "");
                        window.KeyRelease(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, "");
                    }
                    Dispatcher.UIThread.RunJobs();
                }
                SelectWord(6);
                Assert.Equal("старое", edit.SelectedText);
                window.KeyTextInput("текст");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("До текст после", edit.Text);
                Assert.Equal("До текст после", graphic.Body);
                SelectWord(5);
                Assert.Equal("текст", edit.SelectedText);

                await window.Clipboard.SetTextAsync("новое");
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("До новое после", edit.Text);
                Assert.Equal("До новое после", graphic.Body);
                Assert.Equal("новое", await window.Clipboard.TryGetTextAsync());
                Assert.Equal(0, canvasCommands);
                Assert.True(canvas.IsTextEditing);

                // Re-select and click an edit-action button. The native TextBox method must
                // replace the same range without focus-loss committing the graphic first.
                SelectWord(5);
                Assert.Equal("новое", edit.SelectedText);
                await window.Clipboard.SetTextAsync("другое");
                var buttonPoint = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window).Value;
                // Releasing outside must not paste, lose focus or create a partial click.
                window.MouseMove(buttonPoint);
                Assert.True(button.Bounds.Width > 0 && button.Bounds.Height > 0, $"Bounds {button.Bounds}");
                var hit = window.InputHitTest(buttonPoint);
                Assert.True(hit is Avalonia.Visual v && Avalonia.VisualTree.VisualExtensions.GetSelfAndVisualAncestors(v).Contains(button), $"Hit {hit} point {buttonPoint}");
                window.MouseDown(buttonPoint, MouseButton.Left);
                Assert.True(edit.IsFocused, $"Lost focus on press, hit={hit}, current={window.FocusManager?.GetFocusedElement()}");
                window.MouseUp(new Point(window.Width - 5, window.Height - 5), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.True(edit.IsFocused);
                Assert.True(canvas.IsTextEditing);
                Assert.Equal("До новое после", edit.Text);
                window.MouseDown(buttonPoint, MouseButton.Left);
                window.MouseUp(buttonPoint, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.True(edit.IsFocused);
                Assert.True(canvas.IsTextEditing);
                Assert.Equal("До другое после", edit.Text);
                Assert.Equal("До другое после", graphic.Body);

                SelectWord(6);
                Assert.Equal("другое", edit.SelectedText);
                Assert.True(EditorWindow.TryExecuteTextEditAction(edit, Key.C));
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("другое", await window.Clipboard.TryGetTextAsync());
                Assert.True(EditorWindow.TryExecuteTextEditAction(edit, Key.X));
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("До  после", edit.Text);
                Assert.Equal("До  после", graphic.Body);
                Assert.Equal("другое", await window.Clipboard.TryGetTextAsync());
                Assert.Single(canvas.GraphicsList);
            }
            finally
            {
                window.Close();
                SettingsRoot.Current = previous;
            }
        }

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
