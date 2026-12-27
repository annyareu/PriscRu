#!/usr/bin/env python3
"""Fail CI when shipped or repository visual art changes without a new review.

This is a manifest/hash gate, NOT OCR or a guarantee of localization. Review
source generators and contact sheets when updating an asset; account for fixed
labels embedded as paths as well as ordinary text. The application tests decode
actual embedded animated assets in both locales. The manifest also records
non-shipped README/benchmark/test assets to make deliberate exclusions visible.
"""
import argparse
import csv
import hashlib
import pathlib
import subprocess
import sys
import collections

SUFFIXES = {'.gif', '.apng', '.png', '.svg', '.jpg', '.jpeg', '.webp', '.ico', '.bmp', '.tif',
            '.tiff', '.avif', '.icns', '.cur', '.ani', '.mp4', '.mkv', '.mov', '.webm', '.avi'}
MANIFEST = 'tools/visual-localization-inventory.tsv'
STAGED_RECORDER = 'native/recorder/'


def candidates(root):
    # Git's path inventory excludes downloaded dependencies and generated build output.
    raw = subprocess.check_output(['git', '-C', str(root), 'ls-files', '-z', '--cached',
                                   '--others', '--exclude-standard'])
    paths = {p for p in raw.decode('utf-8').split('\0') if p and pathlib.PurePosixPath(p).suffix.lower() in SUFFIXES}
    # The Windows recorder input is downloaded by Actions after checkout.
    # Enumerate its real files even if future Git ignore rules hide them.
    for p in (root / STAGED_RECORDER).rglob('*'):
        if p.is_file() and p.suffix.lower() in SUFFIXES:
            paths.add(p.relative_to(root).as_posix())
    return paths


def digest(path):
    data = path.read_bytes()
    # Windows Git may check text SVGs out with CRLF; only their line endings are canonicalized.
    # Binary asset bytes remain exact.
    if path.suffix.lower() == ".svg":
        data = data.replace(b"\r\n", b"\n")
    return hashlib.sha256(data).hexdigest()


def verify(root, require_staged_native=False):
    with (root / MANIFEST).open(encoding='utf-8', newline='') as fh:
        rows = list(csv.DictReader(fh, delimiter='\t'))
    errors = []
    expected = {r['path']: r for r in rows}
    if len(expected) != len(rows):
        errors.append('Duplicate inventory paths')
    actual = candidates(root)
    staged_expected = {p for p in expected if p.startswith(STAGED_RECORDER)}
    staged_present = (root / STAGED_RECORDER).exists()
    if require_staged_native and not staged_present:
        errors.append('Required staged Windows recorder runtime missing')
    # A source-only checkout has no staged recorder, but a present or required
    # runtime must contain every reviewed image. No exclusions when it exists.
    required = expected.keys() if staged_present or require_staged_native else expected.keys() - staged_expected
    for path in sorted(actual - expected.keys()):
        errors.append(f'New unreviewed visual asset: {path}')
    for path in sorted(required - actual):
        errors.append(f'Reviewed visual asset missing: {path}')
    for path, r in expected.items():
        if not r['locale'] or not r['classification'] or not r['runtime_reference'] or not r['review']:
            errors.append(f'Incomplete review record: {path}')
    for path in sorted(actual & expected.keys()):
        r = expected[path]
        if not (root / path).is_file() or digest(root / path) != r['sha256']:
            errors.append(f'Visual asset changed since review: {path}')

    image_demos = {'arrow','brush','count','ellipse','filled','highlighter','line','measure','note',
                   'obscure','pan','pen','rectangle','select','text'}
    video_demos = {'video','audio','image','text','shape','zoom','speed','cursor','keyboard',
                   'background','voice','obscure'}
    # Exactly these locale-dependent payloads are used by ToolTipCard.ImageDemoUri and TrackTip.
    # Every current image demo either has a Russian peer or a reviewed language-independent body.
    for name in sorted(image_demos):
        en = f'ui/Prisc.Ui/Assets/ToolTips/tool-{name}.gif'
        ru = f'ui/Prisc.Ui/Assets/ToolTips/tool-{name}_ru.gif' if name in {'text','note'} else en
        if en not in expected or ru not in expected:
            errors.append(f'Missing image demo locale review: {name}')
    for name in sorted(video_demos):
        for prefix in ('', 'ru/'):
            if f'ui/Prisc.Ui/Assets/TrackTips/{prefix}track-{name}.gif' not in expected:
                errors.append(f'Missing video demo locale review: {prefix}{name}')

    counts = collections.Counter(r['classification'] for r in rows)
    print(f'Visual review: {len(rows)} exact files inventoried, {len(actual)} present, {len(errors)} errors')
    for kind, count in sorted(counts.items()):
        print(f'  {kind}: {count}')
    for err in errors:
        print(err, file=sys.stderr)
    return not errors


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('repo', type=pathlib.Path, nargs='?', default=pathlib.Path(__file__).resolve().parents[1])
    parser.add_argument('--require-staged-native', action='store_true',
                        help='require all reviewed assets in the downloaded Windows recorder runtime')
    args = parser.parse_args()
    sys.exit(0 if verify(args.repo.resolve(), args.require_staged_native) else 1)
