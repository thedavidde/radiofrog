// Kleine Hilfen für die Oberfläche.
export const $ = (s, root = document) => root.querySelector(s);
export const $$ = (s, root = document) => [...root.querySelectorAll(s)];
export const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
export function el(html) { const t = document.createElement('template'); t.innerHTML = html.trim(); return t.content.firstElementChild; }

export const TYPES = { music: 'Musik', jingle: 'Jingle', ad: 'Werbung', news: 'Nachrichten', voice: 'Wort', other: 'Sonstiges' };

/** m:ss (über 1 h: h:mm:ss) */
export function fmt(sec, round = true) {
  sec = Math.max(0, round ? Math.round(sec || 0) : Math.floor(sec || 0));
  const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60), s = sec % 60;
  return h ? `${h}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}` : `${m}:${String(s).padStart(2, '0')}`;
}
/** m:ss.z (Zehntel) – für Countdowns */
export function fmtLong(sec) {
  sec = Math.max(0, sec || 0);
  const m = Math.floor(sec / 60), s = Math.floor(sec % 60), z = Math.floor((sec * 10) % 10);
  return `${m}:${String(s).padStart(2, '0')}.${z}`;
}

export function toast(text, kind = 'info') {
  // Fehler werden sofort vorgelesen (alert), Hinweise höflich (status)
  const t = el(`<div class="toast ${kind}" role="${kind === 'error' ? 'alert' : 'status'}">${esc(text)}</div>`);
  document.getElementById('toasts').appendChild(t);
  setTimeout(() => t.remove(), kind === 'error' ? 8000 : 4000);
}

let menuReturn = null;
export function closePopups(restore) {
  let was = false;
  for (const p of $$('.popup')) { if (!p.hidden) was = true; p.hidden = true; }
  if (was && restore && menuReturn && document.contains(menuReturn)) menuReturn.focus();
  if (was) menuReturn = null;
}
document.addEventListener('mousedown', (e) => { if (!e.target.closest('.popup')) closePopups(); });
document.addEventListener('keydown', (e) => {
  const m = $('#ctx');
  if (m.hidden) return;
  // Menü per Tastatur: Pfeile, Pos1/Ende, Esc schließt und kehrt zurück
  const items = $$('button', m);
  const i = items.indexOf(document.activeElement);
  if (e.key === 'Escape' || e.key === 'Tab') { e.preventDefault(); e.stopPropagation(); closePopups(true); }
  else if (e.key === 'ArrowDown') { e.preventDefault(); e.stopPropagation(); items[(i + 1) % items.length].focus(); }
  else if (e.key === 'ArrowUp') { e.preventDefault(); e.stopPropagation(); items[(i - 1 + items.length) % items.length].focus(); }
  else if (e.key === 'Home') { e.preventDefault(); items[0].focus(); }
  else if (e.key === 'End') { e.preventDefault(); items[items.length - 1].focus(); }
  else if (e.key === ' ' || e.key === 'Enter') { e.stopPropagation(); }
}, true);
window.addEventListener('blur', () => closePopups());

/** Kontextmenü: items = [label, fn, cls?, kbd?] | '-' */
export function menu(x, y, items, returnTo) {
  const m = $('#ctx');
  menuReturn = returnTo || document.activeElement;
  m.setAttribute('aria-label', 'Aktionen');
  m.innerHTML = items.map((it, i) => it === '-' ? '<hr role="separator">' : `<button role="menuitem" tabindex="-1" data-i="${i}" class="${it[2] || ''}"${it[3] ? ` aria-keyshortcuts="${esc(it[3])}"` : ''}>${esc(it[0])}${it[3] ? `<kbd aria-hidden="true">${esc(it[3])}</kbd>` : ''}</button>`).join('');
  m.hidden = false;
  const r = m.getBoundingClientRect();
  m.style.left = Math.max(4, Math.min(x, innerWidth - r.width - 4)) + 'px';
  m.style.top = Math.max(4, Math.min(y, innerHeight - r.height - 4)) + 'px';
  m.onclick = (e) => { const b = e.target.closest('[data-i]'); if (!b) return; closePopups(true); items[+b.dataset.i][1](); };
  m.querySelector('button')?.focus();
}

export function dialog(html, cls = '') {
  const d = $('#dlg');
  if (d.open) d.close();
  d.className = cls;
  d.innerHTML = html;
  // Dialogname für Screenreader = Überschrift
  const h = d.querySelector('.d-head h3');
  if (h) { if (!h.id) h.id = 'dlg-title'; d.setAttribute('aria-labelledby', h.id); } else d.removeAttribute('aria-labelledby');
  // scrollbarer Inhalt muss per Tastatur erreichbar sein
  d.querySelectorAll('.d-body').forEach((b) => { if (!b.querySelector('input, select, textarea, button')) b.tabIndex = 0; });
  d.showModal();
  d.querySelectorAll('[data-close]').forEach((b) => b.addEventListener('click', () => d.close()));
  return d;
}
export function closeDialog() { const d = $('#dlg'); if (d.open) d.close(); }
