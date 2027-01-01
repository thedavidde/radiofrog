// Barrierefreiheit: Ansagen für Screenreader, Status-Abfragen per Tastenkürzel, Bereichswechsel (F6).
import {isDesktop,send} from './bridge.js';
import { $, $$, esc, fmt, dialog, TYPES } from './ui.js';

const live = { polite: null, alert: null };
function region(kind) {
  if (!live[kind]) {
    const d = document.createElement('div');
    d.className = 'sr-only';
    d.setAttribute('aria-live', kind === 'alert' ? 'assertive' : 'polite');
    d.setAttribute('aria-atomic', 'true');
    if (kind === 'alert') d.setAttribute('role', 'alert');
    document.body.appendChild(d);
    live[kind] = d;
  }
  return live[kind];
}

/** Text vom Screenreader vorlesen lassen (ohne den Fokus zu verschieben). */
export function announce(text, urgent = false) {
  if (!text) return;
  if(isDesktop){send({type:'a11y.status',text,urgent});return;}
  const r = region(urgent ? 'alert' : 'polite');
  r.textContent = '';
  // kurz leeren, damit derselbe Text erneut gelesen wird
  setTimeout(() => { r.textContent = text; }, 40);
}

/** Zeit sprechbar: „3 Minuten 1 Sekunde“ statt „3:01“ (Screenreader lesen „3:01“ oft als Uhrzeit). */
export function sayTime(sec) {
  sec = Math.max(0, Math.round(sec || 0));
  const m = Math.floor(sec / 60), s = sec % 60;
  const parts = [];
  if (m) parts.push(m === 1 ? '1 Minute' : m + ' Minuten');
  if (s || !m) parts.push(s === 1 ? '1 Sekunde' : s + ' Sekunden');
  return parts.join(' ');
}

const who = (t) => t ? (t.artist ? `${t.title} von ${t.artist}` : t.title) : 'kein Titel';
const STATE = { empty: 'leer', loaded: 'bereit', playing: 'läuft', paused: 'pausiert', stopping: 'blendet aus', ended: 'zu Ende', error: 'Fehler' };

function playerInfo(S, name) {
  const pd = S.tick?.players.find((p) => p.name === name);
  const t = S.full?.players.find((p) => p.name === name)?.t;
  if (!pd) return '';
  let s = `Player ${name} ${STATE[pd.state] || pd.state}`;
  if (pd.pfl) s += ', im Vorhören';
  if (!t) return s + '.';
  s += `: ${who(t)}`;
  if (t.type !== 'music') s += ` (${TYPES[t.type] || t.type})`;
  const playing = pd.state === 'playing' || pd.state === 'stopping' || pd.state === 'paused';
  if (playing) {
    s += `. Noch ${sayTime(t.cueOut - pd.pos)}`;
    if (t.intro > 0 && pd.pos < t.intro) s += `, Intro noch ${sayTime(t.intro - pd.pos)}`;
  } else s += `. Länge ${sayTime(t.len)}`;
  if (pd.next) s += '. Ist als Nächstes dran';
  return s + '.';
}

/** Antworten für die Status-Tasten (Alt+…). */
export const STATUS = {
  '1': (S) => playerInfo(S, 'A'),
  '2': (S) => playerInfo(S, 'B'),
  R: (S) => {
    const on = (S.tick?.players || []).filter((p) => p.state === 'playing' || p.state === 'stopping');
    if (!on.length) return 'Kein Player läuft.';
    return on.map((pd) => { const t = S.full.players.find((p) => p.name === pd.name)?.t; return t ? `Player ${pd.name}: noch ${sayTime(t.cueOut - pd.pos)}` : ''; }).join('. ') + '.';
  },
  N: (S) => {
    const pd = S.tick?.players.find((p) => p.next);
    if (!pd) return 'Kein nächster Titel geladen.';
    const t = S.full.players.find((p) => p.name === pd.name)?.t;
    return `Als Nächstes auf Player ${pd.name}: ${who(t)}, ${sayTime(t?.air || t?.len)}.`;
  },
  E: (S) => {
    const open = (S.full?.playlist || []).filter((i) => i.state === 'pending' || i.state === 'loaded');
    if (!open.length) return 'Keine offenen Titel in der Playlist.';
    const total = open.reduce((s, i) => s + (i.t.air || 0), 0);
    const last = open[open.length - 1];
    const start = S.tick?.schedule?.[last.id];
    let end = '';
    if (start) { const [h, m, s] = start.split(':').map(Number); const d = new Date(); d.setHours(h, m, s + Math.round(last.t.air || 0)); end = `, Ende um ${d.getHours()} Uhr ${d.getMinutes()}`; }
    return `${open.length} offene Titel, zusammen ${sayTime(total)}${end}.`;
  },
  M: (S) => {
    const ins = S.tick?.inputs || [];
    const on = ins.filter((i) => i.on).map((i) => i.name);
    const missing = ins.filter((i) => i.on && !i.connected).map((i) => i.name);
    let s = on.length ? `An: ${on.join(', ')}.` : 'Alle Mikrofone aus.';
    if (missing.length) s += ` Ohne Gerät: ${missing.join(', ')}.`;
    if ((S.tick?.duck ?? 0) < -0.5) s += ` Musik abgesenkt um ${Math.round(-S.tick.duck)} dB.`;
    return s;
  },
  S: (S) => {
    const t = S.tick;
    if (!t) return '';
    const st = t.streams.length ? t.streams.map((s) => `Stream ${s.name}: ${s.status === 'online' ? 'verbunden seit ' + s.since : s.running ? s.status : 'aus'}${s.error && s.status !== 'online' ? ', Fehler: ' + s.error : ''}`).join('. ') : 'Kein Stream eingerichtet';
    const rec = t.rec.on ? `Aufnahme läuft seit ${sayTime(t.rec.secs)}` : 'Keine Aufnahme';
    return `${st}. ${rec}. Automation ${t.automation ? 'an' : 'aus'}.`;
  },
  W: (S) => {
    const a = S.tick?.ad;
    if (!a || !a.enabled) return 'Werbe-Erinnerung ist aus.';
    const t = { off: 'Nicht live, Werbung zählt erst mit verbundenem Stream.', allowed: `Werbung möglich, noch ${sayTime(a.remain)} in dieser halben Stunde.`, due: `Werbung fällig, noch ${sayTime(a.remain)}.`, urgent: `Werbung jetzt senden, nur noch ${sayTime(a.remain)}.`, armed: 'Werbung für den nächsten Titelwechsel vorgemerkt.', done: `Werbung in dieser halben Stunde erledigt, um ${a.last}.`, blocked: `Nächste Werbung erst in ${sayTime(a.allowedIn)} erlaubt.` }[a.state];
    return t + (a.missed ? ` Heute verpasst: ${a.missed}.` : '');
  },
  U: () => { const d = new Date(); return `${d.getHours()} Uhr ${d.getMinutes()}, ${d.getSeconds()} Sekunden.`; },
  V: (S) => {
    const t = S.tick;
    if (!t) return '';
    const db = (lr) => Math.round(Math.max(lr[0], lr[1]));
    const m = t.meters;
    const lvl = (v) => (v < -59 ? 'still' : v + ' dB');
    return `Summe ${lvl(db(m.master))}. Player A ${lvl(db(m.A))}, Player B ${lvl(db(m.B))}, Carts ${lvl(db(m.carts))}. ` +
      t.inputs.map((i, k) => `${i.name} ${i.on ? 'an' : 'aus'} ${lvl(db(m.inputs[k]))}`).join(', ') + '.';
  },
};

export const STATUS_HELP = [
  ['Alt+1 / Alt+2', 'Zustand von Player A / B vorlesen'],
  ['Alt+R', 'Restzeit der laufenden Titel'],
  ['Alt+N', 'Welcher Titel als Nächstes kommt'],
  ['Alt+E', 'Offene Titel und Ende der Playlist'],
  ['Alt+M', 'Welche Mikrofone an sind'],
  ['Alt+S', 'Stream, Aufnahme und Automation'],
  ['Alt+V', 'Pegel (Summe, Player, Mikros)'],
  ['Alt+W', 'Werbung: fällig, vorgemerkt oder erledigt'],
  ['Alt+U', 'Uhrzeit'],
  ['Alt+P / Alt+C / Alt+B / Alt+X', 'Zur Playlist / Cartwall / Bibliothek-Suche / zum Mischpult springen'],
  ['Strg+F6 / Strg+Umschalt+F6', 'Nächster / vorheriger Bereich (F6 allein, wenn nicht als Talkover belegt)'],
  ['Strg+F1', 'Diese Hilfe'],
];

// ── Bereiche ──
const AREAS = [
  ['#pl-list', 'Playlist'],
  ['#players', 'Player'],
  ['#cart-grid', 'Cartwall'],
  ['#lib-q', 'Bibliothek'],
  ['#mixer', 'Mischpult'],
  ['#top', 'Kopfleiste'],
];
export function focusArea(sel) {
  const el = $(sel);
  if (!el) return;
  let target = el;
  if (sel === '#cart-grid') target = el.querySelector('[tabindex="0"]') || el.firstElementChild;
  else if (sel === '#players' || sel === '#mixer' || sel === '#top') target = el.querySelector('button:not([disabled]), [role="slider"]');
  target?.focus();
}
export function cycleArea(back) {
  const cur = AREAS.findIndex(([s]) => $(s)?.contains(document.activeElement) || ($(s)?.closest('.pane, #players, #mixer, #top') || { contains: () => false }).contains(document.activeElement));
  let i = cur < 0 ? 0 : (cur + (back ? AREAS.length - 1 : 1)) % AREAS.length;
  for (let k = 0; k < AREAS.length; k++, i = (i + (back ? AREAS.length - 1 : 1)) % AREAS.length) {
    const el = $(AREAS[i][0]);
    if (el && el.offsetParent !== null) { focusArea(AREAS[i][0]); announce(AREAS[i][1]); return; }
  }
}

export function showKeyHelp(keys) {
  const row = (k, v) => `<tr><th scope="row">${esc(k)}</th><td>${esc(v)}</td></tr>`;
  const name = (k) => (k === 'Space' ? 'Leertaste' : k === 'Escape' ? 'Esc' : k.replace('Ctrl+', 'Strg+'));
  dialog(`<div class="d-head"><h3 id="kh-title">Tastaturbedienung</h3></div>
    <div class="d-body">
      <h4>Sendung</h4>
      <table class="map"><tbody>${Object.entries(keys || {}).map(([k, v]) => row(name(k), v)).join('')}</tbody></table>
      <h4>Vorlesen und Springen</h4>
      <table class="map"><tbody>${STATUS_HELP.map(([k, v]) => row(k, v)).join('')}</tbody></table>
      <h4>In Listen</h4>
      <table class="map"><tbody>
        ${row('Pfeil hoch/runter, Pos1, Ende', 'Eintrag wählen')}
        ${row('Umschalt+Pfeil', 'Auswahl erweitern')}
        ${row('Strg+Pfeil hoch/runter', 'Playlist-Eintrag verschieben')}
        ${row('Eingabe', 'Playlist: als Nächstes laden · Bibliothek: anhängen')}
        ${row('Umschalt+Eingabe', 'Bibliothek: als Nächstes einfügen')}
        ${row('F2', 'Playlist-Eintrag bearbeiten (Cue-Punkte)')}
        ${row('Entf', 'Playlist-Einträge entfernen')}
        ${row('Kontextmenü-Taste / Umschalt+F10', 'Alle Aktionen für den Eintrag')}
        ${row('Cartwall: Pfeiltasten, Eingabe', 'Taste wählen, Cart starten/stoppen')}
        ${row('Fader: Pfeil hoch/runter (mit Umschalt größer)', 'Lautstärke ändern')}
      </tbody></table>
      <p class="hint">Die Sendungstasten lassen sich unter Systemsteuerung → Tastatur ändern.</p>
    </div><div class="d-foot"><button class="btn primary" data-close>Schließen</button></div>`, 'small');
  $('#dlg').setAttribute('aria-labelledby', 'kh-title');
}

// ── Ansagen bei Zustandsänderungen ──
let prev = null;
const warned = new Map(); // Player → bereits angesagte Restzeit-Schwellen
export function watch(S) {
  const t = S.tick, f = S.full;
  if (!t || !f) return;
  const cfg = f.settings.announce || { on: true, remain1: 30, remain2: 10 };
  if (!prev) { prev = t; return; }
  if (cfg.on) {
    const say = [];
    let urgent = false;
    for (const pd of t.players) {
      const was = prev.players.find((p) => p.name === pd.name);
      const tr = f.players.find((p) => p.name === pd.name)?.t;
      if (!was) continue;
      if (was.state !== pd.state) {
        if (!isDesktop && pd.state === 'playing' && was.state !== 'paused') say.push(`Player ${pd.name} läuft: ${who(tr)}`);
        else if (pd.state === 'playing' && was.state === 'paused') say.push(`Player ${pd.name} weiter`);
        else if (pd.state === 'paused') say.push(`Player ${pd.name} Pause`);
        else if (pd.state === 'error') { say.push(`Player ${pd.name} Fehler: ${pd.error || ''}`); urgent = true; }
      }
      if (pd.pfl !== was.pfl) say.push(`Vorhören ${pd.name} ${pd.pfl ? 'an' : 'aus'}`);
      // Intro: kurz vor dem Gesang ansagen
      if (pd.state === 'playing' && tr && tr.intro > 0 && was.state === 'playing') {
        const l0 = tr.intro - was.pos, l1 = tr.intro - pd.pos;
        if (l0 > 5 && l1 <= 5 && l1 > 4) say.push(`Intro noch 5 Sekunden`);
      }
      // Restzeit-Warnung (nur für den zuletzt gestarteten laufenden Titel)
      if (pd.state === 'playing' && tr) {
        const remain = tr.cueOut - pd.pos;
        const key = pd.name + ':' + pd.item;
        const done = warned.get(key) || new Set();
        for (const th of [cfg.remain1, cfg.remain2]) {
          if (th > 0 && remain <= th && remain > th - 2 && !done.has(th)) { done.add(th); say.push(`Noch ${sayTime(th)} auf Player ${pd.name}`); }
        }
        warned.set(key, done);
      }
    }
    t.inputs.forEach((i, k) => { const w = prev.inputs[k]; if (w && w.on !== i.on) say.push(`${i.name} ${i.on ? 'an' : 'aus'}`); });
    if (prev.automation !== t.automation) say.push(t.automation ? 'Automation an' : 'Assist-Betrieb, Automation aus');
    if (prev.talkover !== t.talkover) say.push(`Talkover ${t.talkover ? 'an' : 'aus'}`);
    if (prev.carts.page !== t.carts.page) say.push(`Cart-Seite ${f.cartPages[t.carts.page]?.name || t.carts.page + 1}`);
    if (prev.carts.mode !== t.carts.mode) say.push(t.carts.mode === 'pfl' ? 'Carts nur im Vorhören' : 'Carts auf Sendung');
    for (const s of t.streams) {
      const w = prev.streams.find((x) => x.id === s.id);
      if (!w) continue;
      if (w.status !== 'online' && s.status === 'online') say.push(`Stream ${s.name} verbunden`);
      if (w.status === 'online' && s.status !== 'online') { say.push(`Achtung: Stream ${s.name} getrennt${s.error ? ': ' + s.error : ''}`); urgent = true; }
    }
    if (t.ad && prev.ad && t.ad.state !== prev.ad.state) {
      const a = t.ad;
      if (a.state === 'due') say.push(`Werbung fällig, noch ${sayTime(a.remain)} in dieser halben Stunde`);
      if (a.state === 'urgent') { say.push(`Achtung: Werbung jetzt senden, noch ${sayTime(a.remain)}`); urgent = true; }
      if (a.state === 'armed') say.push('Werbung für den nächsten Titelwechsel vorgemerkt');
      if (a.state === 'done' && prev.ad.state !== 'off') say.push('Werbung erledigt');
    }
    if (prev.rec.on !== t.rec.on) say.push(t.rec.on ? 'Aufnahme läuft' : 'Aufnahme beendet');
    if (prev.midi.connected !== t.midi.connected) say.push(t.midi.connected ? 'MIDI-Controller verbunden' : 'MIDI-Controller getrennt');
    if (say.length) announce(say.join('. ') + '.', urgent);
  }
  prev = t;
}
