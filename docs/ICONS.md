# FilePoint content icons

The server folder-icon manifest remains authoritative for custom artwork. Desktop uses those choices in Home, pins, file lists and navigation. Lite exposes them to Explorer through generated desktop.ini metadata. Missing choices use the same filled folder symbol.

Content symbols are generated from the pinned web font in tools/MaterialSymbolsWeb.woff2 using FILL=1, wght=500, GRAD=0, opsz=24, colour #2196F3 and a glyph scale of 0.82. Toolbar icons use the existing outlined font.

Regenerate with `python tools/build-content-icons.py "D:\GIT HUB\FilePoint-Windows-Public"` (fontTools and Brotli required). This writes byte-identical MaterialSymbolsFilled.ttf and Content-icons.json files into both Windows projects. The manifest pins the web source and generated font SHA-256. The original Apache licence is bundled with each app.

The build source is a snapshot, so unrelated upstream font changes cannot alter a release. Refresh it deliberately when the web icon font changes, regenerate both apps and run their icon and native mount checks.
