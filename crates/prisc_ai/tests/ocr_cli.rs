//! The shipped helper's actual stdin / response-file protocol. The test uses
//! the same PNG fixture and command/environment as the capture overlay, not
//! just an internal CTC function. No external OCR or network is involved.
use std::io::Write;
use std::process::{Command, Stdio};
use std::time::{Duration, Instant};

use prisc_shared::geometry::{RectExt, ScreenRect};
use prisc_shared::ocr::{OcrOutcome, OcrResponse, RequestHeader};

fn run_ocr(language: &str) -> OcrOutcome {
    let png = include_bytes!("fixtures/ocr-ru-en-dark.png");
    let img = image::load_from_memory(png).expect("fixture PNG").to_rgba8();
    let (width, height) = img.dimensions();
    let mut bgra = img.into_raw();
    for px in bgra.as_chunks_mut::<4>().0.iter_mut() {
        px.swap(0, 2);
    }
    let header = RequestHeader {
        width,
        height,
        origin: ScreenRect::from_xy_size(0, 0, width as i32, height as i32),
    };
    assert_eq!(header.payload_len(), bgra.len());
    let out = std::env::temp_dir().join(format!("prisc_ocr_bilingual_{}_{language}.json", std::process::id()));
    // Remove only this test process's own stale response; never inspect a
    // previous run if the executable does not generate a new result.
    let _ = std::fs::remove_file(&out);
    let mut child = Command::new(env!("CARGO_BIN_EXE_prisc_ai"))
        .env(prisc_ipc::env::UI_LANGUAGE, language)
        .arg("ocr")
        .arg("--out")
        .arg(&out)
        .stdin(Stdio::piped())
        .stdout(Stdio::null())
        .stderr(Stdio::inherit())
        .spawn()
        .expect("launch actual OCR executable");
    let mut stdin = child.stdin.take().expect("child input pipe");
    let result = (|| -> std::io::Result<()> {
        let metadata = serde_json::to_string(&header).expect("serialize header");
        writeln!(stdin, "{metadata}")?;
        stdin.write_all(&bgra)
    })();
    drop(stdin);
    if let Err(err) = result {
        let _ = child.kill();
        let _ = child.wait();
        panic!("could not deliver screenshot to actual OCR executable: {err}");
    }
    let deadline = Instant::now() + Duration::from_secs(30);
    let status = loop {
        if let Some(status) = child.try_wait().expect("poll OCR executable") {
            break status;
        }
        if Instant::now() >= deadline {
            let _ = child.kill();
            let _ = child.wait();
            panic!("OCR executable exceeded the capture overlay's 30-second timeout");
        }
        std::thread::sleep(Duration::from_millis(10));
    };
    assert!(status.success(), "OCR executable exited with {status}");
    let bytes = std::fs::read(&out).expect("actual OCR response file was created");
    std::fs::remove_file(&out).expect("clean up fixture response");
    let response: OcrResponse = serde_json::from_slice(&bytes).expect("actual OCR JSON response");
    response.expect("actual OCR recognition")
}

// Character error rate ignores whitespace to allow ordinary OCR line break
// and spacing variation, but counts mixed-script confusables as real errors.
fn character_error_count(expected: &str, actual: &str) -> (usize, usize) {
    let target: Vec<_> = actual.chars().filter(|c| !c.is_whitespace()).collect();
    let mut previous: Vec<usize> = (0..=target.len()).collect();
    let mut expected_len = 0;
    for from in expected.chars().filter(|c| !c.is_whitespace()) {
        expected_len += 1;
        let mut next = vec![expected_len];
        for (i, &to) in target.iter().enumerate() {
            next.push((next[i] + 1).min(previous[i + 1] + 1)
                .min(previous[i] + usize::from(from != to)));
        }
        previous = next;
    }
    (previous[target.len()], expected_len)
}

#[test]
fn actual_ocr_executable_recognizes_bilingual_screenshot_and_preserves_english() {
    let ru = run_ocr("ru");
    for expected in ["поиск по картинке", "Съешь ещё этих мягких французских булок", "Google Lens", "Ctrl+V", "The quick brown fox jumps over the lazy dog.", "Windows 10"] {
        assert!(ru.full_text.contains(expected), "missing {expected:?} in {:?}", ru.full_text);
    }
    let (errors, length) = character_error_count(include_str!("fixtures/ocr-ru-en-dark.txt"), &ru.full_text);
    // Measured Linux full-pipeline result was 8/512 (1.56%). Allow up to 10%
    // for CPU/runtime variation, while still failing the original 76.76%.
    assert!(errors * 10 <= length, "OCR character errors {errors}/{length}: {:?}", ru.full_text);
    // The existing non-Russian path is still usable: verify its known
    // English content rather than asserting it magically learned Cyrillic.
    let en = run_ocr("en");
    assert!(en.full_text.contains("The quick brown fox jumps over the lazy dog."), "English recognition regressed: {:?}", en.full_text);
}
