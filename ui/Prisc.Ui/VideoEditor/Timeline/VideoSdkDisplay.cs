using System;
using System.Text.RegularExpressions;
using Prisc.Localization;

namespace Prisc.UI.VideoEditor.Timeline
{
    // SDK statuses are English data emitted by the edit model. Translate the known display
    // messages here, leaving the SDK model, history, CLI protocol and unknown diagnostics intact.
    internal static class VideoSdkDisplay
    {
        private const string CursorNote = "The pasted cursor shows only over a clip of its recording.";

        public static string Status(string text)
        {
            if (String.IsNullOrEmpty(text))
                return text;
            if (text.EndsWith(" " + CursorNote, StringComparison.Ordinal))
                return Status(text[..^(CursorNote.Length + 1)]) + " " + Status(CursorNote);
            var fixedText = text switch
            {
                "Couldn't cut one group: a clip edge is too close to the playhead." => Loc.T("VideoExtra_Couldn_t_cut_one_group_a_clip_edge_is_too_close_to_t_de5af82"),
                "Can't paste: a Speed effect is already there." => Loc.T("VideoExtra_Can_t_paste_a_Speed_effect_is_already_there_6ec5f45"),
                "Pasted on a new track: the original track is occupied here." => Loc.T("VideoExtra_Pasted_on_a_new_track_the_original_track_is_occupied_23593a2"),
                "Pasted on a new track." => Loc.T("VideoExtra_Pasted_on_a_new_track_01a9788"),
                "The pasted cursor shows only over a clip of its recording." => Loc.T("VideoExtra_The_pasted_cursor_shows_only_over_a_clip_of_its_reco_126be83"),
                "Grouped 1 track." => Loc.T("VideoExtra_Grouped_1_track_fba4c19"),
                "Ungrouped 1 track." => Loc.T("VideoExtra_Ungrouped_1_track_f6dd40b"),
                _ => null,
            };
            if (fixedText != null)
                return fixedText;
            foreach (var (pattern, key) in new (string, string)[]
            {
                ("^Pasted on (\\d+) new tracks: the original tracks are occupied here\\.$", "VideoExtra_Pasted_on_0_new_tracks_the_original_tracks_are_occup_aeb8759"),
                ("^Pasted on (\\d+) new tracks\\.$", "VideoExtra_Pasted_on_0_new_tracks_e5e18f0"),
                ("^Grouped (\\d+) tracks\\.$", "VideoExtra_Grouped_0_tracks_1179291"),
                ("^Ungrouped (\\d+) tracks\\.$", "VideoExtra_Ungrouped_0_tracks_36ba808"),
            })
            {
                var match = Regex.Match(text, pattern, RegexOptions.CultureInvariant);
                if (match.Success)
                    return Loc.T(key, match.Groups[1].Value);
            }
            return text;
        }
    }
}
