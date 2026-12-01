#!/usr/bin/env bash
# Baut die Windows-EXE und hängt das Sprachmodell an.
# Aufruf: windows/build-release.sh <pfad/zu/gemma-3-4b-it-Q3_K_S.gguf> <ausgabeordner>
set -euo pipefail
MODEL="$1"; OUT="$2"
cd "$(dirname "$0")"
dotnet publish Crawler.Windows -c Release -o "$OUT/publish"
cp "$OUT/publish/Crawler.exe" "$OUT/Crawler-Windows-ohne-KI.exe"
python3 append-model.py "$OUT/publish/Crawler.exe" "$MODEL" "$OUT/Crawler-Windows.exe"
