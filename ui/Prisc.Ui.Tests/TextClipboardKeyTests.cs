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
                // A stale local event must not fall through to a previously focused TextBox.
                // Use a mixed Cyrillic/emoji/combining-character clipboard and actual caret.
                const string external = "Внешний 🌍 текст e\u0301 — № 6";
                box.SelectAll();
                await window.Clipboard.SetTextAsync(external);
                hasForeground = false;
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
                window.KeyRelease(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
                window.KeyPress(Key.X, RawInputModifiers.Control, PhysicalKey.X, "x");
                window.KeyRelease(Key.X, RawInputModifiers.Control, PhysicalKey.X, "x");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("Первая строка\nВторая строка", box.Text);
                Assert.Equal(external, await window.Clipboard.TryGetTextAsync());
                Assert.Equal(0, canvasPastes);

                // When the same field really regains focus, native TextBox paste must
                // still replace exactly the selection and preserve every Unicode code point.
                hasForeground = true;
                window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                window.KeyRelease(Key.V, RawInputModifiers.Control, PhysicalKey.V, "v");
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal(external, box.Text);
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
        public async Task OutOfFocusTextButtonCannotPasteIntoAnotherField()
        {
            var draft = new TextBox { Text = "Черновик" };
            var other = new TextBox { Text = "Другая строка" };
            var owner = new Window { Width = 400, Height = 200,
                Content = new StackPanel { Children = { draft, other } } };
            owner.Show();
            try {
                draft.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.True(draft.IsFocused);
                draft.SelectAll();
                other.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.False(draft.IsFocused);
                const string clipboard = "Привет 🌎";
                await owner.Clipboard.SetTextAsync(clipboard);
                Assert.False(EditorWindow.TryExecuteTextEditAction(draft, Key.V));
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal("Черновик", draft.Text);
                Assert.Equal("Другая строка", other.Text);
                Assert.Equal(clipboard, await owner.Clipboard.TryGetTextAsync());
                other.SelectAll();
                Assert.True(EditorWindow.TryExecuteTextEditAction(other, Key.V));
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
                Assert.Equal(clipboard, other.Text);
            } finally { owner.Close(); }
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

        [AvaloniaFact]
        public void StandardEditorKeysAreLocalLayoutAwareAndDoNotStealTextEditing()
        {
            var box = new TextBox { Text = "abc" };
            var canvas = new Button { Content = "canvas" };
            var window = new Window { Width = 400, Height = 200, Content = new StackPanel { Children = { box, canvas } } };
            var actions = new List<EditorWindow.StandardEditorAction>();
            var foreground = true;
            var pressed = new HashSet<Key>();
            window.AddHandler(InputElement.KeyDownEvent, (_, e) => EditorWindow.HandleStandardEditorKey(e,
                foreground, window.FocusManager?.GetFocusedElement() is TextBox, !pressed.Add(e.Key), actions.Add),
                RoutingStrategies.Tunnel);
            window.AddHandler(InputElement.KeyUpEvent, (_, e) => pressed.Remove(e.Key), RoutingStrategies.Tunnel);
            window.Show();
            try {
                void Press(Key key, PhysicalKey physical, string symbol, RawInputModifiers mods = RawInputModifiers.Control)
                {
                    window.KeyPress(key, mods, physical, symbol);
                    window.KeyRelease(key, mods, physical, symbol);
                }
                canvas.Focus();
                Dispatcher.UIThread.RunJobs();
                Press(Key.A, PhysicalKey.A, "a");
                Press(Key.Oem1, PhysicalKey.Z, "я");
                Press(Key.Oem1, PhysicalKey.Y, "н");
                Press(Key.Oem1, PhysicalKey.Z, "Я", RawInputModifiers.Control | RawInputModifiers.Shift);
                Press(Key.Oem1, PhysicalKey.S, "ы");
                Press(Key.Oem1, PhysicalKey.S, "Ы", RawInputModifiers.Control | RawInputModifiers.Shift);
                Press(Key.Oem1, PhysicalKey.U, "г");
                // Wrong Latin logical position, bare letter, Ctrl+Alt, Ctrl+Shift+Y: none
                // is silently remapped or used for an unrelated operation.
                Press(Key.B, PhysicalKey.S, "b");
                Press(Key.S, PhysicalKey.S, "s", RawInputModifiers.None);
                Press(Key.S, PhysicalKey.S, "s", RawInputModifiers.Control | RawInputModifiers.Alt);
                Press(Key.Y, PhysicalKey.Y, "Y", RawInputModifiers.Control | RawInputModifiers.Shift);
                Assert.Equal(new[] {
                    EditorWindow.StandardEditorAction.SelectAll, EditorWindow.StandardEditorAction.Undo,
                    EditorWindow.StandardEditorAction.Redo, EditorWindow.StandardEditorAction.Redo,
                    EditorWindow.StandardEditorAction.Save, EditorWindow.StandardEditorAction.SaveAs,
                    EditorWindow.StandardEditorAction.Upload,
                }, actions);
                box.Focus();
                Dispatcher.UIThread.RunJobs();
                Press(Key.A, PhysicalKey.A, "a");
                Assert.Equal("abc", box.SelectedText);
                Press(Key.Z, PhysicalKey.Z, "z");
                Press(Key.Y, PhysicalKey.Y, "y");
                Assert.Equal(7, actions.Count);
                // Explicit Save/Save As remain document commands while typing.
                Press(Key.S, PhysicalKey.S, "s");
                Press(Key.S, PhysicalKey.S, "S", RawInputModifiers.Control | RawInputModifiers.Shift);
                Assert.Equal(EditorWindow.StandardEditorAction.Save, actions[7]);
                Assert.Equal(EditorWindow.StandardEditorAction.SaveAs, actions[8]);
                canvas.Focus();
                foreground = false;
                Press(Key.S, PhysicalKey.S, "s");
                Assert.Equal(9, actions.Count);
            } finally { window.Close(); }
        }

        [AvaloniaFact]
        public void ObjectCutButtonDoesNotDuplicateTheDedicatedRasterRegionAction()
        {
            var previous = Prisc.Config.SettingsRoot.Current;
            Prisc.Config.SettingsRoot.Current = new Prisc.Config.SettingsRoot();
            var canvas = new DrawingCanvas { Tool = ToolType.Pointer };
            var window = new Window { Width = 400, Height = 300, Content = canvas };
            window.Show();
            try {
                var g = new GraphicFilledRectangle(Colors.Red, new Rect(10, 10, 50, 50));
                canvas.GraphicsList.Add(g);
                g.IsSelected = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(EditorWindow.CanCutSelectedGraphics(canvas));
                canvas.Tool = ToolType.ImageRegion;
                // Even if a layer-panel selection is retained while entering region mode,
                // the separate region controls own Cut, not the permanent toolbar action.
                canvas.SetPanelSelection(g, false);
                Dispatcher.UIThread.RunJobs();
                Assert.True(canvas.SelectedCount > 0);
                Assert.False(EditorWindow.CanCutSelectedGraphics(canvas));
                canvas.Tool = ToolType.Pointer;
                canvas.SetPanelSelection(g, false);
                Dispatcher.UIThread.RunJobs();
                Assert.True(EditorWindow.CanCutSelectedGraphics(canvas));
            } finally {
                window.Close();
                Prisc.Config.SettingsRoot.Current = previous;
            }
        }

        [Fact]
        public void ClipboardPresetStagesNewFileAndKeepsCurrentCopyUntilPublication()
        {
            var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try {
                var previous = Path.Combine(folder, "Картинка.webp");
                File.WriteAllBytes(previous, [1, 2, 3]);
                var skipped = EditorWindow.WriteClipboardFile(folder, "Картинка.webp", [4, 5]);
                Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(previous));
                Assert.Equal(new byte[] { 4, 5 }, File.ReadAllBytes(skipped));
                Assert.Equal("Картинка.webp", Path.GetFileName(skipped));
                EditorWindow.DiscardClipboardFile(skipped);
                Assert.False(File.Exists(skipped));
                Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(previous));
                var published = EditorWindow.WriteClipboardFile(folder, "Картинка.webp", [6, 7]);
                EditorWindow.PruneClipboardFiles(folder, published);
                Assert.False(File.Exists(previous));
                Assert.Equal(new byte[] { 6, 7 }, File.ReadAllBytes(published));
                var next = EditorWindow.WriteClipboardFile(folder, "Картинка.webp", [8, 9]);
                Assert.True(File.Exists(published)); // no pre-publication deletion
                EditorWindow.PruneClipboardFiles(folder, next);
                Assert.False(File.Exists(published));
                Assert.Equal(new byte[] { 8, 9 }, File.ReadAllBytes(next));
            } finally { Directory.Delete(folder, recursive: true); }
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
