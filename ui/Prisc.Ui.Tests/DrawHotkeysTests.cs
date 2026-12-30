using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc;
using Prisc.Interop.Testing;
using Prisc.UI.DrawOnScreen;
using Xunit;

namespace Prisc.Ui.Tests
{
    /// <summary>
    /// The draw-on-screen hotkey table (issue #110): every tile has a key, no two bindings collide, the
    /// shared tools keep the image editor's letters, and an auto-repeat never re-runs a toggle.
    /// </summary>
    [Collection(HeadlessApp.Collection)]
    public class DrawHotkeysTests
    {
        [Fact]
        public void Tools_take_the_image_editor_letters_and_S_and_X_for_select_and_eraser()
        {
            var expected = new Dictionary<ToolType, Key>
            {
                [ToolType.Pointer] = Key.S,
                [ToolType.Brush] = Key.B,
                [ToolType.Arrow] = Key.A,
                [ToolType.Line] = Key.L,
                [ToolType.Rectangle] = Key.R,
                [ToolType.Ellipse] = Key.E,
                [ToolType.Text] = Key.T,
                [ToolType.Count] = Key.C,
                [ToolType.Eraser] = Key.X,
            };

            foreach (var tool in DrawPalette.Tools)
                Assert.Equal(new SimpleKeyGesture(expected[tool]), DrawHotkeys.Tool(tool));
        }

        [Fact]
        public void No_two_bindings_share_a_gesture()
        {
            var gestures = DrawHotkeys.Bindings.Select(b => b.Gesture.ForApp()).ToList();
            Assert.Equal(gestures.Count, gestures.Distinct().Count());
        }

        [Fact]
        public void Every_tile_runs_its_command()
        {
            AssertRuns(DrawHotkeys.ClickThrough, "StopDrawing");
            AssertRuns(DrawHotkeys.Hide, "ToggleHide");
            AssertRuns(DrawHotkeys.ToggleKeys, "ToggleKeys");
            AssertRuns(DrawHotkeys.Undo, "Undo");
            AssertRuns(DrawHotkeys.ClearAll, "ClearAll");
            AssertRuns(DrawHotkeys.Close, "Close");
            AssertRuns(DrawHotkeys.DeleteSelection, "DeleteSelection");
            AssertRuns(DrawHotkeys.SelectAll, "SelectAll");
            AssertRuns(new SimpleKeyGesture(Key.Back), "DeleteSelection");

            foreach (var tool in DrawPalette.Tools)
                AssertRuns(DrawHotkeys.Tool(tool), tool == ToolType.Pointer ? "BeginTemporarySelection" : "PickTool " + tool);
            for (var i = 0; i < DrawPalette.Sizes.Count; i++)
                AssertRuns(DrawHotkeys.Size(i), "SelectSize " + i);
            for (var i = 0; i < DrawPalette.Colors.Count; i++)
                AssertRuns(DrawHotkeys.Color(i), "SelectColor " + i);
        }

        [Fact]
        public void Modifiers_must_match_exactly()
        {
            var controller = new RecordingController();
            var hotkeys = new DrawHotkeys(controller);

            // Ctrl+B is nobody's, and neither is Alt+1
            Assert.False(hotkeys.KeyDown(Key.B, AppControl));
            Assert.False(hotkeys.KeyDown(Key.D1, KeyModifiers.Alt));
            Assert.Empty(controller.Calls);
        }

        [Fact]
        public void BareCyrillicKeysAndReleaseAfterCtrlDoNotPoisonNextShortcut()
        {
            var c = new RecordingController();
            var keys = new DrawHotkeys(c);
            var bare = new KeyEventArgs { Key = Key.None, PhysicalKey = PhysicalKey.A, KeySymbol = "ф" };
            var ctrl = new KeyEventArgs { Key = Key.None, PhysicalKey = PhysicalKey.A, KeySymbol = "ф", KeyModifiers = AppControl };
            Assert.False(keys.KeyDown(DrawHotkeys.CommandKey(bare), KeyModifiers.None));
            keys.KeyUp(bare);
            Assert.True(keys.KeyDown(DrawHotkeys.CommandKey(ctrl), AppControl));
            keys.KeyUp(bare); // Ctrl released before A
            Assert.True(keys.KeyDown(DrawHotkeys.CommandKey(ctrl), AppControl));
            Assert.Equal(new[] { "SelectAll", "SelectAll" }, c.Calls);
        }

        [Fact]
        public void A_repeat_reruns_undo_but_not_a_toggle()
        {
            var controller = new RecordingController();
            var hotkeys = new DrawHotkeys(controller);

            Assert.True(hotkeys.KeyDown(Key.H, KeyModifiers.None));
            Assert.True(hotkeys.KeyDown(Key.H, KeyModifiers.None)); // swallowed, not run
            hotkeys.KeyUp(Key.H);
            Assert.True(hotkeys.KeyDown(Key.H, KeyModifiers.None));
            Assert.Equal(new[] { "ToggleHide", "ToggleHide" }, controller.Calls);

            controller.Calls.Clear();
            Assert.True(hotkeys.KeyDown(Key.Z, AppControl));
            Assert.True(hotkeys.KeyDown(Key.Z, AppControl));
            Assert.Equal(new[] { "Undo", "Undo" }, controller.Calls);
        }

        [Fact]
        public void Shared_toolbar_and_canvas_modifier_router_does_not_consume_or_rebind_Shift()
        {
            var c = new RecordingController();
            var transitions = new List<bool>();
            var keys = new DrawHotkeys(c, transitions.Add);
            Assert.False(keys.KeyDown(Key.RightShift, KeyModifiers.Shift));
            Assert.False(keys.KeyDown(Key.RightShift, KeyModifiers.Shift)); // repeat
            keys.KeyDown(Key.LeftShift, KeyModifiers.Shift);
            keys.KeyUp(Key.RightShift, KeyModifiers.Shift); // still holding the other Shift
            Assert.DoesNotContain(false, transitions);
            keys.KeyUp(Key.LeftShift, KeyModifiers.None);
            Assert.False(transitions.Last());
            Assert.Empty(c.Calls); // no mode switch or global key binding
            Assert.True(keys.KeyDown(Key.D1, KeyModifiers.Shift)); // existing Shift+1 colour shortcut
            Assert.Equal("SelectColor 0", Assert.Single(c.Calls));
        }

        [AvaloniaFact]
        public void Separate_toolbar_Shift_edges_freeze_and_reanchor_the_captured_overlay_ink_without_mouse_motion()
        {
            PriscRuAcceptanceLocalizationTests.IncludeApplicationResources(); // production tray tips and icon resources
            var old = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            // The real overlay resolves session-local tool settings, including deferred selection callbacks.
            var settings = SavedToolSettings.CreateDefault(ToolType.Brush);
            var canvas = new DrawingCanvas { IsOverlayMode = true, ToolSettingsResolver = _ => settings, Tool = ToolType.Brush };
            var window = new Window { Width = 400, Height = 300, Content = canvas };
            var c = new RecordingController();
            var toolbar = new DrawOnScreenToolbar(c, new DrawHotkeys(c, canvas.ReplayOverlayInkShift));
            var pointer = new Pointer(42, PointerType.Mouse, true);
            try
            {
                window.Show();
                toolbar.Show();
                var source = canvas.Children[0];
                Point Root(int x, int y) => canvas.TranslatePoint(new Point(x, y), window)!.Value;
                void Shift(bool down) => toolbar.RaiseEvent(new KeyEventArgs { Source = toolbar,
                    RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
                    Key = Key.LeftShift, KeyModifiers = down ? KeyModifiers.Shift : 0 });
                void Move(int x, int y, ulong time) => source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,
                    source, pointer, window, Root(x, y), time, new PointerPointProperties(RawInputModifiers.LeftMouseButton,
                    PointerUpdateKind.Other), KeyModifiers.Shift));
                source.RaiseEvent(new PointerPressedEventArgs(source, pointer, window, Root(20, 20), 100,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.Shift, 1));
                Move(139, 23, 116);
                Shift(false); Shift(true); // no pointer event between edges; second segment begins at first end
                Move(142, 113, 132);
                source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, window, Root(142, 113), 148,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                    KeyModifiers.Shift, MouseButton.Left));
                var stroke = Assert.IsType<GraphicBrush>(Assert.Single(canvas.GraphicsList));
                Assert.Equal(3, stroke.Samples.Length);
                Assert.Equal(new Point(119, 0), stroke.Samples[1].P);
                Assert.Equal(119, stroke.Samples[2].P.X, 6);
                Assert.Equal(90, stroke.Samples[2].P.Y, 6);
            }
            finally
            {
                toolbar.Close(); window.Close();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                SettingsRoot.Current = old;
            }
        }

        [Fact]
        public void Reset_forgets_held_keys()
        {
            var controller = new RecordingController();
            var hotkeys = new DrawHotkeys(controller);

            hotkeys.KeyDown(Key.H, KeyModifiers.None);
            hotkeys.Reset(); // the key-up went to another window
            hotkeys.KeyDown(Key.H, KeyModifiers.None);
            Assert.Equal(new[] { "ToggleHide", "ToggleHide" }, controller.Calls);
        }

        [Fact]
        public void Labels_read_as_the_keys_are_printed()
        {
            InteropTestGate.Require();
            var ctrl = OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";
            Assert.Equal("Esc", DrawHotkeys.Hint(DrawHotkeys.ClickThrough));
            Assert.Equal("B", DrawHotkeys.Hint(DrawHotkeys.Tool(ToolType.Brush)));
            Assert.Equal("1", DrawHotkeys.Label(DrawHotkeys.Size(0)));
            Assert.Equal("Shift+8", DrawHotkeys.Label(DrawHotkeys.Color(7)));
            Assert.Equal(ctrl + "+Z", DrawHotkeys.Label(DrawHotkeys.Undo));
            Assert.Equal(ctrl + "+Del", DrawHotkeys.Label(DrawHotkeys.ClearAll));
        }

        // Control, or ⌘ on macOS, where the table reads Control as Meta
        private static KeyModifiers AppControl => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

        [Fact]
        public void Escape_closes_a_frozen_session()
        {
            var controller = new RecordingController { State = DrawOnScreenState.Initial.Freeze() };
            new DrawHotkeys(controller).KeyDown(Key.Escape, KeyModifiers.None);
            Assert.Equal(new[] { "Close" }, controller.Calls);
        }

        [Fact]
        public void Held_physical_S_starts_once_and_release_or_focus_reset_ends_once()
        {
            var controller = new RecordingController();
            var hotkeys = new DrawHotkeys(controller);
            var key = DrawHotkeys.SelectionKey(Key.None, PhysicalKey.S);
            Assert.Equal(Key.S, key);
            Assert.True(hotkeys.KeyDown(key, KeyModifiers.None));
            Assert.True(hotkeys.KeyDown(key, KeyModifiers.None));
            hotkeys.KeyUp(key);
            hotkeys.KeyUp(key);
            hotkeys.KeyDown(key, KeyModifiers.None);
            hotkeys.Reset();
            hotkeys.Reset();
            Assert.Equal(new[] { "BeginTemporarySelection", "EndTemporarySelection", "BeginTemporarySelection", "EndTemporarySelection" }, controller.Calls);
        }

        [Fact]
        public void Escape_repeat_never_runs_second_layer_until_key_up()
        {
            var controller = new RecordingController { EscapeLayerPending = true };
            var hotkeys = new DrawHotkeys(controller);
            hotkeys.KeyDown(Key.Escape, KeyModifiers.None);
            hotkeys.KeyDown(Key.Escape, KeyModifiers.None);
            Assert.Equal(new[] { "EscapeLayer" }, controller.Calls);
            hotkeys.KeyUp(Key.Escape);
            hotkeys.KeyDown(Key.Escape, KeyModifiers.None);
            Assert.Equal(new[] { "EscapeLayer", "StopDrawing" }, controller.Calls);
        }

        private static void AssertRuns(SimpleKeyGesture gesture, string call)
        {
            var controller = new RecordingController();
            var app = gesture.ForApp();
            Assert.True(new DrawHotkeys(controller).KeyDown(app.Key, app.Modifiers), $"{gesture} is not bound");
            Assert.Equal(new[] { call }, controller.Calls);
        }

        private sealed class RecordingController : IDrawOnScreenController
        {
            public List<string> Calls { get; } = new();
            public DrawOnScreenState State { get; init; } = DrawOnScreenState.Initial;
            public bool IsFocused => true;
            public bool CanUndo => true;
            public bool CanClear => true;
            public bool CanDeleteSelection => true;
            public event EventHandler Changed { add { } remove { } }
            public void PickTool(ToolType tool) => Calls.Add("PickTool " + tool);
            public void ClickTool(ToolType tool) => Calls.Add("ClickTool " + tool);
            public void PickArrowStyle(Prisc.Drawing.Graphics.ArrowHeadStyle style) => Calls.Add("PickArrowStyle " + style);
            public void PickArrowHeadSize(double percent) => Calls.Add("PickArrowHeadSize " + percent);
            public void PickBrushStyle(Prisc.Config.BrushInkStyle style) => Calls.Add("PickBrushStyle " + style);
            public void BeginTemporarySelection() => Calls.Add("BeginTemporarySelection");
            public void EndTemporarySelection() => Calls.Add("EndTemporarySelection");
            public void ToggleSelectionLock() => Calls.Add("ToggleSelectionLock");
            public bool EscapeLayerPending { get; set; }
            public bool TryHandleEscapeLayer()
            {
                if (!EscapeLayerPending) return false;
                EscapeLayerPending = false;
                Calls.Add("EscapeLayer");
                return true;
            }
            public void ToggleClickThrough() => Calls.Add("ToggleClickThrough");
            public void StopDrawing() => Calls.Add("StopDrawing");
            public void ToggleHide() => Calls.Add("ToggleHide");
            public void ToggleKeys() => Calls.Add("ToggleKeys");
            public void SelectColor(int index) => Calls.Add("SelectColor " + index);
            public void OpenColorPicker() { }
            public void SelectSize(int index) => Calls.Add("SelectSize " + index);
            public void Undo() => Calls.Add("Undo");
            public void ClearAll() => Calls.Add("ClearAll");
            public void DeleteSelection() => Calls.Add("DeleteSelection");
            public void SelectAll() => Calls.Add("SelectAll");
            public void Close() => Calls.Add("Close");
        }
    }
}
