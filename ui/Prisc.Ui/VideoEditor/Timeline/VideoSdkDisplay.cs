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

        /// <summary>Localize SDK-generated track names at the inspector boundary. Imported
        /// filenames and arbitrary renamed tracks are presentation data, not UI labels; preserve
        /// them. Legacy projects have no generated-name flag, so recognize only the exact known
        /// names consistent with their content, never rewrite the model or source filename.</summary>
        public static string TrackName(Prisc.VideoSDK.Model.Track track, Prisc.VideoSDK.Model.Item item,
            Prisc.VideoSDK.Model.Project project)
        {
            var original = track?.Name ?? "";
            if (item?.Content == null || String.IsNullOrEmpty(original))
                return original;
            var name = original;
            var copies = 0;
            while (name.EndsWith(" copy", StringComparison.Ordinal))
            {
                name = name[..^5];
                copies++;
            }
            // A media import derives its track name from the file's basename, optionally with
            // a stream number. Do not mistake a real file named Audio or Screen for a default.
            if (item.Content is Prisc.VideoSDK.Model.MediaContent media)
            {
                var source = project?.Sources?.Find(s => s.Id == media.SourceId);
                var baseName = System.IO.Path.GetFileNameWithoutExtension(source?.Path);
                if (!String.IsNullOrEmpty(baseName) &&
                    (name == baseName || Regex.IsMatch(name, "^" + Regex.Escape(baseName) + @" [0-9]+$")))
                    return original;
            }

            var translated = (name, item.Content) switch
            {
                ("Cursor", Prisc.VideoSDK.Model.CursorContent) => Loc.T("VideoExtra_Cursor_2239943"),
                ("Keys", Prisc.VideoSDK.Model.KeyboardContent) => Loc.T("VideoExtra_Keys_e5651c6"),
                ("Background", Prisc.VideoSDK.Model.BackgroundContent) => Loc.T("Ui_Background_ea2b8a87"),
                ("Speed", Prisc.VideoSDK.Model.SpeedContent) => Loc.T("Ui_Speed_c372fee9"),
                ("Zoom", Prisc.VideoSDK.Model.ZoomContent) => Loc.T("VideoExtra_Zoom_9b3cbed"),
                ("Overlay", Prisc.VideoSDK.Model.TextContent or Prisc.VideoSDK.Model.ImageContent
                    or Prisc.VideoSDK.Model.ShapeContent or Prisc.VideoSDK.Model.ObscureContent) => UiCorrectionText.T("TrackOverlay"),
                ("Screen", Prisc.VideoSDK.Model.MediaContent) when track.Kind == Prisc.VideoSDK.Model.TrackKind.Video => UiCorrectionText.T("TrackScreen"),
                ("Webcam", Prisc.VideoSDK.Model.MediaContent) when track.Kind == Prisc.VideoSDK.Model.TrackKind.Video => Loc.T("Ui_Webcam_0edcc541"),
                ("Voice", Prisc.VideoSDK.Model.MediaContent { SpeedWarpExempt: true }) => UiCorrectionText.T("TrackVoice"),
                ("Audio", Prisc.VideoSDK.Model.MediaContent) when track.Kind == Prisc.VideoSDK.Model.TrackKind.Audio => Loc.T("VideoExtra_Audio_acdac20"),
                ("System Audio", Prisc.VideoSDK.Model.MediaContent) when track.Kind == Prisc.VideoSDK.Model.TrackKind.Audio => UiCorrectionText.T("TrackSystemAudio"),
                ("Microphone", Prisc.VideoSDK.Model.MediaContent) when track.Kind == Prisc.VideoSDK.Model.TrackKind.Audio => UiCorrectionText.T("TrackMic"),
                _ => null,
            };
            if (translated == null && item.Content is Prisc.VideoSDK.Model.MediaContent && track.Kind == Prisc.VideoSDK.Model.TrackKind.Audio)
            {
                var match = Regex.Match(name, @"^Audio ([0-9]+)$", RegexOptions.CultureInvariant);
                if (match.Success)
                    translated = UiCorrectionText.T("TrackAudioNumber", match.Groups[1].Value);
            }
            if (translated == null)
                return original;
            while (copies-- > 0)
                translated = UiCorrectionText.T("TrackCopy", translated);
            return translated;
        }

        /// <summary>Two app-authored display-only notes returned by the SDK's relink operation.
        /// The editor model and raw SDK diagnostics remain unchanged. No general translation of
        /// error text, filenames or other messages: only these exact generated templates.</summary>
        public static string RelinkNote(string text)
        {
            if (String.IsNullOrEmpty(text) || Loc.CurrentUICulture.TwoLetterISOLanguageName != "ru")
                return text;
            var rules = new[]
            {
                (Pattern: @"^The new file has no (Video|Audio) stream at index (-?[0-9]+); keeping the original description\.$", Key: "RelinkMissingStream"),
                (Pattern: @"^The new file has an extra (Video|Audio) stream at index (-?[0-9]+)\.$", Key: "RelinkExtraStream"),
            };
            foreach (var (pattern, key) in rules)
            {
                var match = Regex.Match(text, pattern, RegexOptions.CultureInvariant);
                if (match.Success)
                    return UiCorrectionText.T(key, UiCorrectionText.T(match.Groups[1].Value == "Video" ? "RelinkVideo" : "RelinkAudio"), match.Groups[2].Value);
            }
            return text;
        }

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
