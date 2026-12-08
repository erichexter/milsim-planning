#!/usr/bin/env python3
"""Compare two sets of board screenshots, file by file (#1093).

    python3 -I tools/shots-diff.py BASELINE_DIR [BASELINE_DIR...] --after AFTER_DIR [--out DIFF_DIR]

Each PNG in a baseline directory is held against the PNG with the same name in AFTER_DIR. A file
counts as the same only when the size and every pixel match. For a file that differs, the tool
prints the share of pixels that changed and the box that holds them, and (with --out) writes a copy
of the after shot with the changed pixels in magenta, so a reviewer looks at the change and not at
the whole page.

Exit codes: 0 when every baseline file has an identical after file; 1 when one or more differ or
are missing; 2 on bad input. A run that compared nothing is an error (2), not a pass: an empty
glob would otherwise read as "zero diffs" -- exactly the claim this tool exists to check.

Path B (M3) must not change a path A screen (BUILD-PLAN 6.7). The baseline is the review shots
already in design/2026-12 (m1a-, m1b-, m1c-screens); the after set is a fresh `pnpm shots` run.
"""
import argparse
import sys
from pathlib import Path

try:
    from PIL import Image, ImageChops
except ImportError:  # pragma: no cover - the message is the point
    print('shots-diff: needs Pillow (pip install pillow).', file=sys.stderr)
    sys.exit(2)


def compare(before: Path, after: Path, out: Path | None):
    """Return None when identical, else a short reason."""
    a = Image.open(before).convert('RGBA')
    b = Image.open(after).convert('RGBA')
    if a.size != b.size:
        return f'size {a.size[0]}x{a.size[1]} -> {b.size[0]}x{b.size[1]}'
    diff = ImageChops.difference(a, b)
    # alpha_only=False: on RGBA, getbbox() looks at the alpha band alone by default, and the
    # difference of two opaque shots has alpha 0 everywhere, so every change read as "identical".
    box = diff.getbbox(alpha_only=False)
    if box is None:
        return None
    # Count changed pixels: any channel non-zero. Not diff.convert('L'): its luma weights round a
    # one-step change in one channel down to 0, so the smallest change would count as no change.
    r, g, b_, a_ = (band.point(lambda v: 255 if v else 0) for band in diff.split())
    mask = ImageChops.lighter(ImageChops.lighter(r, g), ImageChops.lighter(b_, a_))
    changed = mask.histogram()[255]
    share = 100.0 * changed / (a.size[0] * a.size[1])
    if out is not None:
        marked = b.copy()
        marked.paste((255, 0, 255, 255), mask=mask)
        marked.save(out / after.name)
    return f'{changed} px ({share:.2f}%) in box {box}'


def main(argv=None):
    p = argparse.ArgumentParser(allow_abbrev=False, description=__doc__.split('\n')[0])
    p.add_argument('baseline', nargs='+', type=Path)
    p.add_argument('--after', required=True, type=Path)
    p.add_argument('--out', type=Path)
    args = p.parse_args(argv)

    if args.out:
        args.out.mkdir(parents=True, exist_ok=True)

    files = sorted(f for d in args.baseline for f in d.glob('*.png'))
    if not files:
        print('shots-diff: no PNG files in the baseline, so nothing was compared.', file=sys.stderr)
        return 2

    same, bad = 0, 0
    for f in files:
        after = args.after / f.name
        if not after.exists():
            print(f'MISSING {f.parent.name}/{f.name}: no after shot')
            bad += 1
            continue
        reason = compare(f, after, args.out)
        if reason is None:
            same += 1
        else:
            print(f'DIFF    {f.parent.name}/{f.name}: {reason}')
            bad += 1
    print(f'{len(files)} compared: {same} identical, {bad} differ or missing.')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
