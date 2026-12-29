using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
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
            var hasForeground = true;
            window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
                EditorWindow.HandleClipboardKey(e, hasForeground,
                    e.Source is TextBox || window.FocusManager?.GetFocusedElement() is TextBox,
                    false, false, false, key => { if (key == Key.V) canvasPastes++; }, _ => { }),
                RoutingStrategies.Tunnel);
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

                // Even if a queued key event reaches this window with a stale Avalonia focus,
                // the OS-foreground gate must not perform an editor clipboard command.
                hasForeground = false;
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Assert.Equal(1, canvasPastes);
            } finally { window.Close(); }
        }
        [AvaloniaFact]
        public void RegionCopyCut_UsesRegionButtons_NotWholeCanvas_AndHandlesCyrillicKeys()
        {
            var canvas = new Button { Content = "canvas" };
            var window = new Window { Width = 400, Height = 200, Content = canvas };
            var canvasKeys = new List<Key>();
            var regionActions = new List<bool>();
            var pressed = new HashSet<Key>();
            var regionTool = true;
            var regionReady = true;
            var hasForeground = true;
            window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
                EditorWindow.HandleClipboardKey(e, hasForeground, false, regionTool,
                    regionReady, !pressed.Add(e.Key), canvasKeys.Add, regionActions.Add),
                RoutingStrategies.Tunnel);
            window.AddHandler(InputElement.KeyUpEvent, (_, e) => pressed.Remove(e.Key),
                RoutingStrategies.Tunnel);
            window.Show();
            try {
                canvas.Focus();
                Dispatcher.UIThread.RunJobs();
                void Press(Key key, PhysicalKey physical, string symbol, RawInputModifiers modifiers = RawInputModifiers.Control) {
                    window.KeyPress(key, modifiers, physical, symbol);
                    window.KeyRelease(key, modifiers, physical, symbol);
                }

                Press(Key.C, PhysicalKey.C, "c");
                Press(Key.X, PhysicalKey.X, "x");
                Assert.Equal(new[] { false, true }, regionActions);
                Assert.Empty(canvasKeys);
                // No region yet: Ctrl+X must not reach the canvas or delete any artwork.
                regionReady = false;
                Press(Key.X, PhysicalKey.X, "x");
                Assert.Equal(2, regionActions.Count);
                Assert.Empty(canvasKeys);
                regionReady = true;

                // Unsupported logical key with a Cyrillic symbol can still use the physical
                // English shortcut. A repeat cannot cut the new fragment.
                window.KeyPress(Key.Oem1, RawInputModifiers.Control, PhysicalKey.X, "ч");
                window.KeyPress(Key.Oem1, RawInputModifiers.Control, PhysicalKey.X, "ч");
                window.KeyRelease(Key.Oem1, RawInputModifiers.Control, PhysicalKey.X, "ч");
                Assert.Equal(new[] { false, true, true }, regionActions);
                Press(Key.Oem1, PhysicalKey.V, "м");
                Assert.Equal(new[] { Key.V }, canvasKeys);

                regionTool = false;
                Press(Key.X, PhysicalKey.X, "x");
                Press(Key.C, PhysicalKey.C, "c");
                Assert.Equal(new[] { Key.V, Key.X, Key.C }, canvasKeys);
                // A Latin layout's different logical key, extra modifiers, and stale foreground
                // must not be interpreted as physical C/V/X shortcuts.
                Press(Key.B, PhysicalKey.X, "b");
                Press(Key.X, PhysicalKey.X, "x", RawInputModifiers.Control | RawInputModifiers.Shift);
                hasForeground = false;
                Press(Key.X, PhysicalKey.X, "x");
                Assert.Equal(3, canvasKeys.Count);
                Assert.Equal(3, regionActions.Count);
            } finally { window.Close(); }
        }

        [Fact]
        public void CutNeverDeletesEmptyChangedOrInactiveSelection()
        {
            var first = new GraphicFilledRectangle(Colors.Red, new Rect(0, 0, 20, 20));
            var other = new GraphicFilledRectangle(Colors.Blue, new Rect(10, 10, 20, 20));
            GraphicBase[] targets = [first];
            byte[] snapshot = GraphicsSerializer.SerializeToUtf8Bytes(targets);
            Assert.True(EditorWindow.CutSelectionStillMatches(targets, snapshot, [first], true));
            Assert.False(EditorWindow.CutSelectionStillMatches([], [], [], true));
            Assert.False(EditorWindow.CutSelectionStillMatches(targets, snapshot, [], true));
            Assert.False(EditorWindow.CutSelectionStillMatches(targets, snapshot, [other], true));
            Assert.False(EditorWindow.CutSelectionStillMatches(targets, snapshot, [first, other], true));
            Assert.False(EditorWindow.CutSelectionStillMatches(targets, snapshot, [first], false));
            first.ObjectColor = Colors.Green;
            Assert.False(EditorWindow.CutSelectionStillMatches(targets, snapshot, [first], true));
        }

        [Fact]
        public void EmptyMalformedAndMissingClipboardGraphics_DoNotMaskBitmapFallback()
        {
            Assert.Null(EditorWindow.ReadClipboardGraphics(null));
            Assert.Null(EditorWindow.ReadClipboardGraphics(Encoding.UTF8.GetBytes("[]")));
            Assert.Null(EditorWindow.ReadClipboardGraphics(Encoding.UTF8.GetBytes("null")));
            Assert.Null(EditorWindow.ReadClipboardGraphics(Encoding.UTF8.GetBytes("[null]")));
            Assert.Null(EditorWindow.ReadClipboardGraphics(Encoding.UTF8.GetBytes("invalid")));
            Assert.Null(EditorWindow.ReadClipboardGraphics(Encoding.UTF8.GetBytes("[{\"$type\":\"RemovedGraphic\"}]")));
            var graphic = new GraphicFilledRectangle(Colors.Red, new Rect(0, 0, 20, 20));
            Assert.IsType<GraphicFilledRectangle>(Assert.Single(
                EditorWindow.ReadClipboardGraphics(GraphicsSerializer.SerializeToUtf8Bytes([graphic]))));
            var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".png");
            var image = new GraphicImage(missing, new Size(10, 10));
            Assert.Null(EditorWindow.ReadClipboardGraphics(GraphicsSerializer.SerializeToUtf8Bytes([image])));
        }
    }
}
