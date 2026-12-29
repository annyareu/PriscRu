using Avalonia.Headless.XUnit;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.UI;
using System.Globalization;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class DrawingToolChoiceTests
    {
        [Fact]
        public void RepeatButtonClickReturnsPointerButBareToolKeyDoesNotToggle()
        {
            foreach (var tool in ToolbarConfig.DefaultOrder)
            {
                Assert.Equal(tool, EditorWindow.ResolveToolChoice(ToolType.Pointer, tool, true));
                Assert.Equal(ToolType.Pointer, EditorWindow.ResolveToolChoice(tool, tool, true));
                Assert.Equal(tool, EditorWindow.ResolveToolChoice(tool, tool, false));
            }
            Assert.Equal(ToolType.ImageRegion,
                EditorWindow.ResolveToolChoice(ToolType.Arrow, ToolType.ImageRegion, true));
        }

        [AvaloniaFact]
        public void IdleEscapeForEveryToolReturnsElementSelection_NotRegion()
        {
            var previous = SettingsRoot.Current;
            SettingsRoot.Current = new SettingsRoot();
            try
            {
                foreach (var tool in ToolbarConfig.DefaultOrder)
                {
                    var canvas = new DrawingCanvas { KeepDrawingToolSelected = true, Tool = tool };
                    canvas.CancelCurrentOperation();
                    Assert.Equal(ToolType.Pointer, canvas.Tool);
                    Assert.False(canvas.ImageRegionReady);
                    // The button binding compares enum names, never toolbar row indices.
                    var converter = new ToolTypeConverter();
                    Assert.True(Assert.IsType<bool>(converter.Convert(canvas.Tool, typeof(bool),
                        nameof(ToolType.Pointer), CultureInfo.InvariantCulture)));
                    Assert.False(Assert.IsType<bool>(converter.Convert(canvas.Tool, typeof(bool),
                        nameof(ToolType.ImageRegion), CultureInfo.InvariantCulture)));
                }
            }
            finally { SettingsRoot.Current = previous; }
        }
    }
}
