#!/usr/bin/env python3
"""Independent acceptance checker for deliberately short (<30s), animated, audible CI fixtures.

This decodes ALL video and audio streams; it is not content validation for arbitrary user
recordings (a still desktop or silence can be intentional). Does not modify inputs.
"""
import argparse
import array
import hashlib
import json
import math
from pathlib import Path
import subprocess
import sys


def run(cmd):
    p = subprocess.run(cmd, capture_output=True, timeout=120)
    if p.returncode or p.stderr.strip():
        raise ValueError(f"{Path(cmd[0]).name} exit={p.returncode}: {p.stderr.decode(errors='replace')}")
    return p.stdout


def verify(path, ffmpeg='ffmpeg', ffprobe='ffprobe', min_frames=15, min_audio_streams=1,
           active_audio_streams=(0,), min_duration=1.0, max_duration=30.0):
    p = Path(path).resolve(strict=True)
    report = json.loads(run([ffprobe, '-v', 'error', '-show_streams', '-show_format', '-of', 'json', str(p)]))
    duration = float(report['format'].get('duration', 0))
    if not min_duration <= duration <= max_duration:
        raise ValueError(f'unexpected duration {duration} seconds')
    videos = [s for s in report['streams'] if s['codec_type']=='video' and not s.get('disposition',{}).get('attached_pic')]
    audio = [s for s in report['streams'] if s['codec_type']=='audio']
    if not videos:
        raise ValueError('no actual video stream')
    if len(audio) < min_audio_streams:
        raise ValueError(f'{len(audio)} audio streams, expected ≥{min_audio_streams}')
    if any(i < 0 or i >= len(audio) for i in active_audio_streams):
        raise ValueError('expected active audio track missing')
    with p.open('rb') as fd:
        digest = hashlib.file_digest(fd, 'sha256').hexdigest()
    result = {'file': str(p), 'sha256': digest,
              'duration': duration, 'video': [], 'audio': []}
    common = [ffmpeg, '-nostdin', '-v', 'error', '-xerror', '-threads', '1', '-i', str(p)]
    for i,s in enumerate(videos):
        bitstream = run(common + ['-map',f"0:{s['index']}", '-an', '-sn', '-dn', '-vf', 'scale=32:18',
                                  '-pix_fmt','rgb24', '-threads','1', '-fps_mode', 'passthrough', '-f','rawvideo','-'])
        frame_size = 32*18*3
        if len(bitstream) % frame_size:
            raise ValueError(f'video {i} partial frame')
        n = len(bitstream)//frame_size
        if n < min_frames:
            raise ValueError(f'video {i} decoded only {n} frames')
        # For a deliberately changing screen, require actual visible content and a sizeable
        # change, not tiny encoder noise. Other video tracks may be intentionally static.
        first = bitstream[:frame_size]
        max_diff = 0.0
        max_rgb = 0
        min_rgb = 255
        for offset in range(0,len(bitstream),frame_size):
            frame = bitstream[offset:offset+frame_size]
            delta = sum(abs(a-b) for a,b in zip(first,frame))/frame_size
            max_diff = max(max_diff,delta)
            max_rgb = max(max_rgb,max(frame))
            min_rgb = min(min_rgb,min(frame))
        if i == 0 and (max_diff < 12.0 or max_rgb < 32 or max_rgb-min_rgb < 32):
            raise ValueError(f'screen video content not visibly changing: max delta={max_diff:.2f}, range={min_rgb}..{max_rgb}')
        result['video'].append({'stream':s['index'],'codec': s.get('codec_name'),'width':s['width'],'height':s['height'],
                                'frames':n,'max_mean_delta':round(max_diff,3),'rgb_range':[min_rgb,max_rgb]})
    for i,s in enumerate(audio):
        raw = run(common + ['-map',f"0:{s['index']}",'-vn','-sn','-dn','-ar','8000','-c:a','pcm_f32le','-f','f32le','-'])
        vals = array.array('f',raw)
        if sys.byteorder!='little':
            vals.byteswap()
        channels = int(s['channels'])
        if len(vals) < 8000*channels*min_duration/2:
            raise ValueError(f'audio {i}: too few samples ({len(vals)})')
        if not all(math.isfinite(x) for x in vals):
            raise ValueError(f'audio {i}: non-finite samples')
        rms = math.sqrt(sum(x*x for x in vals)/len(vals))
        if i in active_audio_streams and rms < 0.005:
            raise ValueError(f'audio {i}: expected audible signal, RMS={rms:.7f}')
        result['audio'].append({'stream':s['index'],'codec':s.get('codec_name'),'channels':channels,'samples':len(vals)//channels,
                                'rms':round(rms,7),'name':s.get('tags',{}).get('title',s.get('tags',{}).get('handler_name'))})
    return result


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('file'); ap.add_argument('--ffmpeg',default='ffmpeg'); ap.add_argument('--ffprobe',default='ffprobe')
    ap.add_argument('--min-frames',type=int,default=15); ap.add_argument('--min-audio-streams',type=int,default=1)
    ap.add_argument('--active-audio-streams',default='0',help='Comma-separated audio-type indices expected audible; blank permits silence.')
    ap.add_argument('--min-duration',type=float,default=1.0); ap.add_argument('--max-duration',type=float,default=30.0)
    a=ap.parse_args()
    try:
        r=verify(a.file,a.ffmpeg,a.ffprobe,a.min_frames,a.min_audio_streams,
                 tuple(int(x) for x in a.active_audio_streams.split(',') if x!=''),a.min_duration,a.max_duration)
        print(json.dumps(r,indent=2)); return 0
    except (ValueError, KeyError, OSError, subprocess.SubprocessError) as e:
        print(f'FAIL: {e}',file=sys.stderr); return 1

if __name__=='__main__':
    raise SystemExit(main())
