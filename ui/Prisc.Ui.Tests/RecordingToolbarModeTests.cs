using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Prisc.Config;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    [Collection(HeadlessApp.Collection)]
    public class RecordingToolbarModeTests
    {
        [AvaloniaFact]
        public void Studio_and_instant_both_keep_the_settings_tile_while_only_studio_shows_camera()
        {
            // Exercise the visibility assignments the real strip uses, including switching
            // back and forth while it is already open (not just the initial default state).
            var camera = new Button();
            var options = new Button { IsVisible = false };
            Assert.True(RecordingFloatingButtons.ApplyModeVisibility(RecordingMode.Studio, camera, options));
            Assert.True(camera.IsVisible);
            Assert.True(options.IsVisible);
            Assert.False(RecordingFloatingButtons.ApplyModeVisibility(RecordingMode.Studio, camera, options));
            Assert.True(RecordingFloatingButtons.ApplyModeVisibility(RecordingMode.Instant, camera, options));
            Assert.False(camera.IsVisible);
            Assert.True(options.IsVisible);
            Assert.True(RecordingFloatingButtons.ApplyModeVisibility(RecordingMode.Studio, camera, options));
            Assert.True(camera.IsVisible);
            Assert.True(options.IsVisible);
        }
    }
}
