#!/usr/bin/env python3
"""Fail-closed integration check on the Windows runner's own synthetic display/audio.

Uses the assembled portable recorder, ordinary start/stop stdio protocol, both
recording modes, and the actual editor/external render job. It never uses the
owner's desktop or data. No placeholder fixture may substitute for a failed
capture. All generated recordings/logs stay in the CI results directory.
"""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import queue
import struct
import subprocess
import sys
import threading
import time
import wave

from verify_av import verify


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def write_signal(path):
    # A basic synthetic test tone (not music). It must reach the speaker loopback.
    sample_rate = 48000
    samples = [int(10000 * math.sin(2 * math.pi * 440 * n / sample_rate))
               for n in range(sample_rate * 2)]
    with wave.open(str(path), 'wb') as out:
        out.setparams((1, 2, sample_rate, len(samples), 'NONE', 'not compressed'))
        out.writeframes(struct.pack(f'<{len(samples)}h', *samples))


def terminate(process):
    if process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=10)


def wait_ready(process, ready_path):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f'Synthetic source exited: {process.returncode}')
        if ready_path.exists():
            try:
                region = json.loads(ready_path.read_text(encoding='ascii'))
                return ','.join(str(region[k]) for k in ('x', 'y', 'width', 'height'))
            except (OSError, KeyError, ValueError):
                pass
        time.sleep(0.1)
    raise RuntimeError('No interactive Windows fixture screen; recording acceptance not verified')


def record(exe, region, workdir, studio, mode):
    workdir.mkdir()
    output = workdir / 'video.mp4'
    settings = workdir / 'obs-settings.json'
    settings.write_text(json.dumps({
        'fps': 15, 'crf': 24, 'hw_accel': False, 'low_cpu': False,
        'cursor': False, 'tracker': False,
        'speakers': [] if mode == 'video-only' else ['default'], 'microphones': [],
    }), encoding='utf-8')
    args = [str(exe), '--region', region, '--output', str(output), '--settings', str(settings),
            '--pause', '--capture-method', 'auto']
    input_path = workdir / 'input-capture.jsonl'
    window_path = workdir / 'window-capture.jsonl'
    if studio:
        args += ['--multi-track', '--input-capture', str(input_path), '--window-capture', str(window_path)]
    events = queue.Queue()
    with (workdir / 'recorder.stderr.log').open('wb') as err, (workdir / 'recorder.events.jsonl').open('w', encoding='utf-8') as log:
        process = subprocess.Popen(args, cwd=exe.parent, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                   stderr=err, text=True, encoding='utf-8', errors='replace', bufsize=1)

        def read_events():
            try:
                for line in process.stdout:
                    log.write(line)
                    log.flush()
                    try:
                        events.put(json.loads(line))
                    except ValueError:
                        events.put({'type': '__non_json', 'line': line})
            finally:
                events.put({'type': '__eof'})

        reader = threading.Thread(target=read_events, daemon=True)
        reader.start()
        def expect(kind, seconds):
            deadline = time.monotonic() + seconds
            while time.monotonic() < deadline:
                try:
                    event = events.get(timeout=max(0.01, deadline-time.monotonic()))
                except queue.Empty:
                    break
                if event.get('type') == kind:
                    return event
                if event.get('type') in ('__eof', '__non_json') or (event.get('type') == 'error' and event.get('fatal', True)):
                    raise RuntimeError(f'Failed waiting for {kind}: {event}')
                if event.get('type') == 'done' and kind != 'done':
                    raise RuntimeError(f'Recorder finished before {kind}: {event}')
            raise RuntimeError(f'Timed out waiting for {kind}')

        def send(kind):
            process.stdin.write(json.dumps({'type': kind}) + '\n')
            process.stdin.flush()

        try:
            expect('hello', 15)
            expect('initialized', 60)
            send('start')
            started = expect('started_recording', 20)
            time.sleep(4)
            send('quit')
            stopped = expect('done', 60)
            if stopped.get('result') != 'stopped' or stopped.get('code') != 0:
                raise RuntimeError(f'Recorder failed to stop cleanly: {stopped}')
            if process.wait(timeout=25) != 0:
                raise RuntimeError(f'Recorder exited {process.returncode}')
            reader.join(timeout=5)
            if reader.is_alive():
                raise RuntimeError('Recorder protocol did not close')
        finally:
            terminate(process)
            reader.join(timeout=10)

    if not output.is_file():
        raise RuntimeError(f'Recorder did not create {output}')
    # Report metadata is not a substitute for validating the media itself.
    tracks = stopped.get('tracks') or started.get('tracks') or {}
    if tracks.get('screen', {}).get('index') != 0:
        raise RuntimeError(f'Expected the screen track at index 0: {tracks}')
    audio = tracks.get('audio') or []
    # libobs needs an audio encoder even without any attached audio source (tracks.rs).
    expected_kind = 'speaker' if studio and mode == 'av' else 'mixed'
    if len(audio) != 1 or audio[0].get('kind') != expected_kind or audio[0].get('index') != 0:
        raise RuntimeError(f'Unexpected audio track report: {audio}')
    if studio:
        if not input_path.is_file() or not window_path.is_file():
            raise RuntimeError('Studio recorder did not create its normal input/window sidecars')
        session_path = workdir / 'session.json'
        session_path.write_text(json.dumps({
            'Name':'CI recording', 'ContentKind':'video', 'VideoPath':str(output), 'SingleTrack':False,
            'InputCapturePath':str(input_path), 'WindowCapturePath':str(window_path),
            'AudioTracks':[{'Index': t['index'], 'Kind': t['kind']} for t in audio],
        }), encoding='utf-8')
        return output, session_path
    return output, None


def validate(path, workdir, ffmpeg, ffprobe, expected_size=None, mode='av', audio_counts=None):
    report = verify(path, ffmpeg, ffprobe, min_frames=15, min_audio_streams=1 if mode == 'av' else 0,
                    active_audio_streams=(0,) if mode == 'av' else (), min_duration=2.0, max_duration=30.0)
    if mode == 'video-only':
        audio = report['audio']
        if audio_counts is None or len(audio) not in audio_counts or any(track['rms'] > .00001 for track in audio):
            raise RuntimeError(f'Unexpected sound or track count in video-only run: {audio}; expected {audio_counts} silent tracks')
    report['acceptance_scope'] = mode
    if expected_size is not None:
        actual = (report['video'][0]['width'], report['video'][0]['height'])
        if actual != expected_size:
            raise RuntimeError(f'Unexpected encoded screen size: expected {expected_size}, got {actual}')
    # Ensure it is the synthetic red/blue test window, not simply any moving Windows
    # desktop content. This also keeps unrelated capture content out of success artifacts.
    raw = subprocess.check_output([ffmpeg, '-nostdin', '-v', 'error', '-xerror', '-threads', '1',
        '-i', str(path), '-map', '0:v:0', '-an', '-vf', 'scale=32:18', '-pix_fmt', 'rgb24',
        '-threads', '1', '-fps_mode', 'passthrough', '-f', 'rawvideo', '-'], timeout=90)
    pixels = 32 * 18
    frames_red = frames_blue = 0
    for offset in range(0, len(raw), pixels * 3):
        frame = raw[offset:offset + pixels * 3]
        red = blue = 0
        for i in range(0, len(frame), 3):
            r, g, b = frame[i:i+3]
            red += r > 100 and r > g + 50 and r > b + 50
            blue += b > 100 and b > g + 50 and b > r + 50
        frames_red += red >= pixels * .60
        frames_blue += blue >= pixels * .60
    if not frames_red or not frames_blue:
        raise RuntimeError(f'Synthetic source did not appear in output: red={frames_red}, blue={frames_blue} frames')
    report['synthetic_color_evidence'] = {'red_frames': frames_red, 'blue_frames': frames_blue}
    (workdir / (path.stem + '.media-proof.json')).write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2), flush=True)
    return report


def editor_render(app, source, session, workdir, ffmpeg, ffprobe, expected_size, mode, audio_counts):
    output = workdir / 'export.mp4'
    before = digest(source)
    env = dict(os.environ, PRISC_VIDEO_SMOKE='1')
    with (workdir / 'editor.stdout.log').open('wb') as out, (workdir / 'editor.stderr.log').open('wb') as err:
        result = subprocess.run([str(app), '--video-edit-session', str(session),
                                 '--video-smoke-output', str(output)], cwd=app.parent,
                                stdout=out, stderr=err, timeout=180, check=False, env=env)
    if result.returncode:
        raise RuntimeError(f'Actual editor exited with code {result.returncode}; see editor log')
    proof_path = Path(str(output) + '.editor-proof.json')
    if not proof_path.is_file():
        raise RuntimeError('Actual editor did not report completed playback and render')
    proof = json.loads(proof_path.read_text(encoding='utf-8'))
    if not proof.get('played') or int(proof.get('presentedFrames', 0)) < 3 or not proof.get('rendered'):
        raise RuntimeError(f'Incomplete real editor evidence: {proof}')
    if digest(source) != before:
        raise RuntimeError('Editor/render modified the input recording')
    validate(output, workdir, ffmpeg, ffprobe, expected_size, mode, audio_counts)


def create_tiny_regression_fixture(results, wav, ffmpeg):
    # The user file is 8x4; reproduce the geometry with wholly synthetic pixels and tone.
    workdir = results / 'tiny-8x4'
    workdir.mkdir()
    raw = workdir / 'pixels.rgb'
    with raw.open('wb') as f:
        for n in range(90):
            rgb = bytes((255, 0, 0)) if (n // 7) % 2 == 0 else bytes((0, 0, 255))
            f.write(rgb * (8 * 4))
    video = workdir / 'video.mp4'
    subprocess.run([ffmpeg, '-nostdin', '-v', 'error', '-f', 'rawvideo', '-pix_fmt', 'rgb24',
                    '-video_size', '8x4', '-framerate', '30', '-i', str(raw),
                    *(['-stream_loop', '-1', '-i', str(wav), '-c:a', 'aac'] if wav else ['-an']),
                    '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-t', '3', str(video)],
                   check=True, timeout=60)
    session = workdir / 'session.json'
    session.write_text(json.dumps({'Name':'Synthetic 8x4 regression', 'ContentKind':'video',
                                   'VideoPath':str(video), 'SingleTrack':False}), encoding='utf-8')
    return video, session, workdir


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--package', required=True, type=Path)
    p.add_argument('--results', required=True, type=Path)
    p.add_argument('--mode', choices=['av', 'video-only'], default='av')
    p.add_argument('--ffmpeg', default='ffmpeg')
    p.add_argument('--ffprobe', default='ffprobe')
    a = p.parse_args()
    if os.name != 'nt':
        raise RuntimeError('This gate requires a Windows CI runner with interactive display and speaker loopback')
    package = a.package.resolve(strict=True)
    results = a.results.resolve()
    results.mkdir(parents=True, exist_ok=False)
    exe = (package / 'recorder' / 'prisc_recorder.exe').resolve(strict=True)
    app = (package / 'Prisc.Ui.exe').resolve(strict=True)
    mode = a.mode
    print(f'Recording acceptance scope: {mode}', flush=True)
    wav = results / 'speaker-test.wav' if mode == 'av' else None
    if wav:
        write_signal(wav)
    ready = results / 'fixture-ready.json'
    fixture_script = Path(__file__).with_name('recording-fixture.ps1').resolve(strict=True)
    with (results / 'fixture.log').open('wb') as log:
        fixture = subprocess.Popen(['powershell.exe', '-NoProfile', '-NonInteractive', '-STA',
                                    '-File', str(fixture_script), '-ReadyPath', str(ready),
                                    *(['-WavePath', str(wav)] if wav else [])],
                                   stdout=log, stderr=subprocess.STDOUT)
        try:
            region = wait_ready(fixture, ready)
            _, _, width, height = map(int, region.split(','))
            capture_size = (width & ~3, height & ~1)
            for name, studio in [('instant', False), ('studio', True)]:
                workdir = results / name
                print(f'Recording actual {name} mode', flush=True)
                source, session = record(exe, region, workdir, studio, mode)
                validate(source, workdir, a.ffmpeg, a.ffprobe, capture_size, mode, (1,))
        finally:
            terminate(fixture)
    # Close the synthetic always-on-top source before opening the actual editor window.
    editor_render(app, source, session, workdir, a.ffmpeg, a.ffprobe, capture_size, mode, (0, 1))
    source, session, workdir = create_tiny_regression_fixture(results, wav, a.ffmpeg)
    validate(source, workdir, a.ffmpeg, a.ffprobe, (8, 4), mode, (0,))
    editor_render(app, source, session, workdir, a.ffmpeg, a.ffprobe, (8, 4), mode, (0,))
    if mode == 'video-only':
        (results / 'VIDEO_ONLY_PASS.txt').write_text(
            'VIDEO ONLY. Actual Instant/Studio recordings, decoded moving pixels and Studio editor playback/export verified. '
            'The native capture had no speaker or microphone sources; its mandatory mixed track was silent. '
            'The additional 8x4 editor fixture had no audio track. Audible recording was NOT tested.\n', encoding='utf-8')
        return 0
    (results / 'PASS.txt').write_text('Actual Instant+Studio recording and Studio editor/playback/export decoded successfully; synthetic 8x4 editor/playback/export passed.\n', encoding='utf-8')
    return 0


if __name__ == '__main__':
    try:
        raise SystemExit(main())
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError) as ex:
        print(f'RECORDING ACCEPTANCE FAILED: {ex}', file=sys.stderr, flush=True)
        raise SystemExit(1)
