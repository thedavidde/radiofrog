import {hotkeyCommand} from './hotkeys.js';
// Radiofrog – Oberfläche. Zustand kommt als „full“ (bei Änderungen) und „tick“ (20× pro Sekunde) aus der Engine.
import { send, on, cmd, start, request, isDesktop, isRemote } from './bridge.js';
import { initRemote } from './remote.js';
import { openSettings } from './settings.js';
import { fmt, fmtLong, esc, $, $$, el, toast, menu, closePopups, dialog, closeDialog, TYPES } from './ui.js';
import { announce, sayTime, STATUS, cycleArea, focusArea, showKeyHelp, watch } from './a11y.js';
import { startTour } from './tour.js';

const S = { full: null, tick: null, settings: null, sel: new Set(), lastSel: null, waves: new Map(), dragging: null, peaks: {} };
window.__radiofrog = S; // für Tests

// ══════════════ Theme ══════════════
function applyTheme(t) {
  const root = document.documentElement;
  if (t) {
    root.classList.toggle('light', !t.dark);
    if (t.accent) { root.style.setProperty('--accent', t.accent); root.style.setProperty('--accent-fg', t.accentText || '#fff'); }
  } else {
    root.classList.toggle('light', matchMedia('(prefers-color-scheme: light)').matches);
  }
}
window.__radiofrogApplyTheme = applyTheme;
if (isDesktop) document.documentElement.classList.add('desktop');
if (window.__radiofrogHost?.screenReader) document.documentElement.classList.add('solid', 'sr');
applyTheme(window.__radiofrogTheme);

// ══════════════ Kopfleiste ══════════════
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-cmd]');
  if (b && !b.closest('dialog')) { cmd(b.dataset.cmd); return; }
  const a = e.target.closest('[data-act]');
  if (a && !a.closest('dialog')) send({ type: a.dataset.act });
});

function renderTop(t) {
  $('#clock').textContent = t.now;
  $('#onair').classList.toggle('on', t.onAir);
  setAttr($('#onair'), 'aria-label', t.onAir ? 'On Air: Mikrofon offen' : 'On Air: aus');
  $('#mode-auto').classList.toggle('on', t.automation);
  $('#mode-assist').classList.toggle('on', !t.automation);
  setAttr($('#mode-auto'), 'aria-pressed', String(t.automation));
  setAttr($('#mode-assist'), 'aria-pressed', String(!t.automation));
  $('#btn-talk').classList.toggle('on', t.talkover);
  setAttr($('#btn-talk'), 'aria-pressed', String(t.talkover));
  const rec = $('#rec');
  rec.classList.toggle('on', t.rec.on);
  setAttr(rec, 'aria-pressed', String(t.rec.on));
  setAttr(rec, 'aria-label', t.rec.on ? 'Aufnahme läuft, beenden' : 'Aufnahme starten');
  rec.textContent = t.rec.on ? '● REC ' + fmt(t.rec.secs, false) : '● REC';
  rec.title = t.rec.on ? 'Aufnahme läuft: ' + (t.rec.file || '') : (t.rec.error ? 'Aufnahme-Fehler: ' + t.rec.error : 'Sendung mitschneiden');
  const chips = $('#stream-chips');
  const html = t.streams.map((s) => {
    const cls = s.status === 'online' ? 'ok' : s.running ? (s.error ? 'err' : 'wait') : '';
    const label = s.status === 'online' ? `${esc(s.name)} · ${s.kbps}k` : s.running ? esc(s.name) + ' · ' + esc(s.status) : esc(s.name);
    const title = s.status === 'online' ? `Sendet seit ${s.since} (${s.format.toUpperCase()} ${s.kbps} kbit/s, ${Math.round(s.kb / 1024)} MB). Klicken zum Beenden.` : (s.error ? 'Fehler: ' + s.error + '. ' : '') + (s.running ? 'Klicken zum Beenden.' : 'Klicken zum Verbinden.');
    const aria = `Stream ${s.name}: ${s.status === 'online' ? 'verbunden, klicken zum Beenden' : s.running ? s.status + (s.error ? ', Fehler ' + s.error : '') + ', klicken zum Beenden' : 'aus, klicken zum Verbinden'}`;
    return `<button class="chip ${cls}" data-stream="${esc(s.id)}" title="${esc(title)}" aria-label="${esc(aria)}"><i aria-hidden="true"></i>${label}</button>`;
  }).join('') || '<button class="chip" data-open-settings="stream" title="Stream einrichten"><i></i>Kein Stream</button>';
  if (S.chipsHtml !== html) {
    S.chipsHtml = html;
    const focused = document.activeElement?.closest?.('#stream-chips [data-stream]')?.dataset.stream;
    chips.innerHTML = html;
    if (focused) chips.querySelector(`[data-stream="${CSS.escape(focused)}"]`)?.focus();
  }
  const mc = $('#midi-chip');
  mc.className = 'chip' + (t.midi.connected ? ' ok' : '');
  const mtxt = '<i></i>' + (t.midi.connected ? 'MIDI' : 'MIDI aus');
  if (mc.innerHTML !== mtxt) mc.innerHTML = mtxt;
  mc.title = t.midi.status;
  setAttr(mc, 'aria-label', 'MIDI-Controller: ' + (t.midi.connected ? t.midi.status : 'nicht verbunden') + '. Einstellungen öffnen');
  renderAd(t);
  const nb = $('#btn-news');
  nb.hidden=!t.lautfmActive;
  nb.classList.toggle('busy', !!t.news.loading);
  setAttr(nb, 'aria-busy', String(!!t.news.loading));
  nb.title = t.news.configured ? `laut.fm-${['', 'Nachrichten + Wetter', 'Nachrichten', 'Wetter'][t.news.kind]} einplanen${t.news.status ? ' · ' + t.news.status : ''}` : 'laut.fm-Nachrichten einrichten (Station + API-Schlüssel)';
  const cm = $('#cart-mode');
  cm.hidden = t.carts.mode !== 'pfl';
  $('#cartwall').classList.toggle('pfl', t.carts.mode === 'pfl');
}
$('#stream-chips').addEventListener('click', (e) => {
  const b = e.target.closest('[data-stream]');
  if (b) {
    const s = S.tick?.streams.find((x) => x.id === b.dataset.stream);
    if (s?.running && s.status === 'online' && !confirmInline(b, 'Stream wirklich beenden?')) return;
    send({ type: 'stream.toggle', id: b.dataset.stream });
  }
  const o = e.target.closest('[data-open-settings]');
  if (o) openSettings(S, o.dataset.openSettings);
});
$('#midi-chip').addEventListener('click', () => openSettings(S, 'midi'));

/**
 * Zweiter Klick innerhalb von 3 s bestätigt (ohne Dialog, damit es auf Sendung schnell geht).
 * Der Zustand liegt NICHT am Knopf: die Stream-Knöpfe werden laufend neu gezeichnet – ein Merker am Element
 * (früher data-armed) ging dabei verloren und löste sogar selbst das Neuzeichnen aus → Beenden ging nie.
 */
const armed = new Map();
function confirmInline(btn, text) {
  const key = btn.dataset.stream || btn.dataset.encToggle || btn.id || btn.textContent;
  const t = armed.get(key);
  if (t && Date.now() - t < 3000) { armed.delete(key); return true; }
  armed.set(key, Date.now());
  toast(text + ' Zum Bestätigen noch einmal klicken.', 'warn');
  return false;
}

// ══════════════ laut.fm: Werbung und Nachrichten ══════════════
function renderAd(t) {
  const b = $('#btn-ad');
  const a = t.ad;
  b.hidden = !a.enabled;
  if (!a.enabled) return;
  const mmss = (s) => fmt(Math.max(0, s));
  const until = (s) => { const d = new Date(Date.now() + s * 1000); return d.toTimeString().slice(0, 5); };
  const txt = {
    off: 'Werbung', allowed: `Werbung · bis ${until(a.remain)}`, due: `Werbung fällig · ${mmss(a.remain)}`, urgent: `Werbung jetzt! ${mmss(a.remain)}`,
    armed: 'Werbung vorgemerkt', done: `✓ Werbung · ${a.last}`, blocked: `Werbung ab ${until(a.allowedIn)}`,
  }[a.state] || 'Werbung';
  b.className = 'btn ad ' + a.state;
  // schmales Fenster: kurze Fassung
  const short = innerWidth <= 1500 ? { allowed: 'Werbung', due: `Werbung ${mmss(a.remain)}`, urgent: `Werbung! ${mmss(a.remain)}`, armed: 'Werbung ✓…', done: `✓ ${a.last}`, blocked: `ab ${until(a.allowedIn)}` }[a.state] : null;
  setText(b, short || txt);
  const tip = {
    off: 'Nicht live – Werbung zählt nur, wenn ein Stream verbunden ist. Klick löst trotzdem aus.',
    allowed: 'Werbe-Trigger möglich. laut.fm verlangt einen pro halber Stunde (mindestens 15 Minuten Abstand). Klick löst jetzt aus.',
    due: `Werbung in dieser halben Stunde noch offen.${a.auto ? ' Radiofrog merkt sie für den nächsten Titelwechsel vor.' : ''} Klick löst jetzt aus.`,
    urgent: 'Nur noch wenige Minuten in dieser halben Stunde – jetzt Werbung auslösen!',
    armed: 'Bei laut.fm für den nächsten Titelwechsel vorgemerkt. Klick löst sofort aus.',
    done: `Werbung in dieser halben Stunde gelaufen (${a.last}).`,
    blocked: `Zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter: ${a.last}).`,
  }[a.state] || '';
  b.title = tip + (a.missed ? ` Heute verpasst: ${a.missed}.` : '');
  setAttr(b, 'aria-label', `${txt.replace('✓', 'erledigt,')}. ${tip}`);
}
$('#btn-ad').addEventListener('click', (e) => {
  const a = S.tick?.ad;
  if (a?.state === 'blocked') { toast(`Zu früh: zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter ${a.last}).`, 'warn'); return; }
  if (a?.state === 'done' && !confirmInline(e.currentTarget, 'Werbung lief in dieser halben Stunde schon.')) return;
  cmd('ADBREAK');
});
$('#btn-news').addEventListener('click', (e) => {
  if (!S.tick?.news.configured) { openSettings(S, 'lautfm'); return; }
  const r = e.currentTarget.getBoundingClientRect();
  menu(r.left, r.bottom + 4, [
    ['Nachrichten + Wetter als Nächstes', () => cmd('NEWS 1 NEXT')],
    ['Nachrichten + Wetter sofort', () => cmd('NEWS 1 NOW')],
    '-',
    ['Nur Nachrichten als Nächstes', () => cmd('NEWS 2 NEXT')],
    ['Nur Wetter als Nächstes', () => cmd('NEWS 3 NEXT')],
    '-',
    ['laut.fm-Einstellungen …', () => openSettings(S, 'lautfm')],
  ], e.currentTarget);
});

function setAttr(node, k, v) { if (node && node.getAttribute(k) !== v) node.setAttribute(k, v); }

// ══════════════ Player ══════════════
const playerEls = {};
function buildPlayers() {
  const wrap = $('#players');
  wrap.innerHTML = '';
  ['A', 'B'].forEach((name, i) => {
    const n = i + 1;
    // Schnell wechselnde Anzeigen (Zeiten, Wellenform) sind für Screenreader ausgeblendet – Abfrage per Alt+${n}
    const p = el(`<section class="player" data-player="${name}" aria-labelledby="p-h-${name}">
      <div class="p-main">
      <h2 class="sr-only" id="p-h-${name}">Player ${name}</h2>
      <div class="p-head" aria-hidden="true"><span class="p-badge">${name}</span><span class="p-state">Leer</span><span class="p-next" hidden>als Nächstes</span><span class="spacer"></span><span class="type" hidden></span></div>
      <p class="sr-only p-sr"></p>
      <div aria-hidden="true"><div class="p-title">–</div><div class="p-artist"></div></div>
      <div class="p-times" aria-hidden="true"><span class="p-remain">0:00.0</span><span class="p-sub"><span class="p-elapsed"></span><span class="p-intro"></span></span></div>
      <div class="p-wave" aria-hidden="true" title="Klicken: Position setzen (nur wenn der Player nicht läuft; mit Umschalt auch auf Sendung)"><canvas></canvas></div>
      <div class="p-err" role="alert" hidden></div>
      <div class="p-btns">
        <button class="btn start" data-cmd="PLAYER 1-${n} START" title="Start (F${n})" aria-label="Player ${name} starten" aria-keyshortcuts="F${n}"><span aria-hidden="true">▶</span><span class="lbl"> Start</span></button>
        <button class="btn stop" data-cmd="PLAYER 1-${n} STOP" title="Stopp (F${n})" aria-label="Player ${name} stoppen"><span aria-hidden="true">■</span><span class="lbl"> Stopp</span></button>
        <button class="btn fade" data-cmd="PLAYER 1-${n} FADEOUT" title="Ausblenden (F${n + 6})" aria-label="Player ${name} ausblenden" aria-keyshortcuts="F${n + 6}"><span aria-hidden="true">◢</span><span class="lbl"> Ausblenden</span></button>
        <button class="btn icon" data-cmd="PLAYER 1-${n} PAUSE/RESUME" title="Pause" aria-label="Player ${name} Pause oder weiter">❚❚</button>
        <button class="btn pfl" data-cmd="PLAYER 1-${n} PFL ON/OFF" title="Vorhören (F${n + 2})" aria-label="Player ${name} vorhören" aria-pressed="false" aria-keyshortcuts="F${n + 2}">PFL</button>
        <button class="btn icon" data-cmd="PLAYER 1-${n} EJECT" title="Auswerfen" aria-label="Player ${name} auswerfen">⏏</button>
      </div></div>
      <div class="p-side strip" data-key="p${name}">
        <div class="s-body">
          <div class="fader" tabindex="0" role="slider" aria-label="Lautstärke Player ${name}" aria-orientation="vertical" aria-valuemin="0" aria-valuemax="100" data-cmd-prefix="PLAYER 1-${n} VOLUME" data-def="1" title="Lautstärke Player ${name} – Doppelklick: 0 dB"><div class="cap"></div></div>
          <div class="meter" aria-hidden="true"><i><b></b></i><i><b></b></i></div>
        </div>
        <div class="s-val num" aria-hidden="true">0 dB</div>
      </div></section>`);
    wrap.appendChild(p);
    playerEls[name] = p;
    setupFader(p.querySelector('.p-side .fader'));
    const wave = p.querySelector('.p-wave');
    wave.addEventListener('click', (e) => {
      const pd = S.tick?.players.find((x) => x.name === name);
      const t = playerTrack(name);
      if (!pd || !t) return;
      if ((pd.state === 'playing' || pd.state === 'stopping') && !e.shiftKey) { toast('Player läuft – zum Springen Umschalt gedrückt halten.', 'warn'); return; }
      const r = wave.getBoundingClientRect();
      send({ type: 'player.seek', player: name, pos: ((e.clientX - r.left) / r.width) * t.dur });
    });
    // Titel aus Bibliothek direkt auf einen Player ziehen → als Nächstes in die Playlist
    p.addEventListener('dragover', (e) => { e.preventDefault(); });
    p.addEventListener('drop', (e) => { e.preventDefault(); dropOnPlaylist(e, nextInsertIndex()); });
  });
}

function playerTrack(name) {
  return S.full?.players.find((x) => x.name === name)?.t || null;
}

function renderPlayers(t) {
  for (const pd of t.players) {
    const p = playerEls[pd.name];
    if (!p) continue;
    const tr = playerTrack(pd.name);
    const playing = pd.state === 'playing' || pd.state === 'stopping';
    const remain = tr ? Math.max(0, tr.cueOut - pd.pos) : 0;
    const ending = playing && remain < 10;
    p.classList.toggle('playing', playing && !ending);
    p.classList.toggle('ending', ending);
    p.classList.toggle('paused', pd.state === 'paused');
    p.classList.toggle('next', pd.next);
    const states = { empty: 'Leer', loaded: pd.pfl ? 'Vorhören' : 'Bereit', playing: 'Läuft', paused: 'Pause', stopping: 'Blendet aus', ended: 'Ende', error: 'Fehler' };
    p.querySelector('.p-state').textContent = states[pd.state] || pd.state;
    p.querySelector('.p-next').hidden = !pd.next || !t.automation && !pd.next;
    const ty = p.querySelector('.type');
    ty.hidden = !tr || tr.type === 'music';
    if (tr) { ty.className = 'type ' + tr.type; ty.textContent = TYPES[tr.type] || tr.type; }
    setText(p.querySelector('.p-title'), tr ? tr.title : '–');
    setText(p.querySelector('.p-artist'), tr ? tr.artist || '' : '');
    setText(p.querySelector('.p-remain'), tr ? '−' + fmtLong(remain) : '0:00.0');
    setText(p.querySelector('.p-elapsed'), tr ? `${fmt(Math.max(0, pd.pos - tr.cueIn))} / ${fmt(tr.len)}` : '');
    const intro = tr && tr.intro > 0 && pd.pos < tr.intro ? 'Intro ' + fmtLong(tr.intro - pd.pos) : (tr && t.automation && playing && tr.startNext < tr.cueOut && pd.pos < tr.startNext ? 'Nächster in ' + fmt(tr.startNext - pd.pos) : '');
    setText(p.querySelector('.p-intro'), intro);
    p.querySelector('.pfl').classList.toggle('on', pd.pfl);
    setAttr(p.querySelector('.pfl'), 'aria-pressed', String(pd.pfl));
    // Zusammenfassung für Screenreader – ändert sich nur bei Zustands-/Titelwechsel, nicht jede 50 ms
    setText(p.querySelector('.p-sr'), `${states[pd.state] || pd.state}${tr ? ': ' + tr.title + (tr.artist ? ' von ' + tr.artist : '') + ', ' + sayTime(tr.len) : ''}${pd.next ? ', als Nächstes dran' : ''}${pd.pfl ? ', im Vorhören' : ''}.`);
    const err = p.querySelector('.p-err');
    err.hidden = !pd.error; if (pd.error) err.textContent = pd.error;
    drawWave(p.querySelector('canvas'), tr, pd.pos, playing);
    // Fader + Pegel direkt im Player (gekoppelt mit dem Mischpult unten)
    const pf = p.querySelector('.p-side .fader');
    if (!pf.dataset.drag) setFader(pf, pd.fader);
    setMeter(p.querySelector('.p-side .meter'), 'p' + pd.name, t.meters[pd.name]);
  }
}

// ── Intro-Countdown groß über der Playlist ──
S.rampHidden = null;
function renderRamp(t) {
  const box = $('#ramp');
  if (!S.full?.settings.showRamp) { box.hidden = true; return; }
  // zuletzt gestarteter, laufender Player mit gesetztem Intro-Ende
  let best = null;
  for (const pd of t.players) {
    if (pd.state !== 'playing') continue;
    const tr = playerTrack(pd.name);
    if (!tr || !(tr.intro > 0) || pd.pos >= tr.intro) continue;
    if (!best || pd.pos < best.pd.pos) best = { pd, tr };
  }
  if (!best || S.rampHidden === best.pd.item) { box.hidden = true; return; }
  const left = best.tr.intro - best.pd.pos;
  const total = Math.max(0.1, best.tr.intro - best.tr.cueIn);
  box.hidden = false;
  box.classList.toggle('warn', left <= 10 && left > 3);
  box.classList.toggle('last', left <= 3);
  setText(box.querySelector('.r-time'), fmtLong(left));
  setText(box.querySelector('.r-title'), best.tr.artist ? `${best.tr.artist} – ${best.tr.title}` : best.tr.title);
  box.querySelector('.r-bar i').style.width = Math.max(0, Math.min(100, (1 - left / total) * 100)) + '%';
  box.dataset.item = best.pd.item;
}
$('#ramp').addEventListener('click', (e) => { S.rampHidden = e.currentTarget.dataset.item; e.currentTarget.hidden = true; });

function setText(node, text) { if (node.textContent !== text) node.textContent = text; }

function peaksFor(path) {
  if (!path) return null;
  const w = S.waves.get(path);
  if (w && w !== 'pending') return w;
  if (!w || (w === 'pending' && Math.random() < .01)) { S.waves.set(path, 'pending'); send({ type: 'wave', path }); }
  return null;
}
on('wave', (m) => {
  const bin = atob(m.peaks);
  const arr = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) arr[i] = bin.charCodeAt(i);
  S.waves.set(m.path, { peaks: arr, dur: m.dur });
});

const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
export function drawWave(canvas, tr, pos, playing, opts = {}) {
  const dpr = devicePixelRatio || 1;
  const w = canvas.clientWidth, h = canvas.clientHeight;
  if (!w || !h) return;
  if (canvas.width !== Math.round(w * dpr)) { canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr); }
  const c = canvas.getContext('2d');
  c.setTransform(dpr, 0, 0, dpr, 0, 0);
  c.clearRect(0, 0, w, h);
  if (!tr) return;
  const dur = tr.dur || 1;
  const x = (s) => (s / dur) * w;
  const wave = peaksFor(tr.path);
  const fg = css('--fg2'), played = css('--fg3');
  const px = x(pos || 0);
  if (wave) {
    const pk = wave.peaks;
    c.fillStyle = fg;
    for (let i = 0; i < w; i++) {
      const v = pk[Math.floor((i / w) * pk.length)] / 255;
      const bh = Math.max(1, v * (h - 4));
      c.fillStyle = i < px ? played : fg;
      c.fillRect(i, (h - bh) / 2, 1, bh);
    }
  } else {
    c.fillStyle = css('--line-strong');
    c.fillRect(0, h / 2 - 1, w, 2);
  }
  // Bereiche außerhalb Cue-In/Cue-Out abdunkeln
  c.fillStyle = 'rgba(0,0,0,.35)';
  c.fillRect(0, 0, x(tr.cueIn), h);
  c.fillRect(x(tr.cueOut), 0, w - x(tr.cueOut), h);
  const mark = (s, color) => { if (s > 0 && s < dur) { c.fillStyle = color; c.fillRect(Math.round(x(s)), 0, 2, h); } };
  mark(tr.cueIn, css('--go'));
  if (tr.intro > 0) mark(tr.intro, css('--t-voice'));
  if (tr.fadeOut > 0) mark(tr.fadeOut, css('--pfl'));
  if (tr.startNext < tr.cueOut) mark(tr.startNext, css('--t-ad'));
  mark(tr.cueOut, css('--onair'));
  if (pos != null) { c.fillStyle = css('--fg'); c.fillRect(Math.round(px), 0, 2, h); }
  if (opts.after) opts.after(c, x, w, h);
}

// ══════════════ Playlist ══════════════
let lastRotationWarnings="";
function renderPlaylist() {
  const list = $('#pl-list');
  const items = S.full.playlist;
  const warnings=items.filter(x=>x.rotationWarning), signature=JSON.stringify(warnings.map(x=>[x.id,x.rotationWarning]));
  if(signature!==lastRotationWarnings){const had=lastRotationWarnings&&lastRotationWarnings!=='[]';lastRotationWarnings=signature;let live=document.querySelector('#rotation-live');if(!live){live=document.createElement('div');live.id='rotation-live';live.className='sr-only';live.setAttribute('role','status');live.setAttribute('aria-live','polite');live.setAttribute('aria-atomic','true');document.body.append(live)}if(warnings.length||had)live.textContent=warnings.length?'laut.fm: '+warnings.length+' Titel mit Warnungen in der Playlist. Die Warnungen stehen am jeweiligen Titel.':'Bisherige laut.fm-Warnungen aufgehoben. Prüfung kann unvollständig sein.';}

  if (!items.length) {
    list.innerHTML = `<div class="empty"><b>Die Playlist ist leer</b>Titel aus der Bibliothek hierher ziehen, Dateien aus dem Explorer ablegen<br>oder „Aktionen → Dateien hinzufügen“ wählen.</div>`;
    $('#pl-info').textContent = '';
    return;
  }
  const scroll = list.scrollTop;
  if (!S.active || !items.some((i) => i.id === S.active)) S.active = (items.find((i) => i.state === 'pending' || i.state === 'loaded' || i.state === 'playing') || items[0]).id;
  const sched = S.tick?.schedule || {};
  const SR_STATE = { playing: 'läuft', loaded: 'geladen', played: 'gespielt', skipped: 'übersprungen', error: 'Fehler', pending: '' };
  list.innerHTML = items.map((it, i) => {
    const t = it.t;
    const mark = it.state === 'playing' ? '▶' : it.player || (it.state === 'error' ? '!' : '');
    const label = [`${i + 1}. ${t.title}`, t.artist ? 'von ' + t.artist : '', t.type !== 'music' ? TYPES[t.type] : '', sayTime(t.air || t.len),
      it.state === 'loaded' ? 'geladen auf Player ' + it.player : SR_STATE[it.state], sched[it.id] && it.state !== 'played' ? 'geplant ' + sched[it.id] : '',
      it.stopAfter ? 'Automation hält danach an' : '', it.error || '', it.rotationWarning ? 'laut.fm-Warnung: '+it.rotationWarning : '', it.rotationNote || ''].filter(Boolean).join(', ');
    return `<div class="pl-row ${it.state}${S.sel.has(it.id) ? ' sel' : ''}${it.id === S.active ? ' active' : ''}${it.rotationWarning ? ' rotation-conflict' : ''}" id="pl-${it.id}" role="option" aria-selected="${S.sel.has(it.id)}" aria-label="${esc(label)}" data-id="${it.id}" title="${esc([it.error,it.rotationWarning,it.rotationNote,t.path].filter(Boolean).join(' · '))}">
      <span class="pl-time">${it.state === 'played' ? esc(it.playedAt || '') : ''}</span>
      <span class="pl-mark">${mark}</span>
      <span class="pl-main"><div class="pl-title">${esc(t.title)}${it.stopAfter ? '<span class="pl-stop" title="Automation hält danach an">■ Stopp</span>' : ''}</div><div class="pl-artist">${esc(t.artist || '')}</div>${it.rotationWarning?'<div class="pl-rotation-warning">'+esc(it.rotationWarning)+'</div>':''}${it.rotationNote?'<div class="pl-rotation-note">'+esc(it.rotationNote)+'</div>':''}</span>
      <span class="type ${t.type}">${TYPES[t.type] || t.type}</span>
      <span class="pl-len">${fmt(t.air || t.len)}</span>
    </div>`;
  }).join('');
  list.scrollTop = scroll;
  list.setAttribute('aria-activedescendant', 'pl-' + S.active);
  const open = items.filter((i) => i.state === 'pending' || i.state === 'loaded');
  const total = open.reduce((s, i) => s + (i.t.air || 0), 0);
  $('#pl-info').textContent = open.length ? `${open.length} offen · ${fmt(total)}` : '';
  updateSchedule();
}

function updateSchedule() {
  const sched = S.tick?.schedule || {};
  for (const row of $$('#pl-list .pl-row')) {
    const id = row.dataset.id;
    if (row.classList.contains('played') || row.classList.contains('skipped')) continue;
    const t = sched[id] || '';
    const node = row.firstElementChild;
    if (node.textContent !== t) node.textContent = t;
  }
  const items = S.full?.playlist || [];
  const lastOpen = [...items].reverse().find((i) => i.state === 'pending' || i.state === 'loaded');
  if (lastOpen && sched[lastOpen.id]) {
    const info = $('#pl-info');
    const base = info.textContent.split(' · Ende')[0];
    const [h, m, s] = sched[lastOpen.id].split(':').map(Number);
    const end = new Date(); end.setHours(h, m, s + Math.round(lastOpen.t.air || 0));
    const txt = base + ' · Ende ' + end.toTimeString().slice(0, 8);
    if (info.textContent !== txt) info.textContent = txt;
  }
}

const plList = $('#pl-list');
plList.addEventListener('click', (e) => {
  const row = e.target.closest('.pl-row');
  if (!row) { S.sel.clear(); markSel(); return; }
  const id = row.dataset.id;
  if (e.shiftKey && S.lastSel) {
    const ids = S.full.playlist.map((i) => i.id);
    const [a, b] = [ids.indexOf(S.lastSel), ids.indexOf(id)].sort((x, y) => x - y);
    ids.slice(a, b + 1).forEach((x) => S.sel.add(x));
  } else if (e.ctrlKey) { S.sel.has(id) ? S.sel.delete(id) : S.sel.add(id); S.lastSel = id; }
  else { S.sel = new Set([id]); S.lastSel = id; }
  S.active = id;
  markSel();
});
plList.addEventListener('dblclick', (e) => {
  const row = e.target.closest('.pl-row');
  if (row) send({ type: 'playlist.cue', id: row.dataset.id });
});
plList.addEventListener('contextmenu', (e) => {
  e.preventDefault();
  // Kontextmenü-Taste: Menü für den aktiven Eintrag
  const row = e.button === 2 || e.clientX ? e.target.closest('.pl-row') : $('#pl-' + S.active);
  if (row && !(e.button === 2 || e.clientX)) { const r = row.getBoundingClientRect(); plMenu(row, r.left + 40, r.bottom); return; }
  if (!row) { menu(e.clientX, e.clientY, [['Dateien hinzufügen …', () => send({ type: 'playlist.addFiles' })], ['Playlist öffnen …', () => send({ type: 'playlist.open' })], ['Playlist anhängen …', () => send({ type: 'playlist.open', mode: 'append' })], '-', ['Gespielte entfernen', () => send({ type: 'playlist.removePlayed' })], ['Playlist leeren', () => send({ type: 'playlist.clear' }), 'danger']]); return; }
  plMenu(row, e.clientX, e.clientY);
});
function plMenu(row, x, y) {
  const id = row.dataset.id;
  if (!S.sel.has(id)) { S.sel = new Set([id]); S.lastSel = id; S.active = id; markSel(); }
  const it = S.full.playlist.find((i) => i.id === id);
  const ids = [...S.sel];
  const idx = S.full.playlist.findIndex((i) => i.id === id);
  menu(x, y, [
    ['Als Nächstes laden', () => send({ type: 'playlist.cue', id }), null, 'Doppelklick'],
    ['Cue-Punkte & Titel bearbeiten …', () => openCueEditor(it)],
    [it.stopAfter ? 'Stopp-Markierung entfernen' : 'Automation danach anhalten', () => send({ type: 'playlist.stopAfter', id })],
    it.state === 'played' || it.state === 'skipped' || it.state === 'error' ? ['Erneut einplanen', () => send({ type: 'playlist.reset', id })] : null,
    '-',
    ['Nach oben schieben', () => movePl(id, idx - 1), null, 'Strg+↑'],
    ['Nach unten schieben', () => movePl(id, idx + 1), null, 'Strg+↓'],
    ['Auf eine Cart-Taste legen …', () => askCartNumber((page, index) => send({ type: 'cart.assign', page, index, paths: [it.t.path] }))],
    '-',
    [ids.length > 1 ? `${ids.length} Einträge entfernen` : 'Entfernen', () => send({ type: 'playlist.remove', ids }), 'danger', 'Entf'],
  ].filter(Boolean), row.closest('[tabindex]') || plList);
}
function markSel() {
  for (const r of $$('#pl-list .pl-row')) {
    r.classList.toggle('sel', S.sel.has(r.dataset.id));
    r.classList.toggle('active', r.dataset.id === S.active);
    r.setAttribute('aria-selected', String(S.sel.has(r.dataset.id)));
  }
  if (S.active) { plList.setAttribute('aria-activedescendant', 'pl-' + S.active); $('#pl-' + S.active)?.scrollIntoView({ block: 'nearest' }); }
}
function movePl(id, to) {
  const n = S.full.playlist.length;
  if (to < 0 || to >= n) return;
  send({ type: 'playlist.move', id, index: to });
  announce(`Verschoben auf Position ${to + 1}`);
}

// Tastatur in der Playlist (Listbox mit aktivem Eintrag)
plList.addEventListener('keydown', (e) => {
  const items = S.full?.playlist || [];
  if (!items.length) return;
  let i = Math.max(0, items.findIndex((x) => x.id === S.active));
  const go = (j, extend) => {
    j = Math.max(0, Math.min(items.length - 1, j));
    const id = items[j].id;
    if (extend) { S.sel.add(S.active); S.sel.add(id); } else { S.sel = new Set([id]); }
    S.active = id; S.lastSel = id; markSel();
  };
  const page = Math.max(1, Math.floor(plList.clientHeight / 40));
  switch (e.key) {
    case 'ArrowDown': e.preventDefault(); if (e.ctrlKey) movePl(items[i].id, i + 1); else go(i + 1, e.shiftKey); return;
    case 'ArrowUp': e.preventDefault(); if (e.ctrlKey) movePl(items[i].id, i - 1); else go(i - 1, e.shiftKey); return;
    case 'Home': e.preventDefault(); go(0, e.shiftKey); return;
    case 'End': e.preventDefault(); go(items.length - 1, e.shiftKey); return;
    case 'PageDown': e.preventDefault(); go(i + page, e.shiftKey); return;
    case 'PageUp': e.preventDefault(); go(i - page, e.shiftKey); return;
    case 'Enter': e.preventDefault(); e.stopPropagation(); send({ type: 'playlist.cue', id: items[i].id }); announce('Wird als Nächstes geladen'); return;
    case 'F2': e.preventDefault(); openCueEditor(items[i]); return;
    case 'ContextMenu': e.preventDefault(); { const row = $('#pl-' + items[i].id); const r = row.getBoundingClientRect(); plMenu(row, r.left + 40, r.bottom); } return;
    case 'F10': if (e.shiftKey) { e.preventDefault(); const row = $('#pl-' + items[i].id); const r = row.getBoundingClientRect(); plMenu(row, r.left + 40, r.bottom); } return;
    case 'a': if (e.ctrlKey) { e.preventDefault(); S.sel = new Set(items.map((x) => x.id)); markSel(); announce('Alle ausgewählt'); } return;
  }
});
plList.addEventListener('focus', () => { if (!S.sel.size && S.active) { S.sel = new Set([S.active]); markSel(); } });

// Ziehen: innerhalb der Playlist verschieben, aus Bibliothek/Explorer einfügen
plList.addEventListener('dragover', (e) => {
  e.preventDefault();
  $$('.drop-before').forEach((x) => x.classList.remove('drop-before'));
  const row = e.target.closest('.pl-row');
  if (row) row.classList.add('drop-before');
});
plList.addEventListener('dragleave', (e) => { if (!plList.contains(e.relatedTarget)) $$('.drop-before').forEach((x) => x.classList.remove('drop-before')); });
plList.addEventListener('drop', (e) => {
  e.preventDefault();
  $$('.drop-before').forEach((x) => x.classList.remove('drop-before'));
  const row = e.target.closest('.pl-row');
  const idx = row ? S.full.playlist.findIndex((i) => i.id === row.dataset.id) : -1;
  dropOnPlaylist(e, idx);
});
document.addEventListener('dragend', () => { S.dragging = null; });
// Nach einem Mausklick den Fokus vom Knopf nehmen – sonst löst die Leertaste („Weiter“) den Knopf ein zweites Mal aus
document.addEventListener('mouseup', () => setTimeout(() => { const a = document.activeElement; if (a && a.matches('button') && !a.closest('dialog, .popup')) a.blur(); }));

function dropOnPlaylist(e, index) {
  const d = S.dragging; S.dragging = null;
  if (d) dropPayloadOnPlaylist(d, index);
  else if (e.dataTransfer?.files?.length) send({ type: 'playlist.add', index }, [...e.dataTransfer.files]);
}
function dropPayloadOnPlaylist(d, index) {
  if (d?.kind === 'pl') {
    let to = index < 0 ? S.full.playlist.length : index;
    const from = S.full.playlist.findIndex((i) => i.id === d.id);
    if (from < to) to--;
    if (from !== to) send({ type: 'playlist.move', id: d.id, index: to });
  } else if (d?.kind === 'lib') send({ type: 'playlist.add', paths: d.paths, index });
  else if (d?.kind === 'cart') { const s = S.full.cartPages[d.page]?.slots[d.index]; if (s) send({ type: 'playlist.add', paths: [s.path], index }); }
}
function dropPayloadOnCart(d, index) {
  const page = S.tick?.carts.page || 0;
  if (d?.kind === 'cart') { if (d.index !== index) send({ type: 'cart.move', page, from: d.index, to: index }); }
  else if (d?.kind === 'lib') send({ type: 'cart.assign', page, index, paths: d.paths });
  else if (d?.kind === 'pl') { const it = S.full.playlist.find((i) => i.id === d.id); if (it) send({ type: 'cart.assign', page, index, paths: [it.t.path] }); }
}

// ══════════════ Ziehen mit der Maus (eigene Umsetzung) ══════════════
// HTML5-Drag&Drop kommt in der Mica-WebView unter Windows nicht an – deshalb per Zeiger-Ereignissen:
// Playlist-Einträge verschieben, Bibliothek/Ordner → Playlist/Player/Cartwall, Playlist → Cartwall, Umschalt+Cart → andere Taste/Playlist.
const drag = { pending: null, ghost: null, scroll: 0, timer: 0, suppress: false };
function dragSource(e) {
  if (e.button !== 0 || e.target.closest('.c-vol, button, input, select')) return null;
  const row = e.target.closest('#pl-list .pl-row');
  if (row) return { payload: { kind: 'pl', id: row.dataset.id }, label: row.querySelector('.pl-title')?.textContent };
  const li = e.target.closest('#lib-list .li[data-path], #dir-list .li[data-path]');
  if (li) return { payload: { kind: 'lib', paths: [li.dataset.path] }, label: li.querySelector('.t')?.textContent };
  const c = e.target.closest('#cart-grid .cart.has');
  if (c && e.shiftKey) return { payload: { kind: 'cart', page: S.tick?.carts.page || 0, index: +c.dataset.i }, label: c.querySelector('.c-title')?.textContent };
  return null;
}
function clearDropMarks() {
  $$('.drop-before').forEach((x) => x.classList.remove('drop-before'));
  $$('.cart.drop').forEach((x) => x.classList.remove('drop'));
  $$('.drop-target').forEach((x) => x.classList.remove('drop-target'));
  plList.classList.remove('drop-end');
}
function dropTargetAt(x, y) {
  const el = document.elementFromPoint(x, y);
  if (!el) return null;
  const row = el.closest('#pl-list .pl-row');
  if (row) return { type: 'row', el: row };
  if (el.closest('#pl-list')) return { type: 'end', el: plList };
  const cart = el.closest('#cart-grid .cart');
  if (cart) return { type: 'cart', el: cart };
  const player = el.closest('.player');
  if (player) return { type: 'player', el: player };
  return null;
}
document.addEventListener('pointerdown', (e) => {
  const src = dragSource(e);
  drag.pending = src ? { ...src, x: e.clientX, y: e.clientY, active: false } : null;
}, true);
document.addEventListener('pointermove', (e) => {
  const p = drag.pending;
  if (!p) return;
  if (!p.active) {
    if (Math.hypot(e.clientX - p.x, e.clientY - p.y) < 6) return;
    p.active = true;
    S.dragging = p.payload;
    drag.ghost = el(`<div class="drag-ghost" aria-hidden="true">${esc((p.label || '').trim() || 'Titel')}</div>`);
    document.body.appendChild(drag.ghost);
    document.body.classList.add('dragging');
    // Playlist am Rand automatisch scrollen
    drag.timer = setInterval(() => { if (drag.scroll) plList.scrollTop += drag.scroll; }, 30);
  }
  drag.ghost.style.left = e.clientX + 12 + 'px';
  drag.ghost.style.top = e.clientY + 10 + 'px';
  clearDropMarks();
  const t = dropTargetAt(e.clientX, e.clientY);
  if (t?.type === 'row') t.el.classList.add('drop-before');
  else if (t?.type === 'end') plList.classList.add('drop-end');
  else if (t?.type === 'cart' && p.payload.kind !== 'cart' || (t?.type === 'cart' && +t.el.dataset.i !== p.payload.index)) t.el.classList.add('drop');
  else if (t?.type === 'player' && p.payload.kind !== 'pl') t.el.classList.add('drop-target');
  const r = plList.getBoundingClientRect();
  drag.scroll = e.clientX >= r.left && e.clientX <= r.right ? (e.clientY < r.top + 30 ? -12 : e.clientY > r.bottom - 30 ? 12 : 0) : 0;
});
function endDrag() {
  clearInterval(drag.timer); drag.scroll = 0;
  drag.ghost?.remove(); drag.ghost = null;
  document.body.classList.remove('dragging');
  clearDropMarks();
  S.dragging = null;
}
document.addEventListener('pointerup', (e) => {
  const p = drag.pending; drag.pending = null;
  if (!p?.active) return;
  const t = dropTargetAt(e.clientX, e.clientY);
  endDrag();
  drag.suppress = true; setTimeout(() => { drag.suppress = false; }, 50); // Klick nach dem Ziehen nicht auslösen
  if (!t) return;
  if (t.type === 'row') dropPayloadOnPlaylist(p.payload, S.full.playlist.findIndex((i) => i.id === t.el.dataset.id));
  else if (t.type === 'end') dropPayloadOnPlaylist(p.payload, -1);
  else if (t.type === 'player' && p.payload.kind !== 'pl') dropPayloadOnPlaylist(p.payload, nextInsertIndex());
  else if (t.type === 'cart') dropPayloadOnCart(p.payload, +t.el.dataset.i);
});
document.addEventListener('pointercancel', () => { if (drag.pending?.active) endDrag(); drag.pending = null; });
document.addEventListener('click', (e) => { if (drag.suppress) { e.stopPropagation(); e.preventDefault(); } }, true);
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && drag.pending?.active) { drag.pending = null; endDrag(); announce('Ziehen abgebrochen'); } }, true);

function nextInsertIndex() {
  const items = S.full?.playlist || [];
  const i = items.findIndex((x) => x.state === 'pending');
  return i;
}

// Ablegen aus dem Windows-Explorer (über das Fenster, Koordinaten in CSS-Pixeln)
window.__radiofrogDrop = (x, y, paths) => {
  const target = document.elementFromPoint(x, y);
  if (!target) return;
  const cart = target.closest('.cart');
  if (cart) { send({ type: 'cart.assign', page: S.tick?.carts.page || 0, index: +cart.dataset.i, paths }); return; }
  const row = target.closest('.pl-row');
  if (row) { send({ type: 'playlist.add', paths, index: S.full.playlist.findIndex((i) => i.id === row.dataset.id) }); return; }
  if (target.closest('.player')) { send({ type: 'playlist.add', paths, index: nextInsertIndex() }); return; }
  send({ type: 'playlist.add', paths, index: -1 });
};

// ══════════════ Cue-Editor ══════════════
const MARKS = [
  ['cueIn', 'Cue-In', '--go', 'Start des Titels'],
  ['intro', 'Intro-Ende', '--t-voice', 'Bis hierhin darf moderiert werden'],
  ['fadeOut', 'Ausblenden ab', '--pfl', 'Von hier bis Cue-Out leiser werden'],
  ['startNext', 'Start Next', '--t-ad', 'Hier startet in der Automation der nächste Titel'],
  ['cueOut', 'Cue-Out', '--onair', 'Ende des Titels'],
];
function openCueEditor(it) {
  if (!it) return;
  const t = { ...it.t };
  let active = 'startNext';
  const d = dialog(`<div class="d-head"><h3>Titel bearbeiten</h3></div>
    <div class="d-body">
      <div class="cue-marks" role="group" aria-label="Punkt zum Setzen per Maus wählen">${MARKS.map(([k, label, color, hint]) => `<button data-mark="${k}" title="${hint}" aria-pressed="false"><i style="background:var(${color})" aria-hidden="true"></i>${label} <span class="num" data-v="${k}"></span></button>`).join('')}</div>
      <div class="cue-wave" title="Klicken setzt den gewählten Punkt" aria-hidden="true"><canvas></canvas></div>
      <p class="hint">Nur Vorhörgerät; Umschalt+Klick hört ab dieser Stelle vor.</p><div><button class="btn" id="ce-preview">Ab Punkt vorhören</button><button class="btn" id="ce-preview-end">Ende vorhören</button><button class="btn" id="ce-preview-stop">Vorhören stoppen</button></div>
      <div class="form">
        ${MARKS.map(([k, label, , hint]) => `<label class="k" for="ce-${k}">${label}</label><div><input id="ce-${k}" data-cue="${k}" inputmode="decimal" aria-describedby="ce-${k}-h" value="${t[k] > 0 || k === 'cueIn' ? fmtLong(t[k]) : ''}"><div class="hint" id="ce-${k}-h">${hint}. Format Minuten:Sekunden, z. B. 3:41.5${k === 'cueIn' || k === 'cueOut' ? '' : ' – leer = nicht gesetzt'}.</div></div>`).join('')}
        <label class="k" for="ce-title">Titel</label><input id="ce-title" value="${esc(t.title || '')}">
        <label class="k" for="ce-artist">Interpret</label><input id="ce-artist" value="${esc(t.artist || '')}">
        <label class="k" for="ce-album">Album</label><input id="ce-album" value="${esc(t.album || '')}">
        <label class="k" for="ce-type">Art</label><select id="ce-type">${Object.entries(TYPES).map(([k, v]) => `<option value="${k}" ${k === t.type ? 'selected' : ''}>${v}</option>`).join('')}</select>
        <label class="k" for="ce-gain">Lautstärke-Korrektur (dB)</label><input id="ce-gain" type="number" step="0.5" min="-20" max="12" value="${t.gain || 0}">
        <p class="hint full">${t.lufs != null ? `Lautheit: ${String(t.lufs).replace('.', ',')} LUFS${t.norm ? ` – wird um ${t.norm > 0 ? '+' : ''}${String(t.norm).replace('.', ',')} dB angeglichen` : ''}.<br>` : 'Lautheit wird noch gemessen.<br>'}Datei: <span class="selectable">${esc(t.path)}</span><br>Punkt wählen, dann in die Wellenform klicken. Entf entfernt Intro/Ausblenden/Start Next. Die automatische Analyse überschreibt bearbeitete Titel nicht mehr.</p>
      </div>
    </div>
    <div class="d-foot"><button class="btn" data-x="reanalyze">Neu analysieren</button><span class="spacer"></span><button class="btn" data-x="cancel">Abbrechen</button><button class="btn primary" data-x="save">Speichern</button></div>`);
  const canvas = d.querySelector('canvas');
  const lifetime=new AbortController(), listenerOptions={signal:lifetime.signal};
  function readCueFields(){for(const [k] of MARKS){const field=d.querySelector('#ce-'+k),v=parseTime(field.value);if(Number.isNaN(v)||(v!==null&&(!Number.isFinite(v)||v<0||v>t.dur))){field.setAttribute('aria-invalid','true');announce('Ungültige Zeit bei '+field.labels?.[0]?.textContent,true);field.focus();return false}field.removeAttribute('aria-invalid');t[k]=v===null?(k==='startNext'?t.cueOut:k==='cueIn'?0:k==='cueOut'?t.dur:-1):v}return true}
  const previewAt=()=>{if(readCueFields())send({type:'preview.start',id:it.id,seconds:Math.max(0,t[active]||0)})};
  const previewEnd=()=>{if(readCueFields())send({type:'preview.start',id:it.id,seconds:Math.max(0,t.cueOut-5),end:t.cueOut})};
  d.querySelector('#ce-preview').onclick=previewAt;
  d.querySelector('#ce-preview-end').onclick=previewEnd;
  d.addEventListener('focusin',e=>{if(e.target.dataset.cue){active=e.target.dataset.cue;redraw()}},listenerOptions);
  d.querySelector('#ce-preview-stop').onclick=()=>send({type:'preview.stop'});
  d.addEventListener('close',()=>{lifetime.abort();send({type:'preview.stop'})},{once:true});
  const redraw = () => {
    if(!d.open || !d.querySelector('#ce-cueIn'))return;
    for (const [k] of MARKS) {
      const v = t[k];
      d.querySelector(`[data-v="${k}"]`).textContent = v > 0 || k === 'cueIn' ? fmtLong(v) : '–';
      d.querySelector(`[data-mark="${k}"]`).classList.toggle('on', k === active);
      d.querySelector(`[data-mark="${k}"]`).setAttribute('aria-pressed', String(k === active));
      const inp = d.querySelector(`#ce-${k}`);
      if (inp && document.activeElement !== inp) inp.value = v > 0 || k === 'cueIn' ? fmtLong(v) : '';
    }
    drawWave(canvas, t, null, false);
  };
  d.querySelector('.cue-marks').addEventListener('click', (e) => { const b = e.target.closest('[data-mark]'); if (b) { active = b.dataset.mark; redraw(); } });
  // Zeiten auch als Text eingeben (Tastatur/Screenreader)
  const parseTime = (v) => { v = v.trim().replace(',', '.'); if (!v) return null; const m = v.match(/^(?:(\d+):)?(\d+(?:\.\d+)?)$/); return m ? (+(m[1] || 0)) * 60 + +m[2] : NaN; };
  d.addEventListener('change', (e) => {
    const k = e.target.dataset.cue;
    if (!k) return;
    const v = parseTime(e.target.value);
    if (Number.isNaN(v) || (v !== null && (v < 0 || v > t.dur))) { e.target.setAttribute('aria-invalid', 'true'); announce('Ungültige Zeit', true); return; }
    e.target.removeAttribute('aria-invalid');
    t[k] = v === null ? (k === 'startNext' ? t.cueOut : k === 'cueIn' ? 0 : k === 'cueOut' ? t.dur : -1) : v;
    redraw();
  },listenerOptions);
  canvas.parentElement.addEventListener('click', (e) => {
    const r = canvas.getBoundingClientRect();
    const pos=Math.max(0, Math.min(t.dur, ((e.clientX - r.left) / r.width) * t.dur));
    if(e.shiftKey){send({type:'preview.start',id:it.id,seconds:pos});return;}
    t[active] = pos;
    if (active === 'startNext' && t.startNext > t.cueOut) t.startNext = t.cueOut;
    redraw();
  });
  d.addEventListener('keydown', (e) => {
    if(e.ctrlKey&&e.code==='Space'){e.preventDefault();e.stopPropagation();e.shiftKey?previewEnd():previewAt();return}
    if(e.ctrlKey&&e.code==='Period'){e.preventDefault();e.stopPropagation();send({type:'preview.stop'});return}
    if (e.key === 'Delete' && !e.target.matches('input,textarea,[contenteditable=true]') && active !== 'cueIn' && active !== 'cueOut') { e.preventDefault();t[active] = active === 'startNext' ? t.cueOut : -1; redraw(); }
  },listenerOptions);
  d.querySelector('.d-foot').addEventListener('click', (e) => {
    const x = e.target.dataset.x;
    if (x === 'cancel') closeDialog();
    if (x === 'reanalyze') { send({ type: 'playlist.reanalyze', id: it.id }); closeDialog(); toast('Wird neu analysiert …'); }
    if (x === 'save') {
      if(!readCueFields())return;
      send({ type: 'playlist.edit', id: it.id, t: { title: $('#ce-title').value, artist: $('#ce-artist').value, album: $('#ce-album').value, type: $('#ce-type').value, gain: +$('#ce-gain').value || 0, cueIn: t.cueIn, intro: t.intro, fadeOut: t.fadeOut, startNext: t.startNext, cueOut: t.cueOut } });
      closeDialog();
    }
  });
  requestAnimationFrame(redraw);
  setTimeout(redraw, 400);
}

// ══════════════ Cartwall ══════════════
const CART_COLORS = ['', '#e81123', '#ff8c00', '#ffb900', '#107c10', '#00b7c3', '#0078d4', '#5c2d91', '#e3008c', '#7a7574'];
function renderCartPages() {
  const pages = S.full.cartPages;
  const cur = S.tick?.carts.page ?? 0;
  $('#cart-pages').innerHTML = pages.map((p, i) => `<button class="tab${i === cur ? ' on' : ''}" data-page="${i}" role="tab" title="F2: umbenennen; Doppelklick ebenfalls möglich">${esc(p.name || 'Seite ' + (i + 1))}</button>`).join('');
}
$('#cart-pages').addEventListener('click', (e) => { const b = e.target.closest('[data-page]'); if (b) send({ type: 'cart.page', page: +b.dataset.page }); });
$('#cart-pages').addEventListener('keydown',e=>{if(e.key==='F2'&&e.target.closest('[data-page]')){e.preventDefault();e.target.closest('[data-page]').dispatchEvent(new MouseEvent('dblclick',{bubbles:true}))}});
$('#cart-pages').addEventListener('dblclick', (e) => {
  const b = e.target.closest('[data-page]');
  if (!b) return;
  const i = +b.dataset.page;
  const d = dialog(`<div class="d-head"><h3>Seite umbenennen</h3></div><div class="d-body"><div class="form"><label class="k" for="pg-name">Name</label><input id="pg-name" value="${esc(S.full.cartPages[i].name || '')}"></div></div>
    <div class="d-foot"><button class="btn" data-x="c">Abbrechen</button><button class="btn primary" data-x="s">Speichern</button></div>`, 'small');
  d.querySelector('#pg-name').select();
  d.querySelector('.d-foot').addEventListener('click', (e2) => { if (e2.target.dataset.x === 's') send({ type: 'cart.pageName', page: i, name: $('#pg-name').value }); if (e2.target.dataset.x) closeDialog(); });
});
$('#cart-menu').addEventListener('click', (e) => {
  const r = e.currentTarget.getBoundingClientRect();
  menu(r.left - 160, r.bottom + 4, [
    ['Cartwall laden …', () => send({ type: 'cartset.open' })],
    ['Cartwall speichern …', () => send({ type: 'cartset.save' })],
    '-',
    ['Vorhör-Modus an/aus', () => cmd('CARTWALL MODE TOGGLE ON AIR/PFL')],
    ['Alle Carts sofort stoppen', () => cmd('CARTWALL STOP ALL'), 'danger'],
  ]);
});

function renderCarts() {
  const page = S.tick?.carts.page ?? 0;
  const slots = S.full.cartPages[page]?.slots || [];
  const grid = $('#cart-grid');
  let html = '';
  S.cartFocus = S.cartFocus ?? 0;
  for (let i = 0; i < 64; i++) {
    const s = slots[i];
    const tab = i === S.cartFocus ? '0' : '-1';
    if (!s) html += `<div class="cart empty-slot" data-i="${i}" role="button" tabindex="${tab}" aria-label="${cartLabel(i, null, false)}"><span class="c-num" aria-hidden="true">${i + 1}</span></div>`;
    else html += `<div class="cart has${s.loop ? ' loop' : ''}" data-i="${i}" role="button" tabindex="${tab}" aria-label="${esc(cartLabel(i, s, false))}" style=""--cc:${/^#[0-9a-f]{6}$/i.test(s.color || '') ? s.color : 'var(--fg3)'}" title="${esc(s.title)} · ${fmt(s.dur)}${s.loop ? ' · Schleife' : ''} – Umschalt+Ziehen zum Verschieben">
      <div class="c-prog" style="width:0" aria-hidden="true"></div><div class="c-title" aria-hidden="true">${esc(s.title)}</div><div class="c-foot" aria-hidden="true"><span class="c-time">${fmt(s.dur)}</span><span class="c-num">${i + 1}</span></div>
      <div class="c-vol${(s.vol ?? 1) < 0.999 ? ' low' : ''}" aria-hidden="true" data-now="${Math.round((s.vol ?? 1) * 100)}" title="Lautstärke ${faderDb(s.vol ?? 1)} – nach oben/unten ziehen, Mausrad oder + / −; Doppelklick = 0 dB"><i style="height:${(s.vol ?? 1) * 100}%"></i></div></div>`;
  }
  const hadFocus = grid.contains(document.activeElement);
  grid.innerHTML = html;
  if (hadFocus) grid.children[S.cartFocus]?.focus();
  grid.setAttribute('aria-label', 'Cart-Tasten, Seite ' + (S.full.cartPages[page]?.name || page + 1));
  renderCartPages();
}

function cartLabel(i, s, playing) {
  if (!s) return `Cart ${i + 1}, leer. Eingabe: Datei zuweisen`;
  // Lautstärke steckt im Namen (Regler selbst ist nur Maus-Bedienung; Tastatur: + / −)
  const v = s.vol ?? 1;
  return `Cart ${i + 1}: ${s.title}, ${sayTime(s.dur)}${s.loop ? ', Schleife' : ''}${v < 0.999 ? ', Lautstärke ' + faderDb(v).replace('−∞', 'stumm') : ''}${playing ? ', läuft' : ''}`;
}

// ── Lautstärke je Cart ──
// Regler je Cart standardmäßig sichtbar; nur wer sie ausblendet, bekommt sie nicht
S.cartFaders = (() => { try { return localStorage.getItem('radiolist.cartFaders') !== '0'; } catch { return true; } })();
function showCartFaders(on) {
  S.cartFaders = on;
  $('#cartwall').classList.toggle('faders', on);
  $('#cart-faders').classList.toggle('on', on);
  setAttr($('#cart-faders'), 'aria-pressed', String(on));
  try { localStorage.setItem('radiolist.cartFaders', on ? '1' : '0'); } catch { }
}
$('#cart-faders').addEventListener('click', () => showCartFaders(!S.cartFaders));
showCartFaders(S.cartFaders);
const cartVolSent = {};
function setCartVol(index, v, final) {
  v = Math.max(0, Math.min(1, v));
  const page = S.tick?.carts.page || 0;
  const c = $('#cart-grid').children[index];
  const bar = c?.querySelector('.c-vol');
  if (bar) {
    bar.firstElementChild.style.height = v * 100 + '%';
    bar.classList.toggle('low', v < 0.999);
    bar.dataset.now = Math.round(v * 100); bar.title = `Lautstärke ${faderDb(v)}`;
  }
  const now = performance.now();
  if (final || !cartVolSent[index] || now - cartVolSent[index] > 40) { cartVolSent[index] = now; send({ type: 'cart.volume', page, index, v, final: !!final }); }
}
$('#cart-grid').addEventListener('pointerdown', (e) => {
  const bar = e.target.closest('.c-vol');
  if (!bar) return;
  e.preventDefault(); e.stopPropagation();
  const index = +bar.closest('.cart').dataset.i;
  // senkrecht wie ein Fader: oben = 0 dB, unten = stumm
  const at = (y) => { const r = bar.getBoundingClientRect(); return 1 - (y - r.top) / r.height; };
  bar.setPointerCapture(e.pointerId); bar.dataset.drag = '1';
  setCartVol(index, at(e.clientY));
  bar.onpointermove = (ev) => { if (bar.dataset.drag) setCartVol(index, at(ev.clientY)); };
  bar.onpointerup = (ev) => { delete bar.dataset.drag; setCartVol(index, at(ev.clientY), true); bar.onpointermove = bar.onpointerup = null; };
}, true);
$('#cart-grid').addEventListener('dblclick', (e) => { const bar = e.target.closest('.c-vol'); if (bar) setCartVol(+bar.closest('.cart').dataset.i, 1, true); });
$('#cart-grid').addEventListener('wheel', (e) => {
  const c = e.target.closest('.cart.has');
  if (!c || !S.cartFaders) return;
  e.preventDefault();
  const i = +c.dataset.i;
  const cur = S.tick?.carts.vols?.[i] ?? 1;
  setCartVol(i, cur - Math.sign(e.deltaY) * 0.03, true);
}, { passive: false });

function tickCarts(t) {
  const playing = new Map(t.carts.playing.map((p) => [p.i, p]));
  const slots = S.full?.cartPages[t.carts.page]?.slots || [];
  for (const c of $('#cart-grid').children) {
    const i = +c.dataset.i;
    // Lautstärke von außen geändert (APC-Fader)? Balken nachziehen
    const bar = c.querySelector('.c-vol');
    const v = t.carts.vols?.[i];
    if (bar && v != null && !bar.dataset.drag && Math.abs((+bar.dataset.now || 0) - Math.round(v * 100)) >= 1) {
      bar.firstElementChild.style.height = v * 100 + '%'; bar.classList.toggle('low', v < 0.999);
      bar.dataset.now = Math.round(v * 100);
    }
    const p = playing.get(i);
    const s = slots[i];
    const was = c.classList.contains('playing');
    if (!p && !was) continue;
    if (!!p !== was && s) c.setAttribute('aria-label', cartLabel(i, s, !!p));
    c.classList.toggle('playing', !!p);
    c.classList.toggle('ending', !!p && !s?.loop && p.len - p.pos < 5);
    const prog = c.querySelector('.c-prog');
    const time = c.querySelector('.c-time');
    if (!prog) continue;
    if (p) { prog.style.width = Math.min(100, (p.pos / p.len) * 100) + '%'; time.textContent = '−' + fmt(Math.max(0, p.len - p.pos)); }
    else { prog.style.width = '0'; time.textContent = fmt(s?.dur || 0); }
  }
}

const grid = $('#cart-grid');
grid.addEventListener('mousedown', (e) => {
  if (e.button !== 0) return;
  const c = e.target.closest('.cart');
  if (!c) return;
  // Mit Umschalt: Taste verschieben/in die Playlist ziehen statt abspielen
  if (e.shiftKey && c.classList.contains('has')) return; // Umschalt+Ziehen verschiebt (siehe „Ziehen mit der Maus“)
  if (c.classList.contains('empty-slot')) { send({ type: 'cart.pick', page: S.tick?.carts.page || 0, index: +c.dataset.i }); return; }
  send({ type: 'cart.toggle', page: S.tick?.carts.page || 0, index: +c.dataset.i }); // sofort bei mousedown – zählt auf Sendung
});
grid.addEventListener('contextmenu', (e) => {
  e.preventDefault();
  const c = e.target.closest('.cart') || grid.querySelector('[tabindex="0"]');
  if (!c) return;
  let x = e.clientX, y = e.clientY;
  if (!x && !y) { const r = c.getBoundingClientRect(); x = r.left + 10; y = r.bottom; }
  cartMenu(c, x, y);
});
// Tastatur: Pfeile bewegen sich im 8×8-Raster, Eingabe/Leertaste startet/stoppt
grid.addEventListener('keydown', (e) => {
  const c = e.target.closest('.cart');
  if (!c) return;
  let i = +c.dataset.i;
  const move = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: 8, ArrowUp: -8 }[e.key];
  if (move !== undefined) {
    e.preventDefault();
    const j = i + move;
    if (j < 0 || j > 63 || (Math.abs(move) === 1 && Math.floor(j / 8) !== Math.floor(i / 8))) return;
    focusCart(j); return;
  }
  if (e.key === 'Home') { e.preventDefault(); focusCart(e.ctrlKey ? 0 : i - (i % 8)); return; }
  if (e.key === 'End') { e.preventDefault(); focusCart(e.ctrlKey ? 63 : i - (i % 8) + 7); return; }
  if (e.key === 'Enter' || e.key === ' ') {
    e.preventDefault(); e.stopPropagation();
    if (e.repeat) return;
    const page = S.tick?.carts.page || 0;
    if (c.classList.contains('empty-slot')) send({ type: 'cart.pick', page, index: i });
    else send({ type: 'cart.toggle', page, index: i });
    return;
  }
  if (e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey)) { e.preventDefault(); const r = c.getBoundingClientRect(); cartMenu(c, r.left + 10, r.bottom); }
  // + / − : Lautstärke der Taste
  if ((e.key === '+' || e.key === '-') && c.classList.contains('has')) {
    e.preventDefault();
    const v = Math.max(0, Math.min(1, (S.tick?.carts.vols?.[i] ?? 1) + (e.key === '+' ? 0.05 : -0.05)));
    setCartVol(i, v, true);
    announce(`Cart ${i + 1}: ${faderDb(v).replace('−∞', 'stumm')}`);
    return;
  }
  if (e.key === 'F2' && c.classList.contains('has')) { e.preventDefault(); const page = S.tick?.carts.page || 0; openCartEditor(page, i, S.full.cartPages[page].slots[i]); }
});
function focusCart(j) {
  S.cartFocus = j;
  for (const x of grid.children) x.tabIndex = +x.dataset.i === j ? 0 : -1;
  grid.children[j]?.focus();
}
grid.addEventListener('focusin', (e) => { const c = e.target.closest('.cart'); if (c) S.cartFocus = +c.dataset.i; });

function cartMenu(c, x, y) {
  const page = S.tick?.carts.page || 0, index = +c.dataset.i;
  const s = S.full.cartPages[page]?.slots[index];
  menu(x, y, [
    ['Datei wählen …', () => send({ type: 'cart.pick', page, index })],
    s ? ['Bearbeiten …', () => openCartEditor(page, index, s)] : null,
    s ? ['In die Playlist (als Nächstes)', () => send({ type: 'playlist.add', paths: [s.path], index: nextInsertIndex() })] : null,
    s ? ['Auf andere Taste verschieben …', () => askCartNumber((pg, to) => { if (pg !== page) { send({ type: 'cart.assign', page: pg, index: to, paths: [s.path] }); } else send({ type: 'cart.move', page, from: index, to }); }, page)] : null,
    s ? '-' : null,
    s ? ['Taste leeren', () => send({ type: 'cart.clear', page, index }), 'danger'] : null,
  ].filter(Boolean), c);
}

/** Tastatur-Ersatz für Ziehen auf die Cartwall: Seite und Tastennummer abfragen. */
function askCartNumber(cb, defPage) {
  const pages = S.full.cartPages;
  const cur = defPage ?? (S.tick?.carts.page || 0);
  const firstFree = (pages[cur]?.slots || []).findIndex((x) => !x);
  const d = dialog(`<div class="d-head"><h3>Auf Cart-Taste legen</h3></div>
    <div class="d-body"><div class="form">
      <label class="k" for="ac-page">Seite</label><select id="ac-page">${pages.map((p, i) => `<option value="${i}" ${i === cur ? 'selected' : ''}>${esc(p.name || 'Seite ' + (i + 1))}</option>`).join('')}</select>
      <label class="k" for="ac-num">Taste (1–64)</label><input id="ac-num" type="number" min="1" max="64" value="${firstFree >= 0 ? firstFree + 1 : 1}">
      <p class="hint full" id="ac-info" aria-live="polite"></p>
    </div></div>
    <div class="d-foot"><button class="btn" data-x="c">Abbrechen</button><button class="btn primary" data-x="ok">Übernehmen</button></div>`, 'small');
  const info = () => {
    const n = +$('#ac-num').value - 1, pg = +$('#ac-page').value;
    const s = pages[pg]?.slots[n];
    $('#ac-info').textContent = n >= 0 && n < 64 ? (s ? `Taste ${n + 1} ist belegt mit „${s.title}“ und wird ersetzt.` : `Taste ${n + 1} ist frei.`) : 'Bitte eine Zahl von 1 bis 64.';
  };
  d.addEventListener('input', info); info();
  $('#ac-num').select();
  const ok = () => { const n = +$('#ac-num').value - 1; if (n < 0 || n > 63) return; closeDialog(); cb(+$('#ac-page').value, n); };
  d.querySelector('.d-foot').addEventListener('click', (e) => { if (e.target.dataset.x === 'ok') ok(); if (e.target.dataset.x === 'c') closeDialog(); });
  $('#ac-num').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); ok(); } });
}
grid.addEventListener('dragover', (e) => {
  e.preventDefault();
  $$('.cart.drop').forEach((x) => x.classList.remove('drop'));
  e.target.closest('.cart')?.classList.add('drop');
});
grid.addEventListener('drop', (e) => {
  e.preventDefault();
  $$('.cart.drop').forEach((x) => x.classList.remove('drop'));
  const c = e.target.closest('.cart');
  if (!c) return;
  const page = S.tick?.carts.page || 0, index = +c.dataset.i;
  if (e.dataTransfer.files?.length) send({ type: 'cart.assign', page, index }, [...e.dataTransfer.files]);
});

function openCartEditor(page, index, s) {
  let color = s.color || '';
  const d = dialog(`<div class="d-head"><h3>Cart ${index + 1}</h3></div>
    <div class="d-body"><div class="form">
      <label class="k" for="cart-title">Beschriftung</label><input id="cart-title" value="${esc(s.title)}">
      <span class="k">Farbe</span><div class="colors">${CART_COLORS.map((c) => `<button data-c="${c}" style="background:${c || 'var(--layer2)'}" title="${c || 'ohne'}" class="${c === color ? 'on' : ''}"></button>`).join('')}</div>
      <span class="k">Wiedergabe</span><label class="check"><input type="checkbox" id="cart-loop" ${s.loop ? 'checked' : ''}> In Schleife (Bett/Hintergrund)</label>
      <label class="k" for="cart-retrig">Erneut drücken</label><select id="cart-retrig"><option value="stop" ${s.retrigger !== 'restart' ? 'selected' : ''}>stoppt das Cart</option><option value="restart" ${s.retrigger === 'restart' ? 'selected' : ''}>startet von vorn</option></select>
      <label class="k" for="cart-fade">Ausblenden beim Stopp (s)</label><input id="cart-fade" type="number" min="0" max="10" step="0.1" value="${s.stopFade ?? 0.3}">
      <label class="k" for="cart-gain">Lautstärke (dB)</label><input id="cart-gain" type="number" min="-30" max="12" step="0.5" value="${s.gain || 0}">
      <p class="hint full selectable">${esc(s.path)}</p>
    </div></div>
    <div class="d-foot"><button class="btn" data-x="file">Andere Datei …</button><span class="spacer"></span><button class="btn" data-x="c">Abbrechen</button><button class="btn primary" data-x="s">Speichern</button></div>`, 'small');
  d.querySelector('.colors').addEventListener('click', (e) => { const b = e.target.closest('[data-c]'); if (!b) return; color = b.dataset.c; $$('.colors button', d).forEach((x) => x.classList.toggle('on', x === b)); });
  d.querySelector('.d-foot').addEventListener('click', (e) => {
    const x = e.target.dataset.x;
    if (x === 'file') { closeDialog(); send({ type: 'cart.pick', page, index }); }
    if (x === 'c') closeDialog();
    if (x === 's') {
      send({ type: 'cart.edit', page, index, slot: { title: $('#cart-title').value, color, loop: $('#cart-loop').checked, retrigger: $('#cart-retrig').value, stopFade: +$('#cart-fade').value, gain: +$('#cart-gain').value } });
      closeDialog();
    }
  });
}

// ══════════════ Bibliothek / Ordner / Protokoll ══════════════
function selectTab(b, focus) {
  $$('#browser .tab').forEach((x) => { x.classList.toggle('on', x === b); x.setAttribute('aria-selected', String(x === b)); x.tabIndex = x === b ? 0 : -1; });
  ['lib', 'dir', 'log', 'enc', 'notes', 'music', 'ears'].forEach((k) => { $('#tab-' + k).hidden = k !== b.dataset.tab; });
  document.dispatchEvent(new CustomEvent('rf-tab', { detail: b.dataset.tab }));
  if (b.dataset.tab === 'dir' && !S.dirLoaded) { S.dirLoaded = true; loadDir(''); }
  if (focus) b.focus();
}
$$('#browser .tab').forEach((b) => b.addEventListener('click', () => selectTab(b)));
$('#browser [role=tablist]').addEventListener('keydown', (e) => {
  const tabs = $$('#browser .tab'); const i = tabs.indexOf(document.activeElement);
  if (i < 0) return;
  if (e.key === 'ArrowRight') { e.preventDefault(); selectTab(tabs[(i + 1) % tabs.length], true); }
  if (e.key === 'ArrowLeft') { e.preventDefault(); selectTab(tabs[(i + tabs.length - 1) % tabs.length], true); }
});

let qTimer;
$('#lib-q').addEventListener('input', () => { clearTimeout(qTimer); qTimer = setTimeout(search, 160); });
async function search() {
  const r = await request({ type: 'library.search', q: $('#lib-q').value }, 'library.result');
  const list = $('#lib-list');
  if (!r.items.length) {
    const folders = S.full?.settings.folders || [];
    list.innerHTML = folders.length
      ? `<div class="empty"><b>Nichts gefunden</b>Andere Schreibweise versuchen.</div>`
      : `<div class="empty"><b>Noch keine Musikordner</b>Ordner mit deiner Musik hinzufügen – Radiofrog liest die Titel ein.<br><br><button class="btn primary" data-act="library.addFolder">Musikordner hinzufügen …</button></div>`;
    if ($('#lib-q').value) announce('Keine Treffer');
    return;
  }
  list.innerHTML = r.items.map((x, i) => `<div class="li${i === 0 ? ' active' : ''}" id="lib-${i}" role="option" aria-selected="${i === 0}" aria-label="${esc((x.title || '') + (x.artist ? ' von ' + x.artist : '') + ', ' + sayTime(x.dur) + (x.type !== 'music' ? ', ' + (TYPES[x.type] || '') : ''))}" data-path="${esc(x.path)}" title="${esc(x.path)}"><span class="t">${esc(x.title || '')}</span><span class="d">${fmt(x.dur)}</span><span class="a">${esc(x.artist || '')}${x.type !== 'music' ? ' · ' + (TYPES[x.type] || '') : ''}</span></div>`).join('');
  list.setAttribute('aria-activedescendant', 'lib-0');
  if ($('#lib-q').value && document.activeElement === $('#lib-q')) announce(r.items.length >= 400 ? 'Mehr als 400 Treffer' : r.items.length + (r.items.length === 1 ? ' Treffer' : ' Treffer') + '. Pfeil runter zur Liste');
}
// Aus dem Suchfeld mit Pfeil runter in die Ergebnisse
$('#lib-q').addEventListener('keydown', (e) => { if (e.key === 'ArrowDown' && $('#lib-list .li')) { e.preventDefault(); $('#lib-list').focus(); } });
on('library.updated', () => search());

/** Tastatur für Bibliothek/Ordner: Pfeile wählen, Eingabe = anhängen bzw. Ordner öffnen. */
function listKeys(list, prefix) {
  const items = () => $$('.li', list);
  const act = () => items().find((x) => x.classList.contains('active')) || items()[0];
  const setAct = (li) => {
    if (!li) return;
    for (const x of items()) { const on = x === li; x.classList.toggle('active', on); x.setAttribute('aria-selected', String(on)); }
    if (!li.id) li.id = prefix + Math.random().toString(36).slice(2, 8);
    list.setAttribute('aria-activedescendant', li.id);
    li.scrollIntoView({ block: 'nearest' });
  };
  list.addEventListener('click', (e) => { const li = e.target.closest('.li'); if (li) setAct(li); });
  list.addEventListener('keydown', (e) => {
    const all = items(); if (!all.length) return;
    const i = Math.max(0, all.indexOf(act()));
    const page = Math.max(1, Math.floor(list.clientHeight / 44));
    const go = (j) => { e.preventDefault(); setAct(all[Math.max(0, Math.min(all.length - 1, j))]); };
    switch (e.key) {
      case 'ArrowDown': return go(i + 1);
      case 'ArrowUp': if (i === 0 && list.id === 'lib-list') { e.preventDefault(); $('#lib-q').focus(); return; } return go(i - 1);
      case 'Home': return go(0);
      case 'End': return go(all.length - 1);
      case 'PageDown': return go(i + page);
      case 'PageUp': return go(i - page);
      case 'Backspace': if (list.id === 'dir-list') { e.preventDefault(); const up = list.querySelector('[data-dir]'); if (up && up.textContent.includes('höher')) loadDir(up.dataset.dir, true); } return;
      case 'Enter': {
        e.preventDefault(); e.stopPropagation();
        const li = all[i];
        if (li.dataset.dir !== undefined) { loadDir(li.dataset.dir, true); return; }
        send({ type: 'playlist.add', paths: [li.dataset.path], index: e.shiftKey ? nextInsertIndex() : -1 });
        announce(e.shiftKey ? 'Als Nächstes eingefügt' : 'An die Playlist angehängt');
        return;
      }
      case 'ContextMenu': case 'F10':
        if (e.key === 'F10' && !e.shiftKey) return;
        e.preventDefault();
        if (all[i].dataset.path) { const r = all[i].getBoundingClientRect(); libMenu([all[i].dataset.path], r.left + 20, r.bottom, list); }
    }
  });
}
function libMenu(paths, x, y, ret) {
  menu(x, y, [
    ['An die Playlist anhängen', () => { send({ type: 'playlist.add', paths, index: -1 }); announce('Angehängt'); }, null, 'Eingabe'],
    ['Als Nächstes einfügen', () => { send({ type: 'playlist.add', paths, index: nextInsertIndex() }); announce('Als Nächstes eingefügt'); }, null, 'Umschalt+Eingabe'],
    ['Auf eine Cart-Taste legen …', () => askCartNumber((page, index) => send({ type: 'cart.assign', page, index, paths }))],
  ], ret);
}
listKeys($('#lib-list'), 'lib-');
listKeys($('#dir-list'), 'dir-');

function libDrag(listSel) {
  const list = $(listSel);
  list.addEventListener('dblclick', (e) => {
    const li = e.target.closest('.li[data-path]');
    if (li) { send({ type: 'playlist.add', paths: [li.dataset.path], index: -1 }); toast('An die Playlist angehängt.'); }
  });
  list.addEventListener('contextmenu', (e) => {
    const li = e.target.closest('.li[data-path]');
    if (!li) return;
    e.preventDefault();
    libMenu([li.dataset.path], e.clientX, e.clientY, list);
  });
}
libDrag('#lib-list');
libDrag('#dir-list');

async function loadDir(path, speak) {
  const r = await request({ type: 'folder.list', path }, 'folder.list');
  $('#dir-path').textContent = r.path || 'Orte';
  $('#dir-path').title = r.path || '';
  const up = r.path ? `<div class="li dir" role="option" aria-selected="false" aria-label="Eine Ebene höher" data-dir="${esc(r.parent || '')}"><span aria-hidden="true">↰</span><span class="t">Eine Ebene höher</span></div>` : '';
  const list = $('#dir-list');
  list.innerHTML = up + (r.error ? `<div class="empty">${esc(r.error)}</div>` : r.items.map((x) => x.dir
    ? `<div class="li dir" role="option" aria-selected="false" aria-label="Ordner ${esc(x.name)}" data-dir="${esc(x.path)}"><span aria-hidden="true">📁</span><span class="t">${esc(x.name)}</span></div>`
    : `<div class="li" role="option" aria-selected="false" data-path="${esc(x.path)}" title="${esc(x.path)}"><span class="t">${esc(x.name)}</span></div>`).join(''));
  const first = list.querySelector('.li');
  if (first) { first.id = 'dir-first'; first.classList.add('active'); first.setAttribute('aria-selected', 'true'); list.setAttribute('aria-activedescendant', 'dir-first'); }
  list.setAttribute('aria-label', 'Ordnerinhalt ' + (r.path || 'Orte'));
  if (speak) announce(`${r.path || 'Orte'}, ${r.items.length} Einträge`);
}
$('#dir-list').addEventListener('dblclick', (e) => { const d = e.target.closest('[data-dir]'); if (d) loadDir(d.dataset.dir); });
$('#dir-list').addEventListener('click', (e) => { const d = e.target.closest('[data-dir]'); if (d && !matchMedia('(pointer: coarse)').matches) loadDir(d.dataset.dir); });

function renderLog() {
  $('#log-list').innerHTML = (S.full.log || []).map((l) => `<div class="log-row" role="listitem"><span class="num">${l.time}</span><span class="k">${esc(l.kind)}</span><span>${esc((l.artist ? l.artist + ' – ' : '') + (l.title || ''))}</span></div>`).join('') || '<div class="empty">Noch nichts gesendet.</div>';
}

// ══════════════ Encoder-Status ══════════════
const encRate = {};
function renderEncoders(t) {
  const list = $('#enc-list');
  const ids = t.streams.map((s) => s.id).join() + '|' + t.rec.on;
  if (list.dataset.ids !== ids) {
    list.dataset.ids = ids;
    list.innerHTML = t.streams.map((s) => `
      <section class="enc" data-enc="${esc(s.id)}" aria-label="Encoder ${esc(s.name)}">
        <div class="enc-head"><i class="enc-dot" aria-hidden="true"></i><b>${esc(s.name)}</b><span class="st"></span><span class="spacer"></span>
          <button class="btn sm" data-enc-toggle="${esc(s.id)}"></button></div>
        <div class="enc-meter" aria-hidden="true">
          <span>L</span><div class="enc-bar"><b></b></div><span>R</span><div class="enc-bar"><b></b></div>
          <div class="enc-scale"><span>−60</span><span>−40</span><span>−20</span><span>−10</span><span>0 dB</span></div>
        </div>
        <p class="sr-only enc-sr"></p>
        <dl class="enc-grid">
          <dt>Server</dt><dd class="srv"></dd><dt>Format</dt><dd class="fmt"></dd><dt>Online</dt><dd class="on"></dd>
          <dt>Gesendet</dt><dd class="sent"></dd><dt>Puffer</dt><dd class="buf"></dd><dt>Titel</dt><dd class="meta"></dd>
          <dt class="errl">Fehler</dt><dd class="e"></dd>
        </dl>
      </section>`).join('') + `
      <section class="enc rec-card" aria-label="Aufnahme">
        <div class="enc-head"><i class="enc-dot" aria-hidden="true"></i><b>Aufnahme</b><span class="st"></span><span class="spacer"></span>
          <button class="btn sm" data-cmd="RECORD ON/OFF"></button></div>
        <dl class="enc-grid"><dt>Datei</dt><dd class="file"></dd><dt>Dauer</dt><dd class="dur"></dd><dt class="errl">Fehler</dt><dd class="e"></dd></dl>
      </section>` + (t.streams.length ? '' : `<div class="empty"><b>Kein Stream eingerichtet</b>Server-Zugang unter Systemsteuerung → Stream eintragen.<br><br><button class="btn primary" data-open-settings="stream">Stream einrichten …</button></div>`);
  }
  const now = performance.now();
  for (const s of t.streams) {
    const c = list.querySelector(`[data-enc="${CSS.escape(s.id)}"]`);
    if (!c) continue;
    const online = s.status === 'online';
    c.classList.toggle('online', online);
    c.classList.toggle('wait', s.running && !online && !s.error);
    c.classList.toggle('err', !!s.error && !online);
    setText(c.querySelector('.st'), online ? 'sendet' : s.running ? s.status : 'aus');
    setText(c.querySelector('[data-enc-toggle]'), s.running ? 'Trennen' : 'Verbinden');
    setAttr(c.querySelector('[data-enc-toggle]'), 'aria-label', `${s.name} ${s.running ? 'trennen' : 'verbinden'}`);
    // Pegel des Signals, das in den Encoder geht
    const bars = c.querySelectorAll('.enc-bar');
    if (online) setMeterH(bars, 'enc' + s.id, s.meter); else setMeterH(bars, 'enc' + s.id, [-90, -90]);
    // tatsächliche Datenrate aus der Zunahme der gesendeten Bytes
    const r = encRate[s.id] || { bytes: s.bytes, t: now, kbps: 0 };
    if (now - r.t >= 2000) { r.kbps = Math.max(0, (s.bytes - r.bytes) * 8 / (now - r.t)); r.bytes = s.bytes; r.t = now; }
    encRate[s.id] = r;
    setText(c.querySelector('.srv'), `${s.server === 'shoutcast' ? 'Shoutcast' : 'Icecast'} · ${s.host}:${s.port}${s.server === 'shoutcast' ? '' : s.mount}`);
    setText(c.querySelector('.fmt'), `${s.format.toUpperCase()} · ${s.kbps} kbit/s${online && r.kbps ? ` (tatsächlich ${Math.round(r.kbps)})` : ''}`);
    setText(c.querySelector('.on'), online ? `seit ${s.since} · ${fmt(s.online)}` : '–');
    setText(c.querySelector('.sent'), s.bytes ? (s.bytes / 1048576).toFixed(1).replace('.', ',') + ' MB' : '–');
    setText(c.querySelector('.buf'), online ? `${String(s.buffer).replace('.', ',')} s${s.buffer > 2 ? ' – Server nimmt zu langsam ab' : ''}${s.dropped ? ' · Daten verworfen' : ''}` : '–');
    setText(c.querySelector('.meta'), s.meta || '–');
    const e = c.querySelector('dd.e'); setText(e, s.error || ''); e.hidden = !s.error; c.querySelector('.errl').hidden = !s.error;
    const m = Math.round(Math.max(s.meter[0], s.meter[1]));
    setText(c.querySelector('.enc-sr'), `${online ? 'Sendet' : s.running ? s.status : 'Aus'}. ${online ? 'Pegel ' + (m < -59 ? 'still' : m + ' dB') + '.' : ''}`);
  }
  const rc = list.querySelector('.rec-card');
  if (rc) {
    rc.classList.toggle('online', t.rec.on);
    rc.classList.toggle('err', !!t.rec.error && !t.rec.on);
    setText(rc.querySelector('.st'), t.rec.on ? 'nimmt auf' : 'aus');
    setText(rc.querySelector('[data-cmd]'), t.rec.on ? 'Beenden' : 'Starten');
    setText(rc.querySelector('.file'), t.rec.file ? t.rec.file.split(/[\\/]/).pop() : '–');
    rc.querySelector('.file').title = t.rec.file || '';
    setText(rc.querySelector('.dur'), t.rec.on ? fmt(t.rec.secs) : '–');
    const e = rc.querySelector('dd.e'); setText(e, t.rec.error || ''); e.hidden = !t.rec.error; rc.querySelector('.errl').hidden = !t.rec.error;
  }
}
$('#enc-list').addEventListener('click', (e) => {
  const b = e.target.closest('[data-enc-toggle]');
  if (!b) return;
  const s = S.tick?.streams.find((x) => x.id === b.dataset.encToggle);
  if (s?.status === 'online' && !confirmInline(b, 'Stream wirklich trennen?')) return;
  send({ type: 'stream.toggle', id: b.dataset.encToggle });
});
$('#enc-list').addEventListener('click', (e) => { const o = e.target.closest('[data-open-settings]'); if (o) openSettings(S, o.dataset.openSettings); });

/** Waagerechte Stereo-Pegel mit Spitzenhaltung (wie im Mischpult). */
function setMeterH(bars, key, lr) {
  const nowT = performance.now();
  for (let c = 0; c < 2 && c < bars.length; c++) {
    const pct = dbToPct(lr[c]);
    const k = key + c;
    const pk = meterPeaks[k] || { v: 0, t: 0, shown: 0 };
    pk.shown = Math.max(pct, pk.shown - 3.5);
    if (pct >= pk.v || nowT - pk.t > 1200) { pk.v = pct; pk.t = nowT; }
    meterPeaks[k] = pk;
    bars[c].style.setProperty('--cover', (100 - pk.shown) + '%');
    bars[c].firstElementChild.style.setProperty('--peak', pk.v + '%');
  }
}

// ══════════════ Mischpult ══════════════
const STRIPS = () => {
  const ins = S.tick?.inputs || [];
  const cfg = S.settings?.settings.Inputs || [];
  const list = [
    { key: 'A', name: 'Player A', cmd: 'PLAYER 1-1 VOLUME', def: 1, meter: (m) => m.A },
    { key: 'B', name: 'Player B', cmd: 'PLAYER 1-2 VOLUME', def: 1, meter: (m) => m.B },
    { key: 'carts', name: 'Carts', cmd: 'CARTWALL VOLUME', def: 1, meter: (m) => m.carts },
    'sep',
  ];
  ins.forEach((inp, i) => {
    const enabled = cfg[i] ? cfg[i].Enabled : true;
    list.push({ key: 'in' + (i + 1), name: inp.name, cmd: i < 4 ? `MIC ${i + 1} VOLUME` : 'AUX VOLUME', toggle: i < 4 ? `MIC ${i + 1} ON/OFF` : 'AUX ON/OFF', def: 0.85, mic: true, idx: i, enabled, meter: (m) => m.inputs[i] });
  });
  list.push('sep');
  list.push({ key: 'pfl', name: 'Vorhören', cmd: 'PFL VOLUME', def: 0.9, meter: (m) => m.pfl });
  list.push({ key: 'master', name: 'Summe', cmd: 'MASTER VOLUME', def: 1, master: true, meter: (m) => m.master });
  return list;
};

function buildMixer() {
  const mx = $('#mixer');
  mx.classList.toggle('hidden', S.full && !S.full.settings.showMixer);
  const focusedKey = document.activeElement?.closest?.('#mixer .strip')?.dataset.key;
  const strips = STRIPS();
  mx.innerHTML = strips.map((s) => s === 'sep' ? '<div class="mix-sep"></div>' : `
    <div class="strip${s.mic ? ' mic' : ''}${s.master ? ' master' : ''}${s.enabled === false ? ' off' : ''}" data-key="${s.key}" role="group" aria-label="${esc(s.name)}">
      <div class="s-name" title="${esc(s.name)}" aria-hidden="true">${esc(s.name)}</div>
      <div class="s-body">
        <div class="fader" tabindex="0" role="slider" aria-label="Lautstärke ${esc(s.name)}" aria-orientation="vertical" aria-valuemin="0" aria-valuemax="100" data-cmd-prefix="${s.cmd}" data-def="${s.def}"><div class="cap"></div></div>
        <div class="meter" aria-hidden="true"><i><b></b></i><i><b></b></i></div>
      </div>
      <div class="s-val num" aria-hidden="true">–</div>
      ${s.toggle ? `<button class="s-btn" data-cmdx="${s.toggle}" aria-pressed="false" aria-label="${esc(s.name)} ${s.idx < 4 ? 'Mikrofon' : ''} an" title="${s.idx < 4 ? 'Mikrofon an/aus (F' + (9 + s.idx) + ')' : 'Aux an/aus'}"${s.idx < 4 ? ` aria-keyshortcuts="F${9 + s.idx}"` : ''}>AN</button><div class="s-dev"></div>`
        : s.key === 'pfl' ? `<button class="s-btn pfl" data-cmdx="PFL OFF" title="Alles Vorhören beenden" aria-label="Alles Vorhören beenden">AUS</button><div class="s-dev"></div>`
        : s.master ? `<div class="s-dev" title="Begrenzer (Limiter)" style="align-self:center">Limit <span class="lim">0</span> dB</div><div class="s-dev"></div>` : '<div></div><div class="s-dev"></div>'}
    </div>`).join('') + `<div class="duck-info"><div id="duck-txt"></div><button class="btn sm" data-act="app.toggleMixer" title="Mischpult ausblenden (über ☰ wieder einblenden)">Mischpult ausblenden</button></div>`;
  for (const f of $$('.fader', mx)) setupFader(f);
  if (focusedKey) mx.querySelector(`[data-key="${focusedKey}"] .fader`)?.focus();
  mx.querySelectorAll('[data-cmdx]').forEach((b) => b.addEventListener('click', () => cmd(b.dataset.cmdx)));
}

const meterPeaks = {};
function dbToPct(db) { return Math.max(0, Math.min(100, ((db + 60) / 60) * 100)); }
function setMeter(meter, key, lr) {
  if (!meter || !lr) return;
  const now = performance.now();
  const bars = meter.children;
  for (let c = 0; c < 2; c++) {
    const pct = dbToPct(lr[c]);
    const k = key + c;
    const pk = meterPeaks[k] || { v: 0, t: 0, shown: 0 };
    // Anzeige fällt weich ab, Spitze hält 1,2 s
    pk.shown = Math.max(pct, pk.shown - 3.5);
    if (pct >= pk.v || now - pk.t > 1200) { pk.v = pct; pk.t = now; }
    meterPeaks[k] = pk;
    bars[c].style.setProperty('--cover', (100 - pk.shown) + '%');
    bars[c].firstElementChild.style.setProperty('--peak', pk.v + '%');
  }
}

function tickMixer(t) {
  const mx = $('#mixer');
  if (mx.classList.contains('hidden')) return;
  const vals = { A: t.players[0]?.fader, B: t.players[1]?.fader, carts: t.carts.fader, pfl: t.pflLevel, master: t.master };
  t.inputs.forEach((inp, i) => { vals['in' + (i + 1)] = inp.fader; });
  for (const s of STRIPS()) {
    if (s === 'sep') continue;
    const strip = mx.querySelector(`[data-key="${s.key}"]`);
    if (!strip) continue;
    setMeter(strip.querySelector('.meter'), s.key, s.meter(t.meters));
    const f = strip.querySelector('.fader');
    if (!f.dataset.drag) setFader(f, vals[s.key] ?? 0);
    if (s.mic) {
      const inp = t.inputs[s.idx];
      strip.classList.toggle('on', inp.on);
      const btn = strip.querySelector('.s-btn');
      setText(btn, inp.on ? 'AN' : 'AUS');
      setAttr(btn, 'aria-pressed', String(inp.on));
      const dev = strip.querySelectorAll('.s-dev')[0];
      setText(dev, inp.connected ? inp.status : inp.status || 'kein Gerät');
      dev.title = inp.status;
    }
    if (s.master) setText(strip.querySelector('.lim'), String(t.meters.limiter < -0.1 ? t.meters.limiter : 0));
  }
  const dt = $('#duck-txt');
  if (dt) setText(dt, t.duck < -0.5 ? `Talkover aktiv: Musik ${t.duck} dB` : (t.autoTalkover ? 'Talkover automatisch, sobald ein Mikro an ist.' : 'Automatisches Talkover ist aus.'));
}

function faderDb(v) { if (v <= 0.005) return '−∞'; const db = -60 * Math.pow(1 - v, 1.5); return db > -0.05 ? '0 dB' : db.toFixed(1) + ' dB'; }
function setFader(f, v) {
  const h = f.clientHeight;
  f.firstElementChild.style.top = (6 + (1 - v) * (h - 12)) + 'px';
  const now = String(Math.round(v * 100));
  if (f.getAttribute('aria-valuenow') !== now) { f.setAttribute('aria-valuenow', now); f.setAttribute('aria-valuetext', faderDb(v).replace('−∞', 'stumm')); }
  f.dataset.v = v;
  const val = f.closest('.strip').querySelector('.s-val');
  setText(val, faderDb(v));
}
function setupFader(f) {
  let last = 0;
  const sendV = (v, force) => {
    setFader(f, v);
    const now = performance.now();
    if (force || now - last > 33) { last = now; cmd(`${f.dataset.cmdPrefix} ${v.toFixed(4)}`); }
  };
  const fromY = (y) => { const r = f.getBoundingClientRect(); return Math.max(0, Math.min(1, 1 - (y - r.top - 6) / (r.height - 12))); };
  f.addEventListener('pointerdown', (e) => { f.setPointerCapture(e.pointerId); f.dataset.drag = '1'; sendV(fromY(e.clientY)); });
  f.addEventListener('pointermove', (e) => { if (f.dataset.drag) sendV(fromY(e.clientY)); });
  f.addEventListener('pointerup', (e) => { if (f.dataset.drag) { sendV(fromY(e.clientY), true); delete f.dataset.drag; } });
  f.addEventListener('dblclick', () => sendV(+f.dataset.def, true));
  f.addEventListener('wheel', (e) => { e.preventDefault(); sendV(Math.max(0, Math.min(1, +f.dataset.v - Math.sign(e.deltaY) * 0.02)), true); }, { passive: false });
  f.addEventListener('keydown', (e) => {
    const step = e.shiftKey ? 0.1 : 0.02;
    if (e.key === 'ArrowUp') { e.preventDefault(); e.stopPropagation(); sendV(Math.min(1, +f.dataset.v + step), true); }
    if (e.key === 'ArrowDown') { e.preventDefault(); e.stopPropagation(); sendV(Math.max(0, +f.dataset.v - step), true); }
    if (e.key === 'PageUp') { e.preventDefault(); sendV(Math.min(1, +f.dataset.v + 0.1), true); }
    if (e.key === 'PageDown') { e.preventDefault(); sendV(Math.max(0, +f.dataset.v - 0.1), true); }
    if (e.key === 'End') { e.preventDefault(); sendV(0, true); }
    if (e.key === 'Home') { e.preventDefault(); sendV(+f.dataset.def, true); }
  });
}

$('#pl-actions').addEventListener('click',e=>{
  const r=e.currentTarget.getBoundingClientRect();
  menu(r.right-240,r.bottom+4,[
    ['Dateien hinzufügen …',()=>send({type:'playlist.addFiles'})],
    ['Playlist öffnen …',()=>send({type:'playlist.open'}),null,'Strg+O'],
    ['Playlist speichern …',()=>send({type:'playlist.save'}),null,'Strg+S'],
    ['Gespielte Titel entfernen',()=>send({type:'playlist.removePlayed'})],

  ]);
});

// ══════════════ Hauptmenü ══════════════
$('#btn-menu').addEventListener('click', (e) => {
  const r = e.currentTarget.getBoundingClientRect();
  if (isRemote) {
    menu(r.right - 250, r.bottom + 4, [
      ['Gespielte Titel entfernen', () => send({ type: 'playlist.removePlayed' })],
      ['Encoder-Status', () => { selectTab($('#t-enc'), true); }],
      ['Tastaturbedienung & Vorlesen', () => showKeyHelp(S.full?.settings.keys), null, 'Strg+F1'],
      '-',
      ['Von diesem PC trennen', () => document.dispatchEvent(new CustomEvent('rf-forget'))],
    ], e.currentTarget);
    return;
  }
  menu(r.right - 250, r.bottom + 4, [
    ['Systemsteuerung …', () => openSettings(S), null, 'Strg+,'],
    '-',
    ['Dateien zur Playlist …', () => send({ type: 'playlist.addFiles' })],
    ['Playlist öffnen …', () => send({ type: 'playlist.open' }), null, 'Strg+O'],
    ['Playlist speichern …', () => send({ type: 'playlist.save' }), null, 'Strg+S'],
    ['Cartwall laden …', () => send({ type: 'cartset.open' })],
    ['Cartwall speichern …', () => send({ type: 'cartset.save' })],
    '-',
    [S.full?.settings.showMixer ? 'Mischpult ausblenden' : 'Mischpult einblenden', () => send({ type: 'app.toggleMixer' })],
    ['Encoder-Status', () => { selectTab($('#t-enc'), true); }],
    ['Aufnahmen-Ordner öffnen', () => send({ type: 'record.open' })],
    ['Sendeprotokoll öffnen', () => send({ type: 'log.open' })],
    ['Einführung', tour],
    ['Tastaturbedienung & Vorlesen', () => showKeyHelp(S.full?.settings.keys), null, 'Strg+F1'],
    '-',
    ['Nach Updates suchen …', () => openSettings(S, 'about')],
    ['Über Radiofrog', () => openSettings(S, 'about')],
    ['Beenden', () => send({ type: 'app.exit' }), 'danger'],
  ], e.currentTarget);
});

// ══════════════ Tastatur ══════════════
document.addEventListener('keydown', (e) => {
  if ($('#dlg').open || $('#tour').open || e.defaultPrevented) return;
  const name = e.key === ' ' ? 'Space' : e.key.length === 1 ? e.key.toUpperCase() : e.key;
  const binding=(e.ctrlKey?'Ctrl+':'')+(e.altKey?'Alt+':'')+(e.shiftKey?'Shift+':'')+(e.metaKey?'Win+':'')+name;
  const inText=e.target.matches('input,textarea,select,[contenteditable=true]');
  const editing=e.ctrlKey&&!e.altKey&&['A','C','V','X','Z','Y','ArrowLeft','ArrowRight','Home','End','Backspace','Delete'].includes(name);
  const activate=(name==='Space'||name==='Enter')&&e.target.closest('button,input,select');
  const custom=hotkeyCommand(S.full?.settings.keys,binding);
  if(custom&&!activate&&(!inText||/^F\d+$/.test(name)||((e.ctrlKey||e.altKey)&&!editing))){e.preventDefault();if(!e.repeat)cmd(custom);return;}
  if(e.metaKey)return;

  // Vorlesen und Springen (Alt+Buchstabe, nicht AltGr = Strg+Alt) – funktioniert auch im Suchfeld
  if (e.altKey && !e.ctrlKey && !e.shiftKey) {
    const k = e.code.startsWith('Digit') ? e.code.slice(5) : e.code.startsWith('Key') ? e.code.slice(3) : '';
    if (STATUS[k]) { e.preventDefault(); announce(STATUS[k](S)); return; }
    const jump = { P: '#pl-list', C: '#cart-grid', B: '#lib-q', X: '#mixer' }[k];
    if (jump) { e.preventDefault(); if (jump === '#lib-q') selectTab($('#t-lib')); focusArea(jump); return; }
  }
  // Bereichswechsel: Strg+F6 immer, F6 nur, wenn F6 nicht als Sendungstaste belegt ist (Vorgabe: Talkover)
  if (e.key === 'F6' && (e.ctrlKey || !S.full?.settings.keys?.[e.shiftKey ? 'Shift+F6' : 'F6'])) { e.preventDefault(); cycleArea(e.shiftKey); return; }
  if (e.key === 'F1' && e.ctrlKey) { e.preventDefault(); showKeyHelp(S.full?.settings.keys); return; }
  if (e.target.matches('input, textarea, select')) return;
  closePopups();
  const combo = binding;
  if (combo === 'Ctrl+,') { e.preventDefault(); openSettings(S); return; }
  if (combo === 'Ctrl+O') { e.preventDefault(); send({ type: 'playlist.open' }); return; }
  if (combo === 'Ctrl+S') { e.preventDefault(); send({ type: 'playlist.save' }); return; }
  // Entf nur in der Playlist – sonst löscht ein Tastendruck woanders unbemerkt Titel
  if (name === 'Delete' && S.sel.size && plList.contains(e.target)) {
    const n = S.sel.size;
    send({ type: 'playlist.remove', ids: [...S.sel] }); S.sel.clear();
    announce(n === 1 ? 'Eintrag entfernt' : n + ' Einträge entfernt');
    return;
  }
  const c = !activate&&hotkeyCommand(S.full?.settings.keys,combo);
  if (c) { e.preventDefault(); if (!e.repeat) cmd(c); return; }
  if (name === 'Space' || name === 'Enter') { if (document.activeElement?.matches('button')) document.activeElement.blur(); }
});

// ══════════════ Nachrichten ══════════════
on('full', (m) => {
  const first = !S.full;
  const mixerVis = S.full?.settings.showMixer;
  S.full = m;
  $('#station-name').textContent = m.settings.station || 'Radiofrog';
  document.documentElement.classList.toggle('compact', !!m.settings.compact);
  renderPlaylist();
  renderCarts();
  renderLog();
  if (first || mixerVis !== m.settings.showMixer) buildMixer();
  if (first) search();
  if (first && !m.settings.tourDone) setTimeout(tour, 700);
});

function tour() {
  startTour({
    folder: () => send({ type: 'library.addFolder' }),
    inputs: () => openSettings(S, 'inputs'),
    stream: () => openSettings(S, 'stream'),
    keys: () => showKeyHelp(S.full?.settings.keys),
  });
}
on('tick', (t) => {
  const pageChanged = S.tick && S.tick.carts.page !== t.carts.page;
  const inputsChanged = S.tick && S.tick.inputs.map((i) => i.name).join() !== t.inputs.map((i) => i.name).join();
  S.tick = t;
  if (!S.full) return;
  if (pageChanged) renderCarts();
  if (inputsChanged || !$('#mixer .strip')) buildMixer();
  renderTop(t);
  renderPlayers(t);
  renderRamp(t);
  watch(S);
  tickCarts(t);
  tickMixer(t);
  updateSchedule();
  if (!$('#tab-enc').hidden) renderEncoders(t);
  const lib = $('#lib-status');
  setText(lib, t.library.scanning ? t.library.status : t.library.count ? t.library.count + ' Titel' : '');
});
on('settings', (m) => { S.settings = m; buildMixer(); });
on('notice', (m) => toast(m.text, m.kind));
on('midi.map', () => {});

buildPlayers();
initRemote(S);
start();
