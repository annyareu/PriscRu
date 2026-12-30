using Prisc.UI.DrawOnScreen;
using Xunit;

namespace Prisc.Ui.Tests
{
    /// <summary>
    /// The draw-on-screen mode rules: tool, click-through and hide interact in ways that are easy to
    /// break (hidden ink must never swallow clicks; picking a tool must always resume drawing).
    /// </summary>
    public class DrawOnScreenStateTests
    {
        private static readonly DrawOnScreenState Drawing = DrawOnScreenState.Initial.PickTool(ToolType.Brush);
        private static readonly DrawOnScreenState Through = Drawing with { ClickThrough = true };
        private static readonly DrawOnScreenState Hidden = Drawing with { ClickThrough = true, Hidden = true };

        [Fact]
        public void Initial_is_red_medium_brush_in_click_through()
        {
            Assert.Equal(new DrawOnScreenState(ToolType.Brush, true, false, 0, 1), DrawOnScreenState.Initial);
        }

        [Fact]
        public void Restored_is_initial_with_the_remembered_colour_and_size()
        {
            Assert.Equal(DrawOnScreenState.Initial, DrawOnScreenState.Restored(null, null));
            Assert.Equal(DrawOnScreenState.Initial with { ColorIndex = 4, SizeIndex = 3 }, DrawOnScreenState.Restored(4, 3));
        }

        [Fact]
        public void Restored_clamps_out_of_range_indices()
        {
            var s = DrawOnScreenState.Restored(99, -1);
            Assert.Equal(DrawPalette.Colors.Count - 1, s.ColorIndex);
            Assert.Equal(0, s.SizeIndex);
        }

        [Fact]
        public void PickTool_resumes_drawing_from_any_mode()
        {
            foreach (var from in new[] { Drawing, Through, Hidden })
            {
                var s = from.PickTool(ToolType.Rectangle);
                Assert.Equal(ToolType.Rectangle, s.Tool);
                Assert.False(s.ClickThrough);
                Assert.False(s.Hidden);
            }
        }

        [Fact]
        public void PickBrushStyleResumesDrawingAndKeepsModeAcrossToolChoices()
        {
            var style = Prisc.Config.BrushInkStyle.Artistic;
            var state = Hidden.PickBrushStyle(style);
            Assert.Equal(ToolType.Brush, state.Tool);
            Assert.False(state.Hidden);
            Assert.False(state.ClickThrough);
            Assert.Equal(style, state.PickTool(ToolType.Arrow).PickTool(ToolType.Brush).BrushStyle);
            Assert.Equal(Prisc.Config.BrushInkStyle.Solid, DrawOnScreenState.Initial.BrushStyle);
        }

        [Fact]
        public void PickArrowStyle_resumes_drawing_and_survives_other_tool_choices()
        {
            var style = Prisc.Drawing.Graphics.ArrowHeadStyle.DoubleEnded;
            var state = Hidden.PickArrowStyle(style);
            Assert.Equal(ToolType.Arrow, state.Tool);
            Assert.Equal(style, state.ArrowStyle);
            Assert.False(state.ClickThrough);
            Assert.False(state.Hidden);
            Assert.Equal(style, state.PickTool(ToolType.Rectangle).PickTool(ToolType.Arrow).ArrowStyle);
            Assert.Equal(Prisc.Drawing.Graphics.ArrowHeadStyle.Tapered, DrawOnScreenState.Initial.ArrowStyle);
        }

        [Fact]
        public void ArrowHeadSizePersistsDuringSessionAndClampsWithoutChangingStroke()
        {
            var state=Hidden.PickArrowStyle(Prisc.Drawing.Graphics.ArrowHeadStyle.StraightFilled).PickArrowHeadSize(175);
            Assert.Equal(175d,state.ArrowHeadSizePercent);Assert.Equal(DrawPalette.DefaultSizeIndex,state.SizeIndex);
            Assert.Equal(Prisc.Drawing.Graphics.ArrowHeadStyle.StraightFilled,state.ArrowStyle);
            Assert.Equal(175d,state.PickTool(ToolType.Rectangle).PickTool(ToolType.Arrow).ArrowHeadSizePercent);
            Assert.Equal(50d,state.PickArrowHeadSize(1).ArrowHeadSizePercent);
            Assert.Equal(200d,state.PickArrowHeadSize(500).ArrowHeadSizePercent);
            Assert.Equal(100d,DrawOnScreenState.Initial.ArrowHeadSizePercent);
        }

        [Fact]
        public void ClickingActiveToolReturnsSelectionWithoutChangingInkOrFrozenMode()
        {
            foreach (var from in new[] { Drawing, Drawing.Freeze(ToolType.Brush) })
            {
                var active = from.PickTool(ToolType.Arrow);
                var selection = active.ClickTool(ToolType.Arrow);
                Assert.Equal(ToolType.Pointer, selection.Tool);
                Assert.Equal(ToolType.Pointer, selection.EffectiveTool);
                Assert.False(selection.ClickThrough);
                Assert.False(selection.Hidden);
                Assert.Equal(active.Frozen, selection.Frozen);
                Assert.Equal(active.ActiveColor, selection.ActiveColor);
                Assert.Equal(active.SizeIndex, selection.SizeIndex);
                Assert.Equal(active.ArrowStyle, selection.ArrowStyle);
                Assert.Equal(selection, selection.ClickTool(ToolType.Pointer));
                Assert.Equal(active, selection.ClickTool(ToolType.Arrow));
                // Repeated hotkey and right-click arrow-style selection remain non-toggling.
                Assert.Equal(active, active.PickTool(ToolType.Arrow));
                Assert.Equal(ToolType.Arrow, active.PickArrowStyle(active.ArrowStyle).EffectiveTool);
            }
            // A remembered tool in click-through isn't lit and must resume drawing on click.
            Assert.Equal(Drawing, Through.ClickTool(ToolType.Brush));
            Assert.Equal(Drawing, Hidden.ClickTool(ToolType.Brush));
            // The hybrid lock and current drawing tool are both lit. A repeated tool click
            // still changes the active tool to Pointer, without releasing the lock.
            var locked = Drawing.ToggleSelectionLock();
            Assert.True(locked.IsToolLit(ToolType.Brush));
            Assert.True(locked.IsToolLit(ToolType.Pointer));
            Assert.Equal(locked with { Tool = ToolType.Pointer }, locked.ClickTool(ToolType.Brush));
        }

        [Fact]
        public void PickTool_keeps_colour_and_size()
        {
            var s = (Drawing with { ColorIndex = 4, SizeIndex = 3 }).PickTool(ToolType.Eraser);
            Assert.Equal(4, s.ColorIndex);
            Assert.Equal(3, s.SizeIndex);
        }

        [Fact]
        public void ToggleClickThrough_on_keeps_the_ink_visible()
        {
            var s = Drawing.ToggleClickThrough();
            Assert.True(s.ClickThrough);
            Assert.False(s.Hidden);
            Assert.Equal(Drawing.Tool, s.Tool);
        }

        [Fact]
        public void ToggleClickThrough_off_also_unhides()
        {
            Assert.Equal(Drawing, Through.ToggleClickThrough());
            Assert.Equal(Drawing, Hidden.ToggleClickThrough());
        }

        [Fact]
        public void StopDrawing_drops_to_click_through()
        {
            Assert.Equal(Through, Drawing.StopDrawing());
            Assert.Equal(Through, Through.StopDrawing());
            Assert.Equal(Hidden, Hidden.StopDrawing());
        }

        [Fact]
        public void Hiding_forces_click_through()
        {
            Assert.Equal(Hidden, Drawing.ToggleHide());
            Assert.Equal(Hidden, Through.ToggleHide());
        }

        [Fact]
        public void Unhiding_resumes_the_tool()
        {
            Assert.Equal(Drawing, Hidden.ToggleHide());
        }

        [Fact]
        public void AfterUndoOrClear_shows_the_ink_and_goes_click_through()
        {
            Assert.Equal(Through, Drawing.AfterUndoOrClear());
            Assert.Equal(Through, Through.AfterUndoOrClear());
            Assert.Equal(Through, Hidden.AfterUndoOrClear());
            Assert.Equal(ToolType.Arrow, Drawing.PickTool(ToolType.Arrow).AfterUndoOrClear().Tool);
        }

        [Theory]
        [InlineData(-5, 0)]
        [InlineData(0, 0)]
        [InlineData(5, 5)]
        [InlineData(7, 7)]
        [InlineData(8, 7)]
        [InlineData(100, 7)]
        public void SelectColor_clamps(int index, int expected)
        {
            var s = Drawing.SelectColor(index);
            Assert.Equal(expected, s.ColorIndex);
            Assert.Equal(Drawing with { ColorIndex = expected }, s);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(2, 2)]
        [InlineData(3, 3)]
        [InlineData(4, 3)]
        public void SelectSize_clamps(int index, int expected)
        {
            var s = Drawing.SelectSize(index);
            Assert.Equal(expected, s.SizeIndex);
            Assert.Equal(Drawing with { SizeIndex = expected }, s);
        }

        [Fact]
        public void Colour_or_size_takes_up_the_brush_from_click_through_hidden_select_or_eraser()
        {
            var eraser = Drawing.PickTool(ToolType.Eraser);
            var select = Drawing.PickTool(ToolType.Pointer);
            var throughArrow = Drawing.PickTool(ToolType.Arrow) with { ClickThrough = true };
            foreach (var from in new[] { Through, Hidden, eraser, select, throughArrow })
            {
                foreach (var s in new[] { from.SelectColor(3), from.SelectSize(2) })
                {
                    Assert.Equal(ToolType.Brush, s.Tool);
                    Assert.False(s.ClickThrough);
                    Assert.False(s.Hidden);
                }
            }
        }

        [Fact]
        public void Colour_or_size_keeps_a_drawing_tool_in_hand()
        {
            var text = Drawing.PickTool(ToolType.Text);
            Assert.Equal(text with { ColorIndex = 4 }, text.SelectColor(4));
            Assert.Equal(text with { SizeIndex = 3 }, text.SelectSize(3));
        }

        [Fact]
        public void Restored_carries_the_remembered_keys_button()
        {
            Assert.False(DrawOnScreenState.Restored(null, null).ShowKeys);
            Assert.True(DrawOnScreenState.Restored(null, null, showKeys: true).ShowKeys);
        }

        [Fact]
        public void Keys_toggle_alone_and_survive_every_other_transition()
        {
            foreach (var start in new[] { Drawing, Through, Hidden })
            {
                var on = start.ToggleKeys();
                Assert.Equal(start with { ShowKeys = true }, on);
                Assert.Equal(start, on.ToggleKeys());

                Assert.True(on.PickTool(ToolType.Arrow).ShowKeys);
                Assert.True(on.ToggleClickThrough().ShowKeys);
                Assert.True(on.ToggleHide().ShowKeys);
                Assert.True(on.AfterUndoOrClear().ShowKeys);
                Assert.True(on.SelectColor(2).ShowKeys);
            }
        }

        [Fact]
        public void IsToolLit_only_for_the_picked_tool_while_drawing()
        {
            Assert.True(Drawing.IsToolLit(ToolType.Brush));
            Assert.False(Drawing.IsToolLit(ToolType.Arrow));
            Assert.False(Through.IsToolLit(ToolType.Brush));
            Assert.False(Hidden.IsToolLit(ToolType.Brush));
            Assert.False((Drawing with { Hidden = true }).IsToolLit(ToolType.Brush));
        }

        [Fact]
        public void IsDrawing_only_while_the_canvases_take_the_mouse()
        {
            Assert.True(Drawing.IsDrawing);
            Assert.False(Through.IsDrawing);
            Assert.False(Hidden.IsDrawing);
            Assert.False(DrawOnScreenState.Initial.IsDrawing);
        }

        [Fact]
        public void Hotkeys_are_live_while_the_session_is_focused_or_a_tool_is_in_hand()
        {
            Assert.True(Drawing.AreHotkeysLive(focused: false));
            Assert.True(Through.AreHotkeysLive(focused: true));
            Assert.True(Hidden.AreHotkeysLive(focused: true));
            Assert.False(Through.AreHotkeysLive(focused: false));
            Assert.False(Hidden.AreHotkeysLive(focused: false));
        }

        [Fact]
        public void Freeze_opens_with_the_remembered_drawing_tool()
        {
            Assert.Equal(DrawPalette.DefaultTool, DrawOnScreenState.Initial.Freeze().Tool);
            Assert.Equal(ToolType.Arrow, DrawOnScreenState.Initial.Freeze(ToolType.Arrow).Tool);
            Assert.True(DrawOnScreenState.Initial.Freeze(ToolType.Arrow).IsToolLit(ToolType.Arrow));
            // nothing to select or erase yet, and a tool the toolbar does not offer cannot be lit
            Assert.Equal(DrawPalette.DefaultTool, DrawOnScreenState.Initial.Freeze(ToolType.Pointer).Tool);
            Assert.Equal(DrawPalette.DefaultTool, DrawOnScreenState.Initial.Freeze(ToolType.Eraser).Tool);
            Assert.Equal(DrawPalette.DefaultTool, DrawOnScreenState.Initial.Freeze(ToolType.Highlighter).Tool);
        }

        [Fact]
        public void Freeze_opens_drawing_with_the_keys_off()
        {
            var s = DrawOnScreenState.Restored(4, 3, showKeys: true).Freeze();
            Assert.True(s.Frozen);
            Assert.True(s.IsDrawing);
            Assert.False(s.ShowKeys);
            Assert.Equal(4, s.ColorIndex);
            Assert.Equal(3, s.SizeIndex);
        }

        [Fact]
        public void Frozen_never_leaves_drawing()
        {
            var frozen = DrawOnScreenState.Initial.Freeze();
            foreach (var s in new[]
            {
                frozen.StopDrawing(), frozen.ToggleClickThrough(), frozen.ToggleHide(), frozen.AfterUndoOrClear(),
                frozen.PickTool(ToolType.Eraser), frozen.SelectColor(2), frozen.SelectSize(0),
            })
            {
                Assert.True(s.Frozen);
                Assert.True(s.IsDrawing);
            }
        }

        [Fact]
        public void Frozen_hotkeys_are_live_only_with_the_keyboard()
        {
            var frozen = DrawOnScreenState.Initial.Freeze();
            Assert.True(frozen.AreHotkeysLive(focused: true));
            Assert.False(frozen.AreHotkeysLive(focused: false));
        }

        [Fact]
        public void Holding_S_temporarily_uses_pointer_and_releasing_restores_the_original_drawing_tool()
        {
            var arrow = Drawing.PickTool(ToolType.Arrow);
            var selection = arrow.BeginSelection();
            Assert.Equal(ToolType.Arrow, selection.Tool);
            Assert.Equal(ToolType.Pointer, selection.EffectiveTool);
            Assert.True(selection.IsToolLit(ToolType.Pointer));
            Assert.False(selection.IsToolLit(ToolType.Arrow));
            Assert.Equal(selection, selection.BeginSelection());
            Assert.Equal(arrow, selection.EndSelection());
            Assert.Equal(ToolType.Pointer, Through.BeginSelection().Tool); // legacy S from desktop
        }

        [Fact]
        public void Locked_selection_outlives_key_release_and_unlock_resumes_drawing()
        {
            var rect = Drawing.PickTool(ToolType.Rectangle);
            var lockedWhileHeld = rect.BeginSelection().ToggleSelectionLock();
            Assert.True(lockedWhileHeld.SelectionLocked);
            Assert.True(lockedWhileHeld.SelectionHeld);
            Assert.Equal(ToolType.Pointer, lockedWhileHeld.EffectiveTool);
            var locked = lockedWhileHeld.EndSelection();
            Assert.True(locked.HybridGeometry);
            Assert.Equal(ToolType.Rectangle, locked.EffectiveTool);
            Assert.True(locked.IsToolLit(ToolType.Pointer));
            Assert.True(locked.IsToolLit(ToolType.Rectangle));
            Assert.Equal(locked, locked.BeginSelection().EndSelection());
            Assert.Equal(rect, locked.ToggleSelectionLock());
            Assert.Equal(rect, locked.LeaveSelectionOverride());
            var line = locked.PickTool(ToolType.Line);
            Assert.True(line.SelectionLocked);
            Assert.Equal(ToolType.Line, line.EffectiveTool);
            Assert.False(locked.StopDrawing().SelectionLocked);
            Assert.Equal(ToolType.Pointer, locked.BeginSelection().ToggleSelectionLock().EffectiveTool);
        }

        [Fact]
        public void ControlGestureIsIndependentFromSAndLeavesTheHybridLockIntact()
        {
            var locked = Drawing.PickTool(ToolType.Arrow).ToggleSelectionLock();
            var selecting = locked.BeginControlSelection();
            Assert.True(selecting.ControlSelectionGesture);
            Assert.False(selecting.SelectionHeld);
            Assert.Equal(ToolType.Pointer, selecting.EffectiveTool);
            Assert.True(selecting.SelectionLocked);
            Assert.Equal(selecting, selecting.ToggleKeys().ToggleKeys()); // Ctrl+K is not a mode switch
            Assert.Equal(locked, selecting.EndControlSelection());
            var both = locked.BeginSelection().BeginControlSelection();
            Assert.True(both.SelectionHeld);
            Assert.Equal(ToolType.Pointer, both.EndSelection().EffectiveTool);
            Assert.Equal(ToolType.Pointer, both.EndControlSelection().EffectiveTool);
            Assert.Equal(locked, both.EndSelection().EndControlSelection());
            Assert.Equal(locked, both.EndControlSelection().EndSelection());
            Assert.False(both.StopDrawing().ControlSelectionGesture);
            Assert.False(both.LeaveSelectionOverride().ControlSelectionGesture);
            Assert.Equal(Drawing, Drawing.BeginControlSelection()); // unlocked modes unchanged
        }

        [Fact]
        public void Frozen_ignores_the_keys_toggle()
        {
            var frozen = DrawOnScreenState.Initial.Freeze();
            Assert.Same(frozen, frozen.ToggleKeys());
        }
    }
}
