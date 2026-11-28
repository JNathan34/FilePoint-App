# Asset credits

The app includes these assets locally; it does not contact these providers when displaying the interface.

| Asset | Source / notice |
| --- | --- |
| Material Symbols font and codepoints | Google Material Symbols; [Apache 2.0 notice](../src/FilePoint.Desktop/Assets/MaterialSymbols-LICENSE.txt) |
| Developer language logos | Devicon; [MIT notice](../src/FilePoint.Desktop/Assets/Icon-devicon-LICENSE.txt) |
| Office application badges | [Icons8](https://icons8.com); original artwork URLs are recorded in the manifest |
| Device icons and FilePoint branding | Existing FilePoint artwork |
| Mountain wallpaper | [Unsplash original](https://images.unsplash.com/photo-1464822759023-fed622ff2c3b); same preset as FilePoint Web |

The [icon manifest](../src/FilePoint.Desktop/Assets/Icon-manifest.json) records artwork source URLs and SHA-256 hashes. These URLs document provenance; runtime icons load from the local Assets directory.

Prepared assets are committed. To regenerate them, run `npm ci --ignore-scripts` and `npm run icons` inside `tools`. That optional developer step downloads artwork and renders SVG logos to PNG. Node is not part of the app runtime.


The `Place-*.ico` location artwork is copied from the configured `folder.ico` files on the FilePoint Web server for drives, Documents, Downloads, Gallery, Media and Backup. Their source labels and SHA-256 hashes are recorded in `Assets/Icon-manifest.json`. These assets ship locally so the shared appearance works offline.

Roboto regular, medium and bold are the same font files served by FilePoint Web, converted from WOFF2 to TrueType for WPF. The Apache 2.0 licence is bundled as `Roboto-LICENSE.txt`.
