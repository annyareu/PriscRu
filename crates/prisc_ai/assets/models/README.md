# Model weights

The ONNX models `prisc_ai` embeds via `include_bytes!` and runs with ONNX Runtime. Nothing
here is trained or converted by us: each file is its upstream's own release artifact, byte for
byte, and re-syncing a model means re-downloading it.

| File                        | Used by    | Upstream                                                                | License      |
| --------------------------- | ---------- | ----------------------------------------------------------------------- | ------------ |
| `rvm_mobilenetv3_fp32.onnx` | `matte`    | `PeterL1n/RobustVideoMatting` — release `v1.0.0`                        | GPL-3.0      |
| `dpdfnet2_48khz_hr.onnx`    | `denoise`  | `k2-fsa/sherpa-onnx` — release tag `speech-enhancement-models`          | Apache-2.0   |
| `pp-ocrv6_small_det.onnx`   | `ocr`      | `PaddlePaddle/PaddleOCR` PP-OCRv6 — via `GreatV/oar-ocr` release `v0.7.0` | Apache-2.0 |
| `pp-ocrv6_small_rec.onnx`   | `ocr`      | same                                                                    | Apache-2.0   |
| `pp-ocrv6_tiny_rec.onnx`    | `ocr`      | same                                                                    | Apache-2.0   |
| `ppocrv6_dict.txt`          | `ocr`      | same (character dictionary of the small/medium recognizers, 18708 lines) | Apache-2.0  |
| `ppocrv6_tiny_dict.txt`     | `ocr`      | same (character dictionary of the tiny recognizer, 6904 lines)          | Apache-2.0   |
| `cyrillic_ppocrv5_mobile_rec.onnx` | `ocr` | `PaddlePaddle/cyrillic_PP-OCRv5_mobile_rec_onnx` — official ONNX export | Apache-2.0 |
| `cyrillic_ppocrv5_dict.txt` | `ocr` | character_dict in the same model's `inference.yml`, in original order | Apache-2.0 |

RobustVideoMatting is the MobileNetV3 fp32 tier (15.0 MB) rather than resnet50 (~102 MB): webcam
mattes at the ≤540p analysis resolution look indistinguishable between the two, and the weights
ride along in every install.

DPDFNet ("DPDFNet: Boosting DeepFilterNet2 via Dual-Path RNN", Rika/Sapir/Gus 2025) is authored
by Ceva; the sherpa-onnx release mirrors the ONNX exports from the official
`huggingface.co/Ceva-IP/DPDFNet` repository (`onnx/`), whose model card states Apache-2.0. The
`dpdfnet2_48khz_hr` variant (10.6 MB) is the only 48 kHz one; the deeper `dpdfnet4`/`dpdfnet8`
exist only at 16 kHz, and Prisc records at 48 kHz end to end. The model carries its own
normalizer warm-start vectors in its ONNX `metadata_props` (`erb_norm_init`/`spec_norm_init`),
which `src/denoise.rs` parses at runtime.

PP-OCRv6 is PaddleOCR's own ONNX inference export (the `PP-OCRv6_*_onnx_infer.tar` bundles
PaddlePaddle publishes, Apache-2.0); the flat `.onnx`/dictionary files here are the ones
`GreatV/oar-ocr` mirrors in its `v0.7.0` GitHub release and ModelScope registry, SHA-256
verified against that project's registry on the way in:

| File                      | SHA-256                                                            | Size        |
| ------------------------- | ------------------------------------------------------------------ | ----------- |
| `pp-ocrv6_small_det.onnx` | `d73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e` | 9,880,512   |
| `pp-ocrv6_small_rec.onnx` | `5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634` | 21,159,378  |
| `pp-ocrv6_tiny_rec.onnx`  | `9ef676d6ed3c88256a2d92c640c44f25b0c40947e111b14b8be8f594091563e6` | 4,462,639   |
| `ppocrv6_dict.txt`        | `b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d` | 74,947      |
| `ppocrv6_tiny_dict.txt`   | `c5cbe34ef40c29c4df07ed012bf96569cb69a2d2a01a07027e9f13cb832bd9cd` | 27,156      |

The `small` det/rec pair is the default; `tiny` rec (same detector, a 6904-glyph subset charset,
roughly 4× faster) is the fallback `src/ocr.rs` switches to on text-dense selections. The
`medium` tier (~130 MB) is far beyond the size budget. These exports are fp32 (~35.5 MB
together); the MNN models they replace were about half the size, so converting the weights to
fp16 is a possible future size cut if the executable's ~85 MB becomes a problem — it has not
been measured for accuracy or CPU speed.

## Russian + English text recognition in PriscRu

The existing two PP-OCRv6 recognition dictionaries do not include Cyrillic.
The Russian interface therefore selects the official `cyrillic_PP-OCRv5_mobile_rec`
recognizer, with a dictionary covering both the full Russian and English alphabets.
It reuses the existing PP-OCRv6 detector and the same ONNX Runtime; no extra runtime,
network inference or OS language pack is necessary. The English interface keeps the
original PP-OCRv6 small/tiny choices and their original script coverage.
The Cyrillic recognizer remains selected on text-dense Russian-interface captures
because falling back to the original tiny recognizer would lose Cyrillic again.

PaddlePaddle's [official ONNX repository](https://huggingface.co/PaddlePaddle/cyrillic_PP-OCRv5_mobile_rec_onnx/tree/2cef88145434beb8afa9dd82d77d799eb1ad7b29)
is pinned to `2cef88145434beb8afa9dd82d77d799eb1ad7b29` (2026-05-26,
Apache-2.0). `inference.onnx` is included unchanged under the descriptive name
`cyrillic_ppocrv5_mobile_rec.onnx`; `cyrillic_ppocrv5_dict.txt` is extracted from
`PostProcess.character_dict` in `inference.yml`, one UTF-8 entry per line in
original order with LF separators and a trailing LF, no BOM. Do not insert or
reorder entries: the CTC model's 852 classes are blank + 850 glyphs + space.

| File | SHA-256 | Bytes |
| --- | --- | ---: |
| `cyrillic_ppocrv5_mobile_rec.onnx` | `5371ee1ddaa7983cc62d0818d99e982b6804638c85e4f960d59a574094e172e5` | 8,048,799 |
| original `inference.yml` | `5c76cc91fa98410178a09f498db10050d0ec1634a660053d3005ab7be581f501` | 6,991 |
| `cyrillic_ppocrv5_dict.txt` | `db40aa52ceb112055be80c694afdf655d5d2c4f7873704524cc16a447ca913ba` | 2,781 |

Total additional embedded data: 8,051,580 bytes; the actual published ZIP size
must be measured after building. The mandatory test
`russian_interface_recognizes_real_bilingual_screenshot` runs the production
OCR pipeline on a generated dark-interface bilingual screenshot.

## What was changed on the way in

The model weights are verbatim upstream release assets; the Cyrillic dictionary is extracted verbatim in class order from its pinned official YAML as described above.

## Re-syncing a model

Download the same file from the upstream release above and replace it here. The inference
contracts in `src/matte.rs` (input/output tensor names and shapes, recurrent state seeding),
`src/denoise.rs` (481-bin spectra, 56436-float state, metadata norm-init keys) and `src/ocr.rs`
(input `x`, output `fetch_name_0`, 48 px recognition height, `dictionary + 2` output classes)
are pinned to these exact exports; a re-export with different shapes or metadata fails the
in-crate parity, roundtrip and charset tests, so run `cargo test -p prisc_ai` (with
`PRISC_AI_REF_DIR` if parity reference data is available, and `PRISC_OCR_BENCH_IMAGE` /
`PRISC_OCR_TEST_IMAGE` for the OCR probes) after swapping a file. A swapped OCR model also
needs the recognition cost-model constants in `src/ocr.rs` re-measured.

ONNX Runtime itself (MIT) is statically linked into the executable by the `ort` crate, which
downloads pyke's prebuilt, attested runtime binaries per target at build time (see
`crates/prisc_ai/Cargo.toml` for the per-target execution-provider feature sets).
