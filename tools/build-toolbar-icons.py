"""Freeze the exact web toolbar variants from the pinned FilePoint web font."""
import hashlib
import json
from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

root = Path(__file__).resolve().parents[1]
source = root / 'tools/MaterialSymbolsWeb.woff2'
assets = root / 'src/FilePoint.Desktop/Assets'
variants = {}
glyphs = {}

def web_glyphs(font):
    # A web browser shapes the icon NAME through rlig, then applies the selected
    # FILL feature's rclt substitutions. GlyphTypeface.GetGlyphOutline does neither.
    # Resolve both here rather than relying on a codepoint list from another font.
    reverse = {glyph: chr(code) for code, glyph in font.getBestCmap().items() if 32 <= code < 127}
    gsub = font['GSUB'].table
    features = {record.FeatureTag: record.Feature.LookupListIndex for record in gsub.FeatureList.FeatureRecord}
    names = {}
    for index in features.get('rlig', []):
        for table in gsub.LookupList.Lookup[index].SubTable:
            table = getattr(table, 'ExtSubTable', table)
            for first, ligatures in getattr(table, 'ligatures', {}).items():
                for ligature in ligatures:
                    parts = [first] + ligature.Component
                    if all(part in reverse for part in parts):
                        names[''.join(reverse[part] for part in parts)] = ligature.LigGlyph
    for index in features.get('rclt', []):
        for table in gsub.LookupList.Lookup[index].SubTable:
            table = getattr(table, 'ExtSubTable', table)
            mapping = getattr(table, 'mapping', {})
            names = {name: mapping.get(glyph, glyph) for name, glyph in names.items()}
    return {name: font.getGlyphID(glyph) for name, glyph in names.items()}

for name, fill in [('Filled', 1), ('Outlined', 0)]:
    axes = {'FILL': fill, 'wght': 400, 'GRAD': 0, 'opsz': 24}
    font = TTFont(source, recalcTimestamp=False)
    instantiateVariableFont(font, axes, inplace=True)
    for record in font['name'].names:
        if record.nameID in (1, 4, 6):
            record.string = ('FilePointToolbar' + name).encode(record.getEncoding())
    font.flavor = None
    output = assets / ('MaterialToolbar' + name + '.ttf')
    font.save(output)
    glyphs[name.lower()] = web_glyphs(TTFont(output))
    variants[name.lower()] = {'font': output.name, 'axes': axes, 'sha256': hashlib.sha256(output.read_bytes()).hexdigest()}
policy = {'sourceSha256': hashlib.sha256(source.read_bytes()).hexdigest(), 'variants': variants,
          'navigationEm': 17.92, 'commandEm': 20, 'chevronEm': 16,
          'reference': 'FilePoint Web client.js explorerNavButton and explorerToolbarButton; base CSS Material Symbols'}
(assets / 'Toolbar-icons.json').write_text(json.dumps(policy, indent=2) + '\n', encoding='utf-8')
glyphs['content'] = web_glyphs(TTFont(assets / 'MaterialSymbolsFilled.ttf'))
(assets / 'Web-symbols.json').write_text(json.dumps(glyphs, separators=(',', ':')) + '\n', encoding='utf-8')
print('Generated the web toolbar filled/outlined 400-weight variants.')
