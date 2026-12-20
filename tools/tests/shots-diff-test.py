#!/usr/bin/env python3
"""Self-test for tools/shots-diff.py (#1093). Run: python3 -I tools/tests/shots-diff-test.py

Each case proves one exit path. The planted one-pixel change must make the tool fail; an identical
copy must pass (the control); an empty baseline must not read as "zero diffs".
"""
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image

TOOL = Path(__file__).resolve().parent.parent / 'shots-diff.py'


def run(*args):
    return subprocess.run([sys.executable, '-I', str(TOOL), *map(str, args)], capture_output=True, text=True)


def main():
    with tempfile.TemporaryDirectory() as t:
        t = Path(t)
        base, same, planted, empty = (t / n for n in ('base', 'same', 'planted', 'empty'))
        for d in (base, same, planted, empty):
            d.mkdir()
        img = Image.new('RGBA', (40, 30), (20, 30, 40, 255))
        img.save(base / 'C01-1440.png')
        img.save(same / 'C01-1440.png')
        img.putpixel((7, 9), (21, 30, 40, 255))  # one channel, one step: the smallest change there is
        img.save(planted / 'C01-1440.png')

        checks = [
            ('identical copy passes', run(base, '--after', same), 0, '1 identical'),
            ('one changed pixel fails', run(base, '--after', planted), 1, 'DIFF'),
            ('a missing after shot fails', run(base, '--after', empty), 1, 'MISSING'),
            ('an empty baseline is an error', run(empty, '--after', same), 2, 'nothing was compared'),
        ]
        bad = 0
        for name, r, code, text in checks:
            ok = r.returncode == code and text in (r.stdout + r.stderr)
            print(('ok   ' if ok else 'FAIL ') + name)
            bad += not ok
        return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
