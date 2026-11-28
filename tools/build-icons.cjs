// Development-only asset preparation. The Windows app has no Node dependency.
const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');
const { Resvg } = require('@resvg/resvg-js');
const specFor = require('./web-file-types.cjs');

const root = path.resolve(__dirname, '..');
const assets = path.join(root, 'src/FilePoint.Desktop/Assets');
const snapshot = require('node:fs').readFileSync(path.join(__dirname, 'web-file-types.cjs'), 'utf8');
const extensions = new Set([...snapshot.matchAll(/["']([a-z0-9]+)["']/g)].map(match => match[1]));
for (const match of snapshot.matchAll(/\b([a-z0-9]+):\s*["']/g)) extensions.add(match[1]);
const names = new Set([...snapshot.matchAll(/base === "([^"]+)"/g)].map(match => match[1]));
const manifest = { extensions: {}, names: {}, assets: [], credits: 'Office artwork: Icons8. Language logos: Devicon (MIT). Device artwork: FilePoint Web. Symbols: Material Symbols (Apache-2.0).' };
const downloads = new Map();

function prepare(spec) {
  if (!spec) return null;
  const result = { ...spec };
  if (spec.url) {
    const url = new URL(spec.url);
    const name = 'Icon-' + url.pathname.split('/').slice(-2).join('-').replace(/[^a-zA-Z0-9.-]/g, '-').replace(/\.(svg|png)$/, '.png');
    result.asset = name;
    downloads.set(name, spec.url);
  }
  return result;
}
for (const ext of [...extensions].sort()) {
  const spec = prepare(specFor('example.' + ext));
  if (spec) manifest.extensions[ext] = spec;
}
for (const name of [...names].sort()) {
  const spec = prepare(specFor(name));
  if (spec) manifest.names[name] = spec;
}
// Explicit filename patterns are matched before ordinary extensions at runtime.
for (const name of ['dockerfile.dev', 'docker-compose.prod.yml', 'compose.prod.yaml', '.env.production', 'build.gradle.kts'])
  manifest.names[name] = prepare(specFor(name));

async function get(url) {
  const response = await fetch(url, { signal: AbortSignal.timeout(30000) });
  if (!response.ok) throw new Error(`${response.status}: ${url}`);
  return Buffer.from(await response.arrayBuffer());
}

async function main() {
  await fs.mkdir(assets, { recursive: true });
  const queue = [...downloads];
  async function worker() {
    while (queue.length) {
      const [name, url] = queue.shift();
      const bytes = await get(url);
      const image = url.endsWith('.svg')
        ? new Resvg(bytes, { fitTo: { mode: 'width', value: 96 }, font: { loadSystemFonts: false } }).render().asPng()
        : bytes;
      await fs.writeFile(path.join(assets, name), image);
      manifest.assets.push({ name, url, sha256: crypto.createHash('sha256').update(image).digest('hex') });
    }
  }
  await Promise.all(Array.from({ length: 4 }, worker));
  for (const name of (await fs.readdir(assets)).filter(name => /^(Icon-device-|Place-).*\.ico$/.test(name))) {
    const bytes = await fs.readFile(path.join(assets, name));
    manifest.assets.push({ name, url: name.startsWith('Place-') ? 'FilePoint server configured ' + name.slice(6, -4) + ' folder.ico' : '/__foldericons/device-icon?kind=' + name.slice(12, -4), sha256: crypto.createHash('sha256').update(bytes).digest('hex') });
  }
  await fs.writeFile(path.join(assets, 'Icon-devicon-LICENSE.txt'), await get('https://cdn.jsdelivr.net/gh/devicons/devicon@latest/LICENSE'));
  manifest.assets.sort((a, b) => a.name.localeCompare(b.name));
  await fs.writeFile(path.join(assets, 'Icon-manifest.json'), JSON.stringify(manifest, null, 2) + '\n');
  const files = ['Icon-manifest.json', 'Icon-devicon-LICENSE.txt', 'Roboto-normal.ttf', 'Roboto-medium.ttf', 'Roboto-bold.ttf', 'Roboto-LICENSE.txt', ...manifest.assets.map(asset => asset.name)];
  const include = '<Include xmlns="http://wixtoolset.org/schemas/v4/wxs">\n' + files.map(name => `  <File Source="$(var.PublishDir)\\Assets\\${name}" />`).join('\n') + '\n</Include>\n';
  await fs.writeFile(path.join(root, 'installer/IconAssets.wxi'), include);
  console.log(`Bundled ${manifest.assets.length} artwork files; ${Object.keys(manifest.extensions).length} extensions and ${Object.keys(manifest.names).length} filename rules.`);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
