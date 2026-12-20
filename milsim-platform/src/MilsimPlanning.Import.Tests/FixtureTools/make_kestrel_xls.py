"""Writes Fixtures/kestrel-ridge-tickets.xls, the legacy Excel (BIFF8) copy of the ticket export (issue #1102).

Why this script exists: no MIT .NET library writes BIFF, so the fixture cannot be built in-process like the
.xlsx one. The binary is committed instead, and this script is how to make it again.

    cd milsim-platform/src/MilsimPlanning.Import.Tests
    uv run --no-project --with xlwt==1.3.0 python FixtureTools/make_kestrel_xls.py

The output is byte-identical on each run, so a rerun shows no diff.

xlwt is BSD-licensed and is used only here, never by the build or the tests.

The rows are the CSV's rows, with ONE change: ticket TK-20003 is "Mara Brennan" in the CSV and
"Mara Simkova" with accents (U+00E1, U+0160, U+00E1) here. The two characters differ on purpose. U+00E1
fits in Latin-1, so the writer stores it in BIFF8's one-byte form. U+0160 does not, so the whole string
must be stored as UTF-16. The test then reads the name back exactly, which covers both string forms.
The change does not alter any count: the row stays BLUFOR, keeps its own address and is not in the trio.

Numeric cells (Quantity, Price) are written as numbers, as a real ticket site's export writes them.
"""
import csv
import pathlib

import xlwt

HERE = pathlib.Path(__file__).resolve().parent
SOURCE = HERE.parent / "Fixtures" / "kestrel-ridge-tickets.csv"
TARGET = HERE.parent / "Fixtures" / "kestrel-ridge-tickets.xls"

ACCENTED = "Mára Šimková"
NUMERIC_COLUMNS = {"Quantity", "Price"}

with SOURCE.open(newline="", encoding="utf-8") as f:
    rows = list(csv.reader(f))

header, body = rows[0], rows[1:]
changed = 0
for row in body:
    if row[0] == "TK-20003":
        assert row[1] == row[3] == "Mara Brennan", row
        row[1] = row[3] = ACCENTED
        changed += 1
assert changed == 1, "TK-20003 must appear exactly once"

book = xlwt.Workbook()
sheet = book.add_sheet("Tickets")
for c, name in enumerate(header):
    sheet.write(0, c, name)
for r, row in enumerate(body, start=1):
    for c, value in enumerate(row):
        if header[c] in NUMERIC_COLUMNS and value:
            sheet.write(r, c, float(value) if "." in value else int(value))
        else:
            sheet.write(r, c, value)
book.save(str(TARGET))
print(f"wrote {TARGET} ({len(body)} rows)")
