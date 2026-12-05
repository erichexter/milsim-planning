#!/usr/bin/env python3
"""Build/export the BLUFOR Planning 2026-12 boards through the Wolf penpot-mcp pipeline.

Each board file runs as: lib.js (BLUFOR 1.0.2 kit, copied verbatim) + lib26.js (Planning kit) + <board>.js
in one execute_code call. A board file names its page on a line `// @page <page name>`.

  run.py build <board.js> [...]           -> (re)builds those boards in place (old board of the same name is removed)
  run.py export <page> <board> <out.png> [scale]
  run.py exportall <outdir> [scale] [prefix]  -> one PNG per top-level board on every page (skips names starting "_")
  run.py names                            -> list pages and top-level boards

Guard: every call first checks that the plugin session is on FILE_NAME, so a run can never write into
another Penpot file (the headless editor is shared with the BLUFOR Tracking design work).
"""
import sys, json, base64, subprocess, pathlib, re, time

HERE = pathlib.Path(__file__).resolve().parent
EXEC = "/home/eric/.wolf/workspace-main/scripts/penpot-mcp-exec.py"
FILE_NAME = "BLUFOR Planning — screens (2026-12)"
FILE_ID = "26b79641-8324-808b-8009-0c6c50bbc43e"


def run(code, timeout=170):
    guard = f"if (penpot.currentFile.name !== {json.dumps(FILE_NAME)}) throw new Error('WRONG FILE: ' + penpot.currentFile.name);\n"
    p = subprocess.run(["python3", EXEC, "-"], input=guard + code, capture_output=True, text=True, timeout=timeout)
    if p.returncode != 0:
        sys.exit("exec failed: " + p.stdout[-1200:] + p.stderr[-800:])
    try:
        return json.loads(p.stdout)
    except Exception:
        sys.exit("non-json: " + p.stdout[-1500:])


def open_page(page):
    if run("return penpot.currentPage.name")["result"] == page:
        return
    run(f"""let pg = penpot.currentFile.pages.find(p => p.name === {json.dumps(page)});
if (!pg) {{ pg = penpot.createPage(); pg.name = {json.dumps(page)}; }}
penpot.openPage(pg); return pg.name;""")
    time.sleep(2)
    chk = run("return penpot.currentPage.name")["result"]
    if chk != page:
        sys.exit(f"page switch failed: {chk}")


def slug(n):
    return re.sub(r"[^A-Za-z0-9]+", "-", n).strip("-").lower()


def export(board, out, scale="1"):
    code = f"""
const b = penpot.currentPage.root.children.find(s => s.name === {json.dumps(board)});
if (!b) return {{err: 'no board'}};
const bytes = await b.export({{type: 'png', scale: {scale}}});
let s = ''; const CH = 0x8000; for (let i = 0; i < bytes.length; i += CH) s += String.fromCharCode.apply(null, bytes.subarray(i, i + CH));
return {{len: bytes.length, b64: btoa(s)}};"""
    r = run(code)["result"]
    if not isinstance(r, dict) or "b64" not in r:
        sys.exit(f"export failed for {board}: {str(r)[:300]}")
    pathlib.Path(out).write_bytes(base64.b64decode(r["b64"]))
    print(out, r["len"])


def page_of(path):
    m = re.search(r"^// @page (.+)$", pathlib.Path(path).read_text(), re.M)
    if not m:
        sys.exit(f"{path}: no // @page line")
    return m.group(1).strip()


cmd = sys.argv[1]
if cmd == "build":
    lib = (HERE / "lib.js").read_text() + "\n" + (HERE / "lib26.js").read_text() + "\n"
    for f in sys.argv[2:]:
        open_page(page_of(f))
        r = run(lib + pathlib.Path(f).read_text())
        print(pathlib.Path(f).name, "->", json.dumps(r.get("result"))[:300], (r.get("log") or "")[:600])
elif cmd == "bx":  # build + export each board file (the board file returns its board name)
    lib = (HERE / "lib.js").read_text() + "\n" + (HERE / "lib26.js").read_text() + "\n"
    for f in sys.argv[2:]:
        open_page(page_of(f))
        r = run(lib + pathlib.Path(f).read_text())
        name = r.get("result")
        if not isinstance(name, str):
            sys.exit(f"{f}: board file returned {name!r} log={r.get('log','')[:400]}")
        export(name, str(HERE.parent / "boards" / (slug(name) + ".png")), "1")
elif cmd == "export":
    open_page(sys.argv[2])
    export(sys.argv[3], sys.argv[4], sys.argv[5] if len(sys.argv) > 5 else "1")
elif cmd == "exportall":
    outdir = pathlib.Path(sys.argv[2]); outdir.mkdir(parents=True, exist_ok=True)
    scale = sys.argv[3] if len(sys.argv) > 3 else "1"
    only = sys.argv[4] if len(sys.argv) > 4 else ""
    pages = run("return penpot.currentFile.pages.map(p => p.name)")["result"]
    for pg in pages:
        open_page(pg)
        names = run("return penpot.currentPage.root.children.map(s => s.name)")["result"]
        for n in sorted(names):
            if not n.startswith("_") and n.startswith(only):
                export(n, str(outdir / (slug(n) + ".png")), scale)
elif cmd == "names":
    r = run("""const out = {}; for (const p of penpot.currentFile.pages) out[p.name] = p.root.children.map(s => s.name + '  @' + Math.round(s.x) + ',' + Math.round(s.y) + ' ' + Math.round(s.width) + 'x' + Math.round(s.height)); return out;""")
    for pg, items in r["result"].items():
        print("==", pg)
        for n in items:
            print("  ", n)
