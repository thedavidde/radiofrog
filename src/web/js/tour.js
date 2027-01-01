// Einführung beim ersten Start: Schritt für Schritt durch die Oberfläche, mit Hervorhebung des jeweiligen Bereichs.
// Barrierefrei: jeder Schritt ist ein Dialog mit Überschrift, Fokus bleibt im Dialog, Esc beendet.
import { send } from './bridge.js';
import { $, esc } from './ui.js';
import { announce } from './a11y.js';

const sr = () => !!window.__radiofrogHost?.screenReader;

const STEPS = [
  {
    title: 'Willkommen bei Radiofrog',
    text: () => `<p>Radiofrog ist dein Sendepult am Computer: Playlist, Jingles, Mikrofone und Stream in einem Programm – ein Mischpult brauchst du nicht.</p>
      <p>In ein paar Schritten zeige ich dir, wo was ist. Das dauert etwa eine Minute.</p>
      ${sr() ? '<p>Screenreader erkannt: Ich nenne dir zu jedem Bereich auch die Tasten. Alt+1 liest jederzeit Player A vor, Strg+F1 zeigt alle Tasten.</p>' : ''}`,
  },
  {
    target: '#players', title: 'Player A und B',
    text: () => `<p>Hier laufen deine Titel. Groß siehst du die <b>Restzeit</b>, darunter die Wellenform mit den Cue-Punkten. Ist ein Player als <b>„als Nächstes“</b> markiert, startet er beim nächsten „Weiter“.</p>
      <p><b>Start</b> und <b>Stopp</b> gehen auch mit <kbd>F1</kbd> (Player A) und <kbd>F2</kbd> (Player B). <b>PFL</b> hört einen Titel vor, ohne dass er auf Sendung geht.</p>`,
  },
  {
    target: '#playlist', title: 'Die Playlist',
    text: () => `<p>Zieh Titel aus der Bibliothek oder dem Explorer hierher. Radiofrog lädt die nächsten zwei Titel automatisch in die Player und berechnet die Startzeiten.</p>
      <p>Doppelklick lädt einen Titel als Nächstes. Rechtsklick öffnet u. a. den <b>Cue-Editor</b> und „Automation danach anhalten“.${sr() ? ' Mit der Tastatur: Pfeiltasten, Eingabe lädt, Kontextmenü-Taste zeigt alle Aktionen.' : ''}</p>`,
  },
  {
    target: '#top .seg', pad: 6, title: 'Automation oder Assist',
    text: () => `<p><b>Automation</b>: Die Titel laufen von selbst nacheinander und blenden ineinander über.<br><b>Assist</b>: Du startest jeden Titel selbst.</p>
      <p><b>Weiter</b> (Leertaste) startet sofort den nächsten Titel und blendet den laufenden aus.</p>`,
  },
  {
    target: '#cartwall', title: 'Die Cartwall',
    text: () => `<p>64 Tasten für Jingles, Effekte und Betten – genau wie das 8×8-Feld des <b>AKAI APC mini</b>. Ein Klick startet, ein zweiter stoppt.</p>
      <p>Leere Taste anklicken oder eine Datei draufziehen, um sie zu belegen. Rechtsklick: Farbe, Schleife, Lautstärke.</p>`,
  },
  {
    target: '#browser', title: 'Bibliothek',
    text: () => `<p>Hier suchst du in deiner Musik. Zuerst einmal deine Ordner hinzufügen (☰ → Systemsteuerung → Bibliothek) – Jingles und Werbung erkennt Radiofrog am Ordnernamen.</p>`,
  },
  {
    target: '#mixer', title: 'Das Mischpult',
    text: () => `<p>Statt eines echten Pults: je ein Fader für Player, Carts, bis zu vier Mikrofone und eine Gäste-Leitung. <b>AN</b> schaltet ein Mikrofon auf Sendung (<kbd>F9</kbd>–<kbd>F12</kbd>), die Musik wird dabei automatisch leiser (<b>Talkover</b>).</p>
      <p>Jede Person spricht in ihr eigenes Mikrofon. Gäste über Discord, Teams oder Zoom kommen auf den Aux-Kanal.</p>`,
    skipIf: () => $('#mixer').classList.contains('hidden'),
  },
  {
    target: '#stream-chips', pad: 8, title: 'Senden und Aufnehmen',
    text: () => `<p>Radiofrog sendet direkt an Icecast oder Shoutcast, z. B. an laut.fm. Ein Klick auf den Stream-Knopf verbindet. <b>● REC</b> schneidet die Sendung als MP3 mit.</p>
      <p>Jingles und Werbung schickt Radiofrog nicht als Titelanzeige mit – das lässt sich je Stream einstellen.</p>`,
  },
  {
    title: 'Los geht’s',
    text: () => `<p>Am besten richtest du jetzt das Wichtigste ein. Die Einführung findest du jederzeit wieder unter <b>☰ → Einführung</b>.</p>
      <div class="tour-actions">
        <button class="btn" data-go="folder">Musikordner hinzufügen</button>
        <button class="btn" data-go="inputs">Mikrofone einrichten</button>
        <button class="btn" data-go="stream">Stream einrichten</button>
        <button class="btn" data-go="keys">Tastenkürzel ansehen</button>
      </div>`,
  },
];

let spot = null;

function place(dlg, step) {
  const t = step.target ? $(step.target) : null;
  if (!spot) { spot = document.createElement('div'); spot.className = 'tour-spot'; spot.setAttribute('aria-hidden', 'true'); document.body.appendChild(spot); }
  if (!t || t.offsetParent === null) {
    spot.hidden = true;
    dlg.style.left = ''; dlg.style.top = ''; dlg.classList.remove('placed');
    return;
  }
  const pad = step.pad ?? 4;
  const r = t.getBoundingClientRect();
  spot.hidden = false;
  Object.assign(spot.style, { left: r.left - pad + 'px', top: r.top - pad + 'px', width: r.width + pad * 2 + 'px', height: r.height + pad * 2 + 'px' });
  // Dialog neben den Bereich setzen, wo am meisten Platz ist
  dlg.classList.add('placed');
  const dw = Math.min(420, innerWidth - 32), dh = dlg.offsetHeight || 260;
  let x, y;
  if (innerWidth - r.right > dw + 24) { x = r.right + 16; y = r.top; }
  else if (r.left > dw + 24) { x = r.left - dw - 16; y = r.top; }
  else if (innerHeight - r.bottom > dh + 24) { x = r.left; y = r.bottom + 16; }
  else { x = r.left; y = Math.max(16, r.top - dh - 16); }
  dlg.style.left = Math.max(16, Math.min(x, innerWidth - dw - 16)) + 'px';
  dlg.style.top = Math.max(16, Math.min(y, innerHeight - dh - 16)) + 'px';
}

/** Einführung zeigen. actions: { folder, inputs, stream, keys } */
export function startTour(actions = {}) {
  const steps = STEPS.filter((s) => !s.skipIf || !s.skipIf());
  const dlg = $('#tour');
  let i = 0;
  const finish = () => {
    if (dlg.open) dlg.close();
    if (spot) spot.hidden = true;
    send({ type: 'tour.done' });
  };
  const show = () => {
    const st = steps[i];
    dlg.innerHTML = `<div class="d-head"><h3 id="tour-title">${esc(st.title)}</h3><span class="spacer"></span><span class="muted">${i + 1} von ${steps.length}</span></div>
      <div class="d-body" id="tour-text">${st.text()}</div>
      <div class="d-foot">
        ${i < steps.length - 1 ? '<button class="btn" data-t="skip">Einführung überspringen</button>' : ''}<span class="spacer"></span>
        ${i > 0 ? '<button class="btn" data-t="back">Zurück</button>' : ''}
        <button class="btn primary" data-t="next">${i === steps.length - 1 ? 'Fertig' : i === 0 ? 'Los geht’s' : 'Weiter'}</button>
      </div>`;
    dlg.setAttribute('aria-labelledby', 'tour-title');
    dlg.setAttribute('aria-describedby', 'tour-text');
    if (!dlg.open) dlg.showModal();
    place(dlg, st);
    requestAnimationFrame(() => place(dlg, st));
    dlg.querySelector('[data-t="next"]').focus();
  };
  dlg.onclick = (e) => {
    const t = e.target.closest('[data-t]')?.dataset.t;
    const go = e.target.closest('[data-go]')?.dataset.go;
    if (go) { finish(); setTimeout(() => actions[go]?.(), 50); return; }
    if (t === 'skip') { finish(); announce('Einführung beendet. Du findest sie unter Menü, Einführung.'); }
    if (t === 'back') { i = Math.max(0, i - 1); show(); }
    if (t === 'next') { if (i === steps.length - 1) finish(); else { i++; show(); } }
  };
  dlg.oncancel = (e) => { e.preventDefault(); finish(); };
  window.addEventListener('resize', () => { if (dlg.open) place(dlg, steps[i]); });
  show();
}
