using Avalonia.Media;
using Prisc.UI.DrawOnScreen;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class DrawOnScreenCustomColorTests
    {
        private static readonly Color Chosen = Color.FromArgb(0xB0, 0x27, 0x91, 0xE2);

        [Fact]
        public void CustomColorIsRestoredWithoutChangingExistingPresetIndices()
        {
            var state = DrawOnScreenState.Restored(7, 2, customColor: Chosen);
            Assert.Equal(7, state.ColorIndex);
            Assert.Equal(2, state.SizeIndex);
            Assert.Equal(Chosen, state.ActiveColor);
            Assert.Equal(Chosen, state.CustomColor);
            Assert.True(state.ClickThrough);
        }

        [Fact]
        public void CustomPickerResumesDrawingAndLeavesExistingDrawingToolInHand()
        {
            var arrow = DrawOnScreenState.Initial.PickTool(ToolType.Arrow).SelectCustomColor(Chosen);
            Assert.Equal(ToolType.Arrow, arrow.Tool);
            Assert.True(arrow.IsDrawing);
            Assert.Equal(Chosen, arrow.ActiveColor);
            Assert.Equal(Chosen, arrow.SelectSize(3).ActiveColor);
            Assert.Equal(Chosen, arrow.PickTool(ToolType.Ellipse).ActiveColor);

            var started = DrawOnScreenState.Initial.SelectCustomColor(Chosen);
            Assert.Equal(ToolType.Brush, started.Tool);
            Assert.True(started.IsDrawing);
            Assert.Equal(Chosen, started.ActiveColor);
        }

        [Fact]
        public void PresetSwatchesKeepTheirOriginalColorsAndClearCustomSelection()
        {
            var custom = DrawOnScreenState.Initial.SelectCustomColor(Chosen);
            for (var index = 0; index < DrawPalette.Colors.Count; index++)
            {
                var preset = custom.SelectColor(index);
                Assert.Null(preset.CustomColor);
                Assert.Equal(DrawPalette.Colors[index], preset.ActiveColor);
                Assert.Equal(index, preset.ColorIndex);
            }
            Assert.Equal(8, DrawPalette.Colors.Count);
        }
    }
}
