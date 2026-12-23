// Draws the Cadence icon and writes every image the app needs (AppIcon.ico, TrayRunning.ico, the reminder's icon, the installer's pictures, the README logos).
// Run from the repo root: node tools/icon/make-icon.mjs <App Assets folder>. Uses Edge (part of Windows) to rasterise the SVG.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, writeFileSync, rmSync, mkdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const themes = {
  dark: {
    tile: ['#323337', '#29292d', '#212125'], rim: ['#66666c', '#36363c', '#1b1b1f'],
    bar: ['#8d95a1', '#6b7889', '#4d5869'], barRim: ['#c4c8cf', '#7d8b9c', '#607087'],
    glow: 0.42, shade: ['#000', 0.3], small: ['#2c2c31', '#8a94a3'], smallRim: '#5c5c64',
  },
  light: {
    tile: ['#f1f7fa', '#eceff6', '#e4e7ee'], rim: ['#ffffff', '#dfe3ea', '#b8bfca'],
    bar: ['#bcc3cf', '#a9b7c5', '#9ba6b9'], barRim: ['#d9dee5', '#a9b7c6', '#7d92ae'],
    glow: 0.5, shade: ['#5b6b85', 0.28], small: ['#f1f4f9', '#94a1b4'], smallRim: '#c3cad5',
  },
};
const stops = (c) => c.map((x, i) => `<stop offset="${i / (c.length - 1)}" stop-color="${x}"/>`).join('');
const vertical = (id, c) => `<linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1">${stops(c)}</linearGradient>`;

/** The full drawing, for 48 px and up. */
function large(name) {
  const t = themes[name];
  const tile = 'M310 630C310 400 400 310 630 310H1302C1532 310 1622 400 1622 630V1302C1622 1532 1532 1622 1302 1622H630C400 1622 310 1532 310 1302Z';
  const bar = (x, y, fill, rim) =>
    `<rect x="${x + 4}" y="${y + 4}" width="274" height="${1402 - y}" rx="52" fill="url(#${fill})" stroke="url(#${rim})" stroke-width="9"/>`;
  const sheen = (x, y) => `<path clip-path="url(#c${x})" d="M${x} ${y}H${x + 200}L${x} ${y + 235}Z" fill="#fff" opacity=".09"/>`;
  const clip = (x, y) => `<clipPath id="c${x}"><rect x="${x + 8}" y="${y + 8}" width="266" height="${1394 - y}" rx="48"/></clipPath>`;
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="298 298 1336 1336"><defs>
${vertical('tile', t.tile)}${vertical('rim', t.rim)}${vertical('bar', t.bar)}${vertical('barRim', t.barRim)}
<linearGradient id="blue" x1=".44" y1="0" x2=".56" y2="1"><stop offset="0" stop-color="#1fdcff"/><stop offset=".18" stop-color="#12cbff"/><stop offset=".55" stop-color="#1f8cf3"/><stop offset="1" stop-color="#2347e0"/></linearGradient>
${vertical('blueRim', ['#86f0ff', '#54b0fb', '#4676ee'])}${clip(483, 670)}${clip(1167, 818)}
<filter id="glow" x="-100%" y="-50%" width="300%" height="200%"><feGaussianBlur stdDeviation="58"/></filter>
<filter id="soft" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="16"/></filter></defs>
<path d="${tile}" fill="url(#tile)"/><path d="${tile}" fill="none" stroke="url(#rim)" stroke-width="12"/>
<g filter="url(#soft)" fill="${t.shade[0]}" opacity="${t.shade[1]}"><rect x="487" y="690" width="274" height="732" rx="54"/><rect x="1171" y="838" width="274" height="584" rx="54"/></g>
<rect x="825" y="521" width="282" height="889" rx="54" fill="url(#blue)" filter="url(#glow)" opacity="${t.glow}"/>
${bar(483, 670, 'bar', 'barRim')}${sheen(483, 670)}${bar(1167, 818, 'bar', 'barRim')}${sheen(1167, 818)}${bar(825, 521, 'blue', 'blueRim')}</svg>`;
}

/** Below 48 px: the same three bars on a 16 px grid, larger and without glow, so they stay sharp. `running` adds the dot of a running timer. */
function small(name, running = false) {
  const t = themes[name];
  const dot = running ? `<circle cx="12" cy="12" r="4" fill="#ff5c5c"/>` : '';
  const mask = running ? `<mask id="m"><rect width="16" height="16" fill="#fff"/><circle cx="12" cy="12" r="5" fill="#000"/></mask>` : '';
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16"><defs>${vertical('b', ['#1fd6ff', '#1f8cf3', '#2a55e8'])}${mask}</defs><g ${running ? 'mask="url(#m)"' : ''}>
<rect x=".25" y=".25" width="15.5" height="15.5" rx="3.6" fill="${t.small[0]}" stroke="${t.smallRim}" stroke-width=".5"/>
<rect x="2" y="6" width="3" height="7" rx=".7" fill="${t.small[1]}"/><rect x="11" y="8" width="3" height="5" rx=".7" fill="${t.small[1]}"/><rect x="6" y="3" width="4" height="10" rx=".8" fill="url(#b)"/></g>${dot}</svg>`;
}

const draw = (name, size) => (size < 48 ? small(name) : large(name));
/** job: width, height and the icon's size in the middle of it */
const jobs = {};
const add = (key, svg, w, h = w, icon = Math.min(w, h)) => { jobs[key] = { svg, w, h, icon }; };

const icoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
const traySizes = [16, 20, 24, 32, 40, 48];
for (const s of icoSizes) add(`ico${s}`, draw('dark', s), s);
for (const s of traySizes) add(`tray${s}`, small('dark', true), s);
add('Notification.png', large('dark'), 96);
// The installer: a small icon for the top right corner, and the panel beside the first and last page.
const installer = {};
for (const name of Object.keys(themes)) {
  const [from, to] = name === 'dark' ? ['#2b2d33', '#17181b'] : ['#f3f8fc', '#dbe6f2'];
  add(installer[`small-${name}.png`] = `small-${name}`, large(name), 159);
  add(installer[`side-${name}.png`] = `side-${name}`, large(name), 534, 1022, 300);
  jobs[`side-${name}`].back = [from, to];
}

const work = mkdtempSync(join(tmpdir(), 'cadence-icon-'));
const page = join(work, 'page.html');
writeFileSync(page, `<meta charset="utf-8"><pre id="out"></pre><script>
const jobs = ${JSON.stringify(jobs)};
(async () => { const done = {};
  for (const [key, j] of Object.entries(jobs)) {
    const img = new Image(j.icon, j.icon);
    img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(j.svg.replace('<svg ', '<svg width="' + j.icon + '" height="' + j.icon + '" '));
    await img.decode();
    const c = document.createElement('canvas'); c.width = j.w; c.height = j.h;
    const g = c.getContext('2d');
    if (j.back) { const f = g.createLinearGradient(0, 0, 0, j.h); f.addColorStop(0, j.back[0]); f.addColorStop(1, j.back[1]); g.fillStyle = f; g.fillRect(0, 0, j.w, j.h); }
    g.drawImage(img, (j.w - j.icon) / 2, (j.h - j.icon) / 2, j.icon, j.icon);
    done[key] = c.toDataURL('image/png').split(',')[1];
  }
  document.getElementById('out').textContent = JSON.stringify(done);
})();</script>`);
const edge = join(process.env['ProgramFiles(x86)'], 'Microsoft/Edge/Application/msedge.exe');
const dom = execFileSync(edge, ['--headless', '--disable-gpu', `--user-data-dir=${join(work, 'profile')}`, '--virtual-time-budget=20000', '--dump-dom', pathToFileURL(page).href],
  { maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'ignore'] }).toString();
const png = Object.fromEntries(Object.entries(JSON.parse(dom.match(/<pre id="out">(\{.*?\})<\/pre>/s)[1])).map(([k, v]) => [k, Buffer.from(v, 'base64')]));
try { rmSync(work, { recursive: true, force: true }); } catch { /* Edge may still hold its profile */ }

/** An .ico with PNG images. */
function ico(prefix, sizes) {
  const head = Buffer.alloc(6 + 16 * sizes.length);
  head.writeUInt16LE(1, 2); head.writeUInt16LE(sizes.length, 4);
  let offset = head.length;
  sizes.forEach((s, i) => {
    const at = 6 + 16 * i, data = png[prefix + s];
    head[at] = head[at + 1] = s % 256;
    head.writeUInt16LE(1, at + 4); head.writeUInt16LE(32, at + 6);
    head.writeUInt32LE(data.length, at + 8); head.writeUInt32LE(offset, at + 12);
    offset += data.length;
  });
  return Buffer.concat([head, ...sizes.map((s) => png[prefix + s])]);
}

const assets = process.argv[2] ?? 'src/Cadence.App/Assets';
for (const key of Object.keys(jobs).filter((k) => k.endsWith('.png'))) writeFileSync(join(assets, key), png[key]);
writeFileSync(join(assets, 'AppIcon.ico'), ico('ico', icoSizes));
writeFileSync(join(assets, 'TrayRunning.ico'), ico('tray', traySizes));
for (const [file, key] of Object.entries(installer)) writeFileSync(join('installer', file), png[key]);
mkdirSync('docs/images', { recursive: true });
for (const name of Object.keys(themes)) writeFileSync(`docs/images/logo-${name}.svg`, large(name));
