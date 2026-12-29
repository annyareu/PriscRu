using Prisc.Config;

namespace Prisc.UI
{
    /// <summary>Finish decisions after the original is saved. An explicit toolbar selection
    /// takes precedence over the existing preferences; the hotkey retains legacy behavior.</summary>
    internal static class RecordingFinishRules
    {
        // There must always be a non-destructive finish action while recording.
        internal static (bool Folder, bool Editor, bool Stop) VisibleButtons(bool recording, bool showFolder, bool showEditor)
            => (recording && showFolder, recording && showEditor, recording && !showFolder && !showEditor);

        internal static RecordingFinishAction Resolve(RecordingFinishAction configured,
            RecordingFinishAction? requested, bool canEdit, bool hasUncompositedSources)
        {
            var action = requested ?? configured;
            if (!requested.HasValue && canEdit && hasUncompositedSources)
                action = RecordingFinishAction.VideoEditor;

            // Instant recordings and unavailable editors still retain the original. The Recents
            // page provides a reachable recording when the requested editor cannot open it.
            if (action == RecordingFinishAction.VideoEditor && !canEdit)
                action = RecordingFinishAction.RecentsPage;

            return action;
        }

        internal static bool ShouldAutoRender(bool configured, RecordingFinishAction? requested, bool canEdit)
            => configured && !requested.HasValue && canEdit;
    }
}
