//! Output track layout (RECORDER CORE R2).
//!
//! Single-track mode (the default, `ffmpeg_muxer`) is what prisc_recorder always
//! did: one video track, and every audio source mixed down into one audio
//! track.
//!
//! `--multi-track` (the hybrid `mp4_output`) instead gives every stream its
//! own track: video track 0 = screen, video track 1 = webcam, and one audio
//! track per configured device — microphones first, then speakers, in the
//! order they were given on each side. A screen + webcam + speaker + mic
//! recording is therefore a 4-track mp4.
//!
//! The mapping is pure so it can be unit-tested on every platform: libobs
//! routes a source to track `i` by giving the source the audio-mixer bitmask
//! `1 << i` and creating an audio encoder bound to mixer `i` (see
//! `recorder::Recorder`).

/// Maximum audio tracks a libobs output can carry (`MAX_AUDIO_MIXES` /
/// `MAX_OUTPUT_AUDIO_ENCODERS`, both 6 in libobs 32.2.2). Only relevant in
/// multi-track mode — single-track recordings mix any number of sources
/// (capped by `cli::MAX_AUDIO_SOURCES`) into their one track.
pub const MAX_AUDIO_TRACKS: usize = 6;

// A libobs bump that lowered either limit would otherwise go unnoticed:
// `audio_mixer_mask` folds out-of-range sources into the last track, so the
// devices past the new limit would silently share a track instead of failing
// validation. Both limits are checked — a mask needs a mixer AND an encoder
// slot.
const _: () = assert!(MAX_AUDIO_TRACKS <= prisc_obs::output::MAX_AUDIO_MIXES as usize);
const _: () = assert!(MAX_AUDIO_TRACKS <= prisc_obs::output::MAX_OUTPUT_AUDIO_ENCODERS as usize);
// The webcam occupies video track 1 (`webcam::create` / `Recorder::new`), so
// a screen + webcam recording needs two video encoder slots.
const _: () = assert!(prisc_obs::output::MAX_OUTPUT_VIDEO_ENCODERS >= 2);

/// What feeds an audio track: one speaker (output/system audio) device, one
/// microphone (input) device, or every configured device mixed together
/// (single-track mode; silence when no device is configured at all). The
/// protocol's own enum, so the `tracks` payload cannot drift from it.
pub use prisc_ipc::catalog::recorder::AudioKind;

/// One audio track of the recording, in output track order.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AudioTrack {
    pub kind: AudioKind,
    /// The device id feeding this track; `None` for a `Mixed` track.
    pub device: Option<String>,
    /// Human-readable track name. libobs hands the audio encoder's name to
    /// `mp4_output`, which writes it into the track's `udta` box — so this is
    /// what a player shows in its audio-track menu.
    pub name: String,
}

/// The canonical per-device track order, used by both the track/encoder plan
/// and the OBS mixer routing. Keep source-channel, meter and mute indices
/// independent: those use the per-side device lists instead of track indices.
/// Microphones come first so a player that defaults to its first audio stream
/// plays the recorded voice; speakers follow without being mixed into it.
pub(crate) fn audio_sources_in_track_order<'a, T>(
    speakers: &'a [T],
    mics: &'a [T],
) -> impl Iterator<Item = (AudioKind, usize, &'a T)> + 'a {
    mics.iter()
        .enumerate()
        .map(|(i, source)| (AudioKind::Microphone, i, source))
        .chain(
            speakers
                .iter()
                .enumerate()
                .map(|(i, source)| (AudioKind::Speaker, i, source)),
        )
}

/// Resolves the audio track layout for a configuration.
///
/// Always returns at least one track: a libobs A/V output cannot start
/// without an audio encoder on track 0, so a recording with no audio device
/// still carries one (silent) `Mixed` track — exactly what prisc_recorder
/// produced before multi-track existed.
///
/// Sources beyond [`MAX_AUDIO_TRACKS`] are not silently dropped here; callers
/// reject that configuration up front (`Cli::validate`), and
/// [`audio_mixer_mask`] folds any excess into the last track as a backstop.
pub fn plan_audio_tracks(
    speakers: &[String],
    mics: &[String],
    multi_track: bool,
) -> Vec<AudioTrack> {
    if !multi_track || (speakers.is_empty() && mics.is_empty()) {
        return vec![AudioTrack {
            kind: AudioKind::Mixed,
            device: None,
            name: "Audio".to_string(),
        }];
    }

    audio_sources_in_track_order(speakers, mics)
        .map(|(kind, index, device)| AudioTrack {
            kind,
            device: Some(device.clone()),
            name: match kind {
                AudioKind::Microphone => format!("Microphone {}", index + 1),
                AudioKind::Speaker => format!("Speaker {}", index + 1),
                AudioKind::Mixed => unreachable!("per-device order contains no mixed tracks"),
            },
        })
        .collect()
}

/// Audio-mixer bitmask for the audio source at `index` of the combined
/// microphones-then-speakers source list (see [`audio_sources_in_track_order`]).
///
/// Multi-track: source `i` feeds mixer `i` alone, which is the mixer its
/// track's encoder reads. Single-track: every source feeds mixer 0, the one
/// mixer that is encoded (libobs defaults sources to `0xFF` — all mixers —
/// which works out the same, but being explicit keeps the two modes
/// symmetrical and makes a mode switch a pure re-apply).
pub fn audio_mixer_mask(index: usize, multi_track: bool) -> u32 {
    if multi_track {
        1 << index.min(MAX_AUDIO_TRACKS - 1)
    } else {
        1
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ids(list: &[&str]) -> Vec<String> {
        list.iter().map(|s| s.to_string()).collect()
    }

    #[test]
    fn single_track_always_yields_one_mixed_track() {
        for (speakers, mics) in [
            (ids(&[]), ids(&[])),
            (ids(&["spk"]), ids(&[])),
            (ids(&["spk0", "spk1"]), ids(&["mic0", "mic1"])),
        ] {
            let tracks = plan_audio_tracks(&speakers, &mics, false);
            assert_eq!(tracks.len(), 1);
            assert_eq!(tracks[0].kind, AudioKind::Mixed);
            assert_eq!(tracks[0].device, None);
        }
    }

    #[test]
    fn multi_track_gives_every_device_its_own_track() {
        // The headline case: screen + webcam + speaker + mic = 4 streams, of
        // which these two are the audio ones.
        let tracks = plan_audio_tracks(&ids(&["spk"]), &ids(&["mic"]), true);
        assert_eq!(tracks.len(), 2);
        assert_eq!(tracks[0].kind, AudioKind::Microphone);
        assert_eq!(tracks[0].device.as_deref(), Some("mic"));
        assert_eq!(tracks[0].name, "Microphone 1");
        assert_eq!(tracks[1].kind, AudioKind::Speaker);
        assert_eq!(tracks[1].device.as_deref(), Some("spk"));
        assert_eq!(tracks[1].name, "Speaker 1");
    }

    #[test]
    fn multi_track_orders_mics_before_speakers() {
        let tracks = plan_audio_tracks(&ids(&["s0", "s1"]), &ids(&["m0", "m1", "m2"]), true);
        let devices: Vec<&str> = tracks
            .iter()
            .map(|t| t.device.as_deref().unwrap())
            .collect();
        assert_eq!(devices, ["m0", "m1", "m2", "s0", "s1"]);
        let names: Vec<&str> = tracks.iter().map(|t| t.name.as_str()).collect();
        assert_eq!(
            names,
            [
                "Microphone 1",
                "Microphone 2",
                "Microphone 3",
                "Speaker 1",
                "Speaker 2"
            ]
        );
        assert_eq!(tracks.len(), MAX_AUDIO_TRACKS - 1);
    }

    #[test]
    fn multi_track_one_device_is_one_unmixed_track_zero() {
        let speaker = plan_audio_tracks(&ids(&["s"]), &[], true);
        let microphone = plan_audio_tracks(&[], &ids(&["m"]), true);
        for (tracks, expected_kind, expected_device) in [
            (speaker, AudioKind::Speaker, "s"),
            (microphone, AudioKind::Microphone, "m"),
        ] {
            assert_eq!(tracks.len(), 1);
            assert_eq!(tracks[0].kind, expected_kind);
            assert_eq!(tracks[0].device.as_deref(), Some(expected_device));
        }
    }

    #[test]
    fn mixer_routing_matches_tracks_when_device_counts_change() {
        // Pre-start configure calls the same order/routing functions as
        // initial creation: adding/removing mics must reassign every existing
        // speaker, even if its own device-list index hasn't changed.
        for (speaker_ids, mic_ids, expected_routes) in [
            (vec!["s0"], vec![], vec![(AudioKind::Speaker, 0, "s0", 1)]),
            (
                vec!["s0"],
                vec!["m0"],
                vec![(AudioKind::Microphone, 0, "m0", 1), (AudioKind::Speaker, 0, "s0", 2)],
            ),
            (
                vec!["s0", "s1"],
                vec!["m0", "m1"],
                vec![
                    (AudioKind::Microphone, 0, "m0", 1),
                    (AudioKind::Microphone, 1, "m1", 2),
                    (AudioKind::Speaker, 0, "s0", 4),
                    (AudioKind::Speaker, 1, "s1", 8),
                ],
            ),
            (
                vec!["s0", "s1"],
                vec![],
                vec![(AudioKind::Speaker, 0, "s0", 1), (AudioKind::Speaker, 1, "s1", 2)],
            ),
            (vec![], vec!["m0"], vec![(AudioKind::Microphone, 0, "m0", 1)]),
        ] {
            let speaker_devices = ids(&speaker_ids);
            let mic_devices = ids(&mic_ids);
            let tracks = plan_audio_tracks(&speaker_devices, &mic_devices, true);
            let routes: Vec<_> = audio_sources_in_track_order(&speaker_devices, &mic_devices)
                .enumerate()
                .map(|(track_index, (kind, device_index, device))| {
                    (kind, device_index, device.as_str(), audio_mixer_mask(track_index, true))
                })
                .collect();
            assert_eq!(routes, expected_routes);
            assert_eq!(tracks.len(), routes.len());
            for (track, (kind, _, device, _)) in tracks.iter().zip(routes) {
                assert_eq!(track.kind, kind);
                assert_eq!(track.device.as_deref(), Some(device));
            }
        }
    }

    #[test]
    fn multi_track_without_devices_still_has_a_silent_track() {
        // A libobs A/V output refuses to start without an audio encoder.
        let tracks = plan_audio_tracks(&[], &[], true);
        assert_eq!(tracks.len(), 1);
        assert_eq!(tracks[0].kind, AudioKind::Mixed);
    }

    #[test]
    fn mixer_masks_are_one_hot_per_track_in_multi_track() {
        assert_eq!(audio_mixer_mask(0, true), 0b1);
        assert_eq!(audio_mixer_mask(1, true), 0b10);
        assert_eq!(audio_mixer_mask(5, true), 0b10_0000);
        // Beyond the libobs track limit: fold into the last track rather than
        // shifting out of the mask (which would silently drop the device).
        assert_eq!(audio_mixer_mask(6, true), 0b10_0000);
        assert_eq!(audio_mixer_mask(99, true), 0b10_0000);
    }

    #[test]
    fn mixer_masks_are_all_mixer_zero_in_single_track() {
        for i in 0..8 {
            assert_eq!(audio_mixer_mask(i, false), 0b1);
        }
    }

    #[test]
    fn kind_strings_are_the_protocol_values() {
        assert_eq!(AudioKind::Speaker.as_str(), "speaker");
        assert_eq!(AudioKind::Microphone.as_str(), "microphone");
        assert_eq!(AudioKind::Mixed.as_str(), "mixed");
    }
}
