"""Freeze the web content-symbol variant for WPF and Explorer (fontTools required).

Run from any directory. An optional Lite checkout path receives the identical
font and manifest; the original Material Symbols Apache licence is retained.
"""
import hashlib
import json
import shutil
import sys
from pathlib import Path

from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

assets = Path(__file__).resolve().parents[1] / "src/FilePoint.Desktop/Assets"
source = Path(__file__).resolve().parent / "MaterialSymbolsWeb.woff2"
axes = {"FILL": 1, "wght": 500, "GRAD": 0, "opsz": 24}
font = TTFont(source, recalcTimestamp=False)
instantiateVariableFont(font, axes, inplace=True)
for record in font["name"].names:
    if record.nameID in (1, 4, 6):
        name = "FilePointContentSymbols" if record.nameID == 6 else "FilePoint Content Symbols"
        record.string = name.encode(record.getEncoding())
output = assets / "MaterialSymbolsFilled.ttf"
font.flavor = None
font.save(output)
digest = lambda file: hashlib.sha256(file.read_bytes()).hexdigest()
manifest = assets / "Content-icons.json"
manifest.write_text(json.dumps({
    "source": "https://files.plexpoint.uk/public/static/fonts/material-symbols.woff2", "sourceSha256": digest(source),
    "font": output.name, "sha256": digest(output), "axes": axes,
    "color": "#2196F3", "glyphScale": 0.82,
    "reference": "FilePoint Web foldericons/client.js content and sidebar Material icon styles"
}, indent=2) + "\n", encoding="utf-8")
if len(sys.argv) > 1:
    target = Path(sys.argv[1]) / "src/FilePoint.Windows/Assets"
    for file in (output, manifest):
        shutil.copyfile(file, target / file.name)
print(f"Shared content font: {digest(output)}")
