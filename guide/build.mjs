// Baut guide/Radiofrog-Anleitung.pdf (guide.html) und Radiofrog-Manual-EN.pdf (guide.en.html). Aufruf: node guide/build.mjs [version] (braucht puppeteer-core und Chromium)
import puppeteer from 'puppeteer-core';
import path from 'path';
import { fileURLToPath } from 'url';
import fs from 'fs';
const DIR = path.dirname(fileURLToPath(import.meta.url));
const m = await import('../src/web/js/changelog.js');
const version = process.argv[2] || m.APP_VERSION;
const icon = 'data:image/png;base64,' + fs.readFileSync(`${DIR}/../src/Assets/icon-256.png`).toString('base64');
// nummerierte Marken fürs Übersichtsbild (Lage aus guide/shots.mjs)
const { W, H, areas } = JSON.parse(fs.readFileSync(`${DIR}/img/areas.json`, 'utf8'));
const order = ['top', 'players', 'playlist', 'cartwall', 'browser', 'mixer'];
const markers = order.map((k, i) => {
  const a = areas[k];
  const x = ((a.x + 22) / W) * 100, y = ((a.y + (k === 'top' ? a.height / 2 : 22)) / H) * 100;
  return `<span class="n" style="left:${x.toFixed(2)}%;top:${y.toFixed(2)}%">${i + 1}</span>`;
}).join('');
const editions = [
  { src: 'guide.html', out: 'Radiofrog-Anleitung.pdf', locale: 'de-DE', footer: 'Live auf laut.fm' },
  { src: 'guide.en.html', out: 'Radiofrog-Manual-EN.pdf', locale: 'en-GB', footer: 'Live on laut.fm' },
];
const b = await puppeteer.launch({ executablePath: process.env.CHROMIUM || '/usr/bin/chromium', headless: 'new', args: ['--no-sandbox', '--allow-file-access-from-files'] });
for (const e of editions) {
const date = new Date().toLocaleDateString(e.locale, { day: 'numeric', month: 'long', year: 'numeric' });
let html = fs.readFileSync(`${DIR}/${e.src}`, 'utf8')
  .replaceAll('{{ICON}}', icon).replaceAll('{{VERSION}}', version).replaceAll('{{DATE}}', date).replace('{{MARKERS}}', markers);
fs.writeFileSync(`${DIR}/.build.html`, html);
const p = await b.newPage();
await p.goto(`file://${DIR}/.build.html`, { waitUntil: 'networkidle0' });
await p.evaluate(() => document.fonts.ready);
await p.pdf({
  path: `${DIR}/${e.out}`, format: 'A4', printBackground: true, preferCSSPageSize: true,
  displayHeaderFooter: true, headerTemplate: '<span></span>',
  footerTemplate: `<div style="width:100%;font:8px Roboto,sans-serif;color:#7a8190;padding:0 17mm;display:flex;justify-content:space-between"><span>Radiofrog ${version} · ${e.footer}</span><span class="pageNumber"></span></div>`,
});
await p.close();
fs.unlinkSync(`${DIR}/.build.html`);
console.log(`${e.out}: ${(fs.statSync(`${DIR}/${e.out}`).size / 1048576).toFixed(1)} MB`);
}
await b.close();
