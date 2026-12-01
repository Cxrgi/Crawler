#!/usr/bin/env python3
"""Hängt ein GGUF-Modell an die Crawler.exe an: [exe][Modell][Offset 8][Länge 8]["CRWLGGUF"]."""
import shutil, struct, sys
exe, model, out = sys.argv[1:4]
shutil.copyfile(exe, out)
with open(out, "ab") as f, open(model, "rb") as m:
    # auf 4096 ausrichten, damit das Einblenden sauber klappt
    pad = (-f.tell()) % 4096
    f.write(b"\0" * pad)
    off = f.tell()
    shutil.copyfileobj(m, f, 16 * 1024 * 1024)
    length = f.tell() - off
    f.write(struct.pack("<qq", off, length) + b"CRWLGGUF")
print(out, "Modell bei", off, "Länge", length)
