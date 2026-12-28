using Prisc.Config;
using Prisc.UI;
using Xunit;

namespace Prisc.Ui.Tests
{
    public class RecordingFinishRulesTests
    {
        [Theory]
        [InlineData(RecordingFinishAction.VideoEditor)]
        [InlineData(RecordingFinishAction.RecentsPage)]
        [InlineData(RecordingFinishAction.OutputFolder)]
        [InlineData(RecordingFinishAction.None)]
        public void Explicit_folder_is_not_overridden_by_uncomposited_sources_or_preferences(RecordingFinishAction configured)
        {
            Assert.Equal(RecordingFinishAction.OutputFolder, RecordingFinishRules.Resolve(
                configured, RecordingFinishAction.OutputFolder, true, true));
        }

        [Theory]
        [InlineData(RecordingFinishAction.RecentsPage)]
        [InlineData(RecordingFinishAction.None)]
        public void Explicit_editor_overrides_configured_destination(RecordingFinishAction configured)
        {
            Assert.Equal(RecordingFinishAction.VideoEditor, RecordingFinishRules.Resolve(
                configured, RecordingFinishAction.VideoEditor, true, false));
        }

        [Fact]
        public void Instant_or_unavailable_editor_preserves_folder_and_falls_back_to_recents_for_editor()
        {
            Assert.Equal(RecordingFinishAction.OutputFolder, RecordingFinishRules.Resolve(
                RecordingFinishAction.VideoEditor, RecordingFinishAction.OutputFolder, false, false));
            Assert.Equal(RecordingFinishAction.RecentsPage, RecordingFinishRules.Resolve(
                RecordingFinishAction.None, RecordingFinishAction.VideoEditor, false, false));
        }

        [Theory]
        [InlineData(RecordingFinishAction.VideoEditor)]
        [InlineData(RecordingFinishAction.RecentsPage)]
        [InlineData(RecordingFinishAction.OutputFolder)]
        [InlineData(RecordingFinishAction.None)]
        public void Hotkey_retains_the_configured_action_without_uncomposited_sources(RecordingFinishAction configured)
        {
            Assert.Equal(configured, RecordingFinishRules.Resolve(configured, null, true, false));
        }

        [Fact]
        public void Hotkey_retains_the_existing_webcam_input_override_and_editor_fallback()
        {
            Assert.Equal(RecordingFinishAction.VideoEditor, RecordingFinishRules.Resolve(
                RecordingFinishAction.OutputFolder, null, true, true));
            Assert.Equal(RecordingFinishAction.RecentsPage, RecordingFinishRules.Resolve(
                RecordingFinishAction.VideoEditor, null, false, false));
        }

        [Fact]
        public void Explicit_finishes_keep_original_without_export_hotkey_can_still_auto_render()
        {
            Assert.False(RecordingFinishRules.ShouldAutoRender(true, RecordingFinishAction.OutputFolder, true));
            Assert.False(RecordingFinishRules.ShouldAutoRender(true, RecordingFinishAction.VideoEditor, true));
            Assert.True(RecordingFinishRules.ShouldAutoRender(true, null, true));
            Assert.False(RecordingFinishRules.ShouldAutoRender(true, null, false));
            Assert.False(RecordingFinishRules.ShouldAutoRender(false, null, true));
        }
    }
}
