// Systemsteuerung (mit klarer Navigation): links Bereiche, rechts Einstellungen. Gespeichert wird erst mit „Übernehmen“.
import { send, on, request } from './bridge.js';
import { $, $$, esc, dialog, closeDialog, toast, fmt } from './ui.js';
import { announce } from './a11y.js';

const SECTIONS = [
  ['audio', 'Audio-Ausgänge'],
  ['inputs', 'Mikrofone & Gäste'],
  ['talkover', 'Talkover'],
  ['stream', 'Stream (Encoder)'],
  ['lautfm', 'laut.fm: Werbung & Nachrichten'],
  ['record', 'Aufnahme'],
  ['automation', 'Playlist & Automation'],
  ['cartwall', 'Cartwall'],
  ['midi', 'Fernsteuerung (MIDI)'],
  ['keys', 'Tastatur'],
  ['library', 'Bibliothek'],
  ['look', 'Darstellung & Barrierefreiheit'],
  ['about', 'Über & Updates'],
];

let P = null;        // letzte Einstellungen von der Engine (inkl. Geräte)
let W = null;        // Arbeitskopie
let section = 'audio';
let lastMidi = '';
on('settings', (m) => { P = m; });
on('midi.activity', (m) => {
  lastMidi = m.desc;
  const n = $('#midi-last');
  if (n) n.textContent = m.desc;
});

export async function openSettings(S, sec) {
  if (sec) section = sec;
  if (!P) await new Promise((r) => { on('settings', r); send({ type: 'settings.get' }); });
  W = JSON.parse(JSON.stringify(P.settings));
  const d = dialog(`<div class="d-head"><h3>Systemsteuerung</h3><span class="spacer"></span><span class="muted">Radiofrog ${esc(P.version)}</span></div>
    <div class="set"><nav role="tablist" aria-orientation="vertical" aria-label="Bereiche">${SECTIONS.map(([k, v]) => `<button role="tab" id="sec-${k}" aria-controls="set-body" data-sec="${k}">${v}</button>`).join('')}</nav><section id="set-body" role="tabpanel" tabindex="-1"></section></div>
    <div class="d-foot"><button class="btn" data-x="refresh" title="Geräteliste neu einlesen">Geräte neu suchen</button><span class="spacer"></span><button class="btn" data-x="cancel">Abbrechen</button><button class="btn primary" data-x="save">Übernehmen</button></div>`, 'settings');
  d.querySelector('nav').addEventListener('click', (e) => { const b = e.target.closest('[data-sec]'); if (b) { collect(); section = b.dataset.sec; render(); } });
  d.querySelector('nav').addEventListener('keydown', (e) => {
    const tabs = $$('nav [role=tab]', d); const i = tabs.indexOf(document.activeElement);
    if (i < 0) return;
    const j = e.key === 'ArrowDown' ? (i + 1) % tabs.length : e.key === 'ArrowUp' ? (i - 1 + tabs.length) % tabs.length : e.key === 'Home' ? 0 : e.key === 'End' ? tabs.length - 1 : -1;
    if (j < 0) return;
    e.preventDefault(); collect(); section = tabs[j].dataset.sec; render(); tabs[j].focus();
  });
  d.querySelector('.d-foot').addEventListener('click', (e) => {
    const x = e.target.dataset.x;
    if (x === 'cancel') { send({ type: 'midi.learnCancel' }); closeDialog(); }
    if (x === 'save') { collect(); send({ type: 'settings.save', settings: W }); send({ type: 'midi.learnCancel' }); closeDialog(); }
    if (x === 'refresh') { collect(); send({ type: 'devices.refresh' }); toast('Geräte werden neu gesucht …'); }
  });
  d.addEventListener('close', () => send({ type: 'midi.learnCancel' }), { once: true });
  render();
  d.querySelector(`#sec-${section}`)?.focus();
}

// Felder ↔ Arbeitskopie: data-k="Pfad.zum.Feld" (Zahl bei type=number, Haken bei checkbox)
function collect() {
  const body = $('#set-body');
  if (!body) return;
  for (const inp of $$('[data-k]', body)) {
    const path = inp.dataset.k.split('.');
    let o = W;
    for (let i = 0; i < path.length - 1; i++) o = o[isNaN(path[i]) ? path[i] : +path[i]];
    const key = path[path.length - 1];
    const old = o[key];
    let v = inp.type === 'checkbox' ? inp.checked : inp.type === 'number' ? (inp.value === '' ? 0 : +inp.value) : inp.value;
    if (typeof old === 'boolean' && typeof v === 'string') v = v === 'true';
    if (typeof old === 'number' && typeof v === 'string' && v !== '' && !isNaN(v)) v = +v;
    o[key] = v;
  }
  collectMap();
  // Arten, die nicht als Titel gesendet werden (je Stream)
  for (const st of W.Streams || []) st.MetaSkipTypes = st.MetaSkipTypes || [];
  const boxes = $$('[data-skip]', body);
  if (boxes.length) {
    for (const st of W.Streams) st.MetaSkipTypes = [];
    for (const b of boxes) if (b.checked) W.Streams[+b.dataset.skip].MetaSkipTypes.push(b.value);
  }
}

function get(path) { return path.split('.').reduce((o, k) => o?.[isNaN(k) ? k : +k], W); }
const txt = (k, label, hint = '', type = 'text', extra = '') => `<label class="k" for="f-${k}">${label}</label><div><input id="f-${k}" type="${type}" data-k="${k}" value="${esc(get(k) ?? '')}" ${extra}>${hint ? `<div class="hint">${hint}</div>` : ''}</div>`;
const num = (k, label, min, max, step, hint = '') => txt(k, label, hint, 'number', `min="${min}" max="${max}" step="${step}"`);
const chk = (k, label, hint = '') => `<span class="k"></span><div><label class="check"><input type="checkbox" data-k="${k}" ${get(k) ? 'checked' : ''}> ${label}</label>${hint ? `<div class="hint">${hint}</div>` : ''}</div>`;
const sel = (k, label, opts, hint = '') => `<label class="k" for="f-${k}">${label}</label><div><select id="f-${k}" data-k="${k}">${opts.map(([v, t]) => `<option value="${esc(v)}" ${String(get(k) ?? '') === String(v) ? 'selected' : ''}>${esc(t)}</option>`).join('')}</select>${hint ? `<div class="hint">${hint}</div>` : ''}</div>`;
const devOpts = (list, first) => [...first, ...list.map((d) => [d.Id, d.Name + (d.IsDefault ? ' (Standard)' : '')])];

function render() {
  if(section==='lautfm'&&(!hasLautfmEncoder()||W.LautfmFeaturesEnabled===false))section='stream';
  $$('.set nav button').forEach((b) => { const on = b.dataset.sec === section; b.classList.toggle('on', on); b.setAttribute('aria-selected', String(on)); b.tabIndex = on ? 0 : -1; });
  const body = $('#set-body');
  body.setAttribute('aria-labelledby', 'sec-' + section);
  body.innerHTML = ({ audio, inputs, talkover, stream, lautfm, record, automation, cartwall, midi, keys, library, look, about }[section])();
  body.scrollTop = 0;
  updateLautfmVisibility();
  if (section === 'midi') wireMidi();
  if (section === 'lautfm') wireLautfm();
  if (section === 'audio') { checkDevices(); body.addEventListener('change', checkDevices); }
  if (section === 'stream') wireStreams();
  if (section === 'about') wireAbout();
  body.querySelectorAll('[data-pick]').forEach((b) => b.addEventListener('click', async () => {
    const r = await request({ type: 'pickFolder', title: b.dataset.title }, 'pickFolder');
    if (r.path) { const inp = body.querySelector(`[data-k="${b.dataset.pick}"]`); inp.value = r.path; }
  }));
}

/** Warnung, wenn Abhör-/Vorhörausgang dasselbe Gerät wie der Sendeausgang ist (Windows-Standard aufgelöst). */
function checkDevices() {
  const warn = $('#dev-warn');
  if (!warn) return;
  const def = (P.outputs.find((d) => d.IsDefault) || {}).Id;
  const eff = (v) => (v === '' || v === 'default' ? def : v);
  const out = $('[data-k="OutputDevice"]').value, mon = $('[data-k="MonitorDevice"]').value, cue = $('[data-k="CueDevice"]').value;
  const msgs = [];
  if (mon && out !== 'none' && eff(mon) === eff(out)) msgs.push('Der zweite Abhörausgang ist dasselbe Gerät wie der Sendeausgang. Die Sendung käme dort doppelt und versetzt heraus (Hall, übersteuert) – Radiofrog lässt ihn deshalb aus. Bitte „Aus“ oder ein anderes Gerät wählen.');
  if (cue && out !== 'none' && eff(cue) === eff(out)) msgs.push('Hinweis: Vorhören läuft über dieselben Lautsprecher wie die Sendung. Das geht nicht auf Sendung, ist aber im Studio zu hören. Besser: Kopfhörer an einem eigenen Ausgang.');
  warn.hidden = !msgs.length;
  warn.textContent = msgs.join(' ');
}

const audio = () => `<h4>Audio-Ausgänge</h4>
  <p class="hint">Radiofrog braucht kein Mischpult: Musik, Carts und Mikrofone werden in der Software gemischt. Der Sendeausgang ist das, was auf Sendung geht (und was du hörst). Fällt das Gerät aus, läuft der Stream trotzdem weiter.</p>
  <div class="form">
    ${sel('OutputDevice', 'Sendeausgang', devOpts(P.outputs, [['', 'Windows-Standardgerät'], ['none', 'Keiner – nur Stream/Aufnahme']]))}
    ${sel('CueDevice', 'Vorhören (PFL)', devOpts(P.outputs, [['', 'Aus']]), 'Z. B. Kopfhörer am zweiten Ausgang. Ohne eigenes Gerät gibt es kein Vorhören.')}
    ${sel('MonitorDevice', 'Zweiter Abhörausgang', devOpts(P.outputs, [['', 'Aus']]), 'Gibt das Sendesignal zusätzlich auf einem weiteren Gerät aus – praktisch für Kopfhörer von Gästen.')}
    <p class="hint full warn-text" id="dev-warn" role="alert" hidden></p>
    ${num('LatencyMs', 'Puffer (ms)', 20, 500, 10, 'Kleiner = schneller, größer = stabiler. 60 ms passen meistens.')}
    ${num('PflLevel', 'Lautstärke Vorhören (0–1)', 0, 1, 0.05)}
    ${chk('Limiter', 'Begrenzer im Summenausgang (kein Übersteuern bei −1 dBFS)')}
  </div>
  <h5>Sendepegel</h5>
  <p class="hint">Wie ein Sendeprozessor beim Radio: Radiofrog misst laufend die Lautheit der ganzen Sendung (Musik und Stimmen) und regelt sie weich auf den Zielwert – für Stream, Aufnahme und Abhören gleich. Pausen und Raumrauschen werden nicht hochgezogen.</p>
  <div class="form">
    ${chk('Agc', 'Sendepegel automatisch angleichen')}
    ${num('AgcTargetLufs', 'Ziel (LUFS)', -24, -9, 1, '−14 ist üblich für Webradio und Streaming. Leiser: −16 bis −18.')}
  </div>`;

function inputs() {
  const types = [['false', 'Mikrofon / Line-Eingang'], ['true', 'Wiedergabe mitschneiden (Gäste per Discord, Teams, Zoom …)']];
  return `<h4>Mikrofone & Gäste</h4>
  <p class="hint">Jede Person bekommt ein eigenes Mikrofon (z. B. USB-Mikrofon oder Headset) – Radiofrog mischt sie wie ein Pult. Gäste aus der Ferne: Discord, Teams oder Zoom auf ein eigenes Wiedergabegerät stellen (z. B. ein virtuelles Kabel) und hier als „Wiedergabe mitschneiden“ eintragen. Damit die Gäste die Sendung hören, das Sendesignal über den zweiten Abhörausgang als Mikrofon in das Konferenzprogramm geben.</p>
  ${W.Inputs.map((c, i) => {
    const loop = String(c.Loopback);
    const list = c.Loopback ? P.outputs : P.captures;
    return `<div class="card"><div class="card-head"><b>${i < 4 ? 'Kanal ' + (i + 1) : 'Aux'}</b><label class="check"><input type="checkbox" data-k="Inputs.${i}.Enabled" ${c.Enabled ? 'checked' : ''}> benutzen</label></div>
      <div class="form">
        ${txt(`Inputs.${i}.Name`, 'Name', '', 'text', 'placeholder="z. B. Moderation, Gast 1"')}
        <label class="k" for="f-in${i}-t">Quelle</label><div><select id="f-in${i}-t" data-k="Inputs.${i}.Loopback" data-loop="${i}">${types.map(([v, t]) => `<option value="${v}" ${loop === v ? 'selected' : ''}>${t}</option>`).join('')}</select></div>
        ${sel(`Inputs.${i}.Device`, 'Gerät', devOpts(list, [['', c.Loopback ? 'Windows-Standardausgabe' : 'Windows-Standardmikrofon']]))}
        ${num(`Inputs.${i}.GainDb`, 'Vorverstärkung (dB)', -20, 30, 1)}
        ${chk(`Inputs.${i}.Ducks`, 'Talkover: Musik absenken, wenn dieser Kanal an ist')}
        ${chk(`Inputs.${i}.StartOn`, 'Beim Start gleich einschalten')}
      </div></div>`;
  }).join('')}
  <h5>Eigene Stimme im Kopfhörer</h5>
  <p class="hint">Radiofrog mischt im Computer – deine Stimme käme dadurch etwa eine Zehntelsekunde verspätet im Kopfhörer an und klingt wie ein Echo. Besser: dich selbst verzögerungsfrei über das Audio-Interface hören (z. B. „Direct Monitor“ am Focusrite oder den Kopfhörerausgang am USB-Mikrofon). Stream und Aufnahme enthalten die Mikrofone immer; Gäste (Aux) hörst du weiterhin.</p>
  <div class="form">
    ${chk('MonitorMics', 'Eigene Mikrofone trotzdem im Sendeausgang (Kopfhörer) mithören', 'Nur sinnvoll ohne Direct Monitor – dann hörst du dich mit Verzögerung.')}
  </div>
  <h5>Mikrofon-Automatik</h5>
  <p class="hint">Hebt leise Stimmen weich auf Sprechlautstärke an und bremst laute ab – jedes Mikrofon für sich. Sprechpausen bleiben leise.</p>
  <div class="form">
    ${chk('MicAgc', 'Mikrofone automatisch angleichen')}
    ${num('MicAgcTargetLufs', 'Ziel für Stimmen (LUFS)', -26, -12, 1, '−18 passt meist; die Summen-Automatik bringt danach alles auf den Sendepegel.')}
    ${num('InputLatencyMs', 'Eingangspuffer (ms)', 10, 200, 5, 'Bei Aussetzern erhöhen.')}
  </div>`;
}
// „Quelle“ umstellen → Geräteliste wechseln
document.addEventListener('change', (e) => {
  const s = e.target.closest('[data-loop]');
  if (!s) return;
  collect();
  const i = +s.dataset.loop;
  W.Inputs[i].Loopback = s.value === 'true';
  W.Inputs[i].Device = '';
  render();
});

const talkover = () => `<h4>Talkover</h4>
  <p class="hint">Sobald ein Mikrofon an ist, wird die Musik (Player und Carts) weich abgesenkt – wie ein Moderationspult mit Ducking.</p>
  <div class="form">
    ${chk('AutoTalkover', 'Automatisch absenken, wenn ein Mikrofon an ist')}
    ${num('TalkoverDb', 'Absenkung (dB)', -40, 0, 1)}
    ${num('TalkoverAttack', 'Absenken in (s)', 0.01, 3, 0.05)}
    ${num('TalkoverRelease', 'Zurück in (s)', 0.05, 5, 0.05)}
  </div>`;

function hasLautfmEncoder(){return (W.Streams||[]).some(s=>{if(s.Enabled===false||s.Provider==='generic')return false;if(s.Provider==='lautfm')return true;try{return /^(?:[a-z0-9-]+\.)?stream\.laut\.fm$/i.test(new URL(s.Host.includes('://')?s.Host:'http://'+s.Host).hostname)}catch{return false}})}
function updateLautfmVisibility(){const has=hasLautfmEncoder();const toggle=$('#lautfm-toggle');if(toggle)toggle.hidden=!has;const tab=$('#sec-lautfm');if(tab)tab.hidden=!has||W.LautfmFeaturesEnabled===false}
function stream() {
  return `<h4>Stream (Encoder)</h4>
  <p class="hint">Radiofrog sendet direkt an Icecast- oder Shoutcast-Server – kein zusätzliches Programm nötig. Für laut.fm: Zugangsdaten aus der laut.fm-Verwaltung (Live-Sendung) eintragen, Mountpoint = Stationsname.</p>
  <div id="lautfm-toggle" class="form">${chk('LautfmFeaturesEnabled','laut.fm-Funktionen aktivieren','Automatische Titelprüfung, Werbung und Nachrichten gemeinsam. Der Encoder bleibt nutzbar. Mit Übernehmen wirksam.')}</div>
  <div id="streams">${W.Streams.map((s, i) => streamCard(s, i)).join('') || '<div class="empty">Noch kein Stream eingerichtet.</div>'}</div>
  <button class="btn" id="add-stream">+ Stream hinzufügen</button>`;
}
function streamCard(s, i) {
  const k = (f) => `Streams.${i}.${f}`;
  return `<div class="card"><div class="card-head"><b>${esc(s.Name || 'Stream')}</b><span class="spacer"></span><button class="btn sm danger" data-del-stream="${i}">Entfernen</button></div><div class="form">
    ${txt(k('Name'), 'Name')}
    ${chk(k('Enabled'), 'Mit „Stream an“ (Kopfleiste / MIDI) starten')}
    ${sel(k('Provider'), 'Anbieter', [['auto','Automatisch erkennen'],['lautfm','laut.fm'],['generic','Anderer Anbieter']])}
    ${sel(k('Server'), 'Server', [['icecast', 'Icecast 2 (auch laut.fm)'], ['shoutcast', 'Shoutcast 1/2 (Legacy)']])}
    ${txt(k('Host'), 'Server-Adresse', '', 'text', 'placeholder="stream.example.org"')}
    ${num(k('Port'), 'Port', 1, 65535, 1)}
    ${txt(k('Mount'), 'Mountpoint', 'Nur Icecast.', 'text', 'placeholder="/live"')}
    ${txt(k('User'), 'Benutzer', 'Meist „source“.')}
    ${txt(k('Password'), 'Passwort', '', 'password')}
    ${sel(k('Format'), 'Format', [['mp3', 'MP3'], ['aac', 'AAC (ADTS)']])}
    ${sel(k('Bitrate'), 'Bitrate', [[96, '96 kbit/s'], [128, '128 kbit/s'], [160, '160 kbit/s'], [192, '192 kbit/s'], [256, '256 kbit/s (nur MP3)'], [320, '320 kbit/s (nur MP3)']])}
    ${txt(k('StationName'), 'Sendername')}
    ${txt(k('Genre'), 'Genre')}
    ${txt(k('Url'), 'Webseite')}
    ${chk(k('Public'), 'In Verzeichnissen anzeigen (öffentlich)')}
    ${chk(k('SendMetadata'), 'Titel an den Server senden')}
    ${txt(k('MetaTemplate'), 'Titelanzeige', '%a = Interpret, %t = Titel')}
    <span class="k">Nicht als Titel senden</span><div class="colors" style="gap:14px">${Object.entries({ jingle: 'Jingles', ad: 'Werbung', news: 'Nachrichten', voice: 'Wort', other: 'Sonstiges', music: 'Musik' }).map(([t, n]) => `<label class="check"><input type="checkbox" data-skip="${i}" value="${t}" ${(s.MetaSkipTypes || []).includes(t) ? 'checked' : ''}> ${n}</label>`).join('')}</div>
    ${sel(k('MetaOnSkip'), 'Stattdessen anzeigen', [['keep', 'Letzten Titel stehen lassen'], ['station', 'Sendername'], ['text', 'Eigenen Text']], 'Gilt für die oben ausgeschlossenen Arten. Carts senden nie Titel.')}
    ${txt(k('MetaSkipText'), 'Eigener Text', 'Nur bei „Eigenen Text“, z. B. „Mein Sender – Die besten Hits“.')}
    ${chk(k('AutoReconnect'), 'Bei Abbruch automatisch neu verbinden')}
  </div></div>`;
}
function wireStreams() {
  $('#set-body').addEventListener('change',()=>{collect();updateLautfmVisibility()});
  // laut.fm: Mountpoint = Stationsname aus der Server-Adresse (…/live o. Ä. führt zu „500 Internal Server Error“)
  $$('[data-k$=".Host"]').forEach((h) => {
    const i = h.dataset.k.split('.')[1];
    const mount = $(`[data-k="Streams.${i}.Mount"]`);
    const check = (fix) => {
      const m = h.value.trim().match(/^([a-z0-9_-]+)\.stream\.laut\.fm$/i);
      let warn = h.closest('.form').querySelector('.mount-warn');
      if (!warn) { warn = document.createElement('p'); warn.className = 'hint warn-text full mount-warn'; warn.setAttribute('role', 'alert'); mount.closest('div').after(warn); }
      const want = m ? '/' + m[1].toLowerCase() : null;
      if (want && fix && (!mount.value.trim() || /^\/?live$/i.test(mount.value.trim()))) mount.value = want;
      const bad = want && mount.value.trim().replace(/^\/?/, '/').toLowerCase() !== want;
      warn.hidden = !bad;
      warn.textContent = bad ? `Bei laut.fm muss der Mountpoint „${want}“ heißen (Stationsname) – sonst lehnt der Server ab.` : '';
    };
    h.addEventListener('input', () => check(true));
    mount.addEventListener('input', () => check(false));
    check(false);
  });
  $('#add-stream').addEventListener('click', () => {
    collect();
    W.Streams.push({ Id: Math.random().toString(16).slice(2, 10), Name: 'Stream ' + (W.Streams.length + 1), Enabled: true, Server: 'icecast', Host: '', Port: 8000, Mount: '/live', User: 'source', Password: '', Format: 'mp3', Bitrate: 192, StationName: W.StationName || 'Radiofrog', Genre: '', Url: '', Description: '', Public: false, SendMetadata: true, MetaTemplate: '%a - %t', MetaSkipTypes: ['jingle', 'ad'], MetaOnSkip: 'keep', MetaSkipText: '', AutoReconnect: true });
    render();
  });
  $$('[data-del-stream]').forEach((b) => b.addEventListener('click', () => { collect(); W.Streams.splice(+b.dataset.delStream, 1); render(); }));
}

const lautfm = () => `<h4>laut.fm: Werbung &amp; Nachrichten</h4>
  <h5>Werbung bei Live-Sendungen</h5>
  <p class="hint">laut.fm verlangt bei Live-Sendungen <b>einen Werbe-Trigger pro halber Stunde</b>, mit <b>mindestens 15 Minuten Abstand</b>. Danach spielt laut.fm jedem Hörer bis zu drei Werbungen (max. 100 Sekunden) ein; das Programm verschiebt sich für ihn entsprechend. Radiofrog zeigt oben, wann die Werbung fällig ist, und löst sie per Knopf „Werbung“ aus (oder Befehl <code>ADBREAK</code> für MIDI/Tastatur). Schaltet sich laut.fm selbst ein: 50 Minuten nach dem letzten Trigger wird für den nächsten Titelwechsel vorgemerkt, nach 60 Minuten hart eingefügt.</p>
  <div class="form">
    ${chk('AdEnabled', 'Werbe-Erinnerung und Knopf anzeigen')}
    ${chk('AdOnlyWhenLive', 'Nur erinnern, wenn ein Stream verbunden ist')}
    ${num('AdWarnMinutes', 'Erinnern ab (Minuten vor Ende der halben Stunde)', 1, 25, 1)}
    ${chk('AdAuto', 'Automatisch: fällige Werbung beim nächsten Titelwechsel auslösen', 'In der letzten Minute einer halben Stunde löst Radiofrog sofort aus, falls noch nichts gelaufen ist.')}
    ${sel('AdMethod', 'Auslösen über', [['auto', 'laut.fm-Werbeschnittstelle, sonst Titel „START_AD_BREAK“ (empfohlen)'], ['api', 'Nur laut.fm-Werbeschnittstelle'], ['meta', 'Nur Titel „START_AD_BREAK“']], 'Die Schnittstelle nutzt die Live-Zugangsdaten aus „Stream (Encoder)“.')}
    <label class="k" for="f-adfile">Audio beim Auslösen (optional)</label><div style="display:flex;gap:6px"><input id="f-adfile" data-k="AdTriggerFile" value="${esc(W.AdTriggerFile || '')}" placeholder="z. B. Jingle „Gleich geht’s weiter“"><button class="btn" id="ad-pick">Wählen …</button></div>
  </div>
  <h5>laut.fm-Nachrichten</h5>
  <p class="hint">Der Knopf „Nachrichten“ oben lädt die aktuelle Ausgabe von laut.fm und plant sie als Nächstes ein (oder spielt sie sofort). Dafür brauchst du den Stationsnamen und den API-Schlüssel – du kannst auch die ganze Adresse von laut.fm in das Feld „Station“ einfügen (<code>https://station:schlüssel@api.radioadmin.laut.fm/news/1</code>), Radiofrog trennt sie.</p>
  <div class="form">
    ${txt('LautfmStation', 'Station', '', 'text', 'placeholder="z. B. hitradiod1" autocomplete="off"')}
    ${txt('LautfmKey', 'API-Schlüssel', 'Wird verschlüsselt gespeichert.', 'password', 'autocomplete="off"')}
    ${sel('NewsKind', 'Standard', [[1, 'Nachrichten + Wetter (~3 Min.)'], [2, 'Nur Nachrichten (~2,5 Min.)'], [3, 'Nur Wetter (~30 s)']])}
  </div>`;
function wireLautfm() {
  const st = $('[data-k="LautfmStation"]'), key = $('[data-k="LautfmKey"]');
  // ganze Adresse eingefügt → Station + Schlüssel trennen
  st.addEventListener('input', () => {
    const m = st.value.trim().match(/^https?:\/\/([^:@\/]+):([^@\/]+)@api\.radioadmin\.laut\.fm(?:\/news\/([123]))?/i);
    if (!m) return;
    st.value = decodeURIComponent(m[1]); key.value = decodeURIComponent(m[2]);
    if (m[3]) $('[data-k="NewsKind"]').value = m[3];
    toast('Station und API-Schlüssel übernommen.');
  });
  $('#ad-pick').onclick = async () => {
    const r = await request({ type: 'pickFile', title: 'Audio zum Werbe-Trigger' }, 'pickFile');
    if (r.path) $('#f-adfile').value = r.path;
  };
}

const record = () => `<h4>Aufnahme</h4>
  <p class="hint">Schneidet das Sendesignal mit (Kopfleiste „● REC“ oder Befehl RECORD ON/OFF).</p>
  <div class="form">
    <label class="k" for="f-rec">Ordner</label><div style="display:flex;gap:6px"><input id="f-rec" data-k="Recorder.Folder" value="${esc(W.Recorder.Folder || '')}" placeholder="Musik\\Radiofrog Aufnahmen"><button class="btn" data-pick="Recorder.Folder" data-title="Ordner für Aufnahmen">Wählen …</button></div>
    ${sel('Recorder.Format', 'Format', [['mp3', 'MP3'], ['aac', 'AAC'], ['wav', 'WAV (unkomprimiert)']])}
    ${sel('Recorder.Bitrate', 'Bitrate', [[128, '128 kbit/s'], [192, '192 kbit/s'], [256, '256 kbit/s'], [320, '320 kbit/s']])}
    ${chk('Recorder.SplitHourly', 'Zur vollen Stunde neue Datei beginnen')}
  </div>`;

const automation = () => `<h4>Playlist & Automation</h4>
  <div class="form">
    ${num('NextFade', '„Weiter“ blendet aus in (s)', 0, 10, 0.1)}
    ${num('StopFade', 'Stopp-Taste blendet aus in (s)', 0, 10, 0.1, '0 = sofort stoppen')}
    ${num('FadeOutSeconds', '„Ausblenden“-Taste: Dauer (s)', 0.5, 20, 0.5, 'F7 / F8 oder der Knopf im Player')}
    ${chk('AutomationOnStart', 'Beim Programmstart Automation einschalten')}
    ${chk('KeepPlayedRows', 'Gespielte Titel in der Playlist behalten')}
    ${num('KeepPlayed', 'Dabei höchstens so viele gespielte behalten', 0, 500, 1)}
  </div>
  <h5>Lautheit</h5>
  <p class="hint">Heutige Musik ist sehr unterschiedlich laut gemastert. Der Lautheitsausgleich misst jeden Titel (EBU R128) und bringt ihn auf denselben Wert – so springt die Lautstärke nicht zwischen den Titeln, und nichts ist zu laut. Ohne Ausgleich kommt jeder Titel so laut, wie er gemastert ist.</p>
  <div class="form">
    ${chk('Normalize', 'Lautheit aller Titel angleichen')}
    ${num('TargetLufs', 'Ziel-Lautheit (LUFS)', -30, -9, 1, '−18 passt für Webradio mit Moderation. Leiser: −23 (Rundfunk-Norm), lauter: −14 (wie Spotify).')}
    ${num('MaxBoostDb', 'Leise Titel höchstens lauter um (dB)', 0, 15, 1)}
    ${chk('NormalizeCarts', 'Auch Carts (Jingles, Effekte) angleichen')}
  </div>
  <h5>Automatische Cue-Punkte</h5>
  <p class="hint">Beim Hinzufügen wird jeder Titel einmal analysiert: Stille am Anfang und Ende wird übersprungen, und „Start Next“ liegt dort, wo die Musik ausklingt.</p>
  <div class="form">
    ${chk('AutoAnalyze', 'Titel automatisch analysieren')}
    ${num('CueInDb', 'Cue-In ab Pegel (dB)', -80, -10, 1)}
    ${num('CueOutDb', 'Cue-Out unter Pegel (dB)', -80, -10, 1)}
    ${num('StartNextDb', 'Start Next unter Pegel (dB)', -40, -3, 1, 'Höher = der nächste Titel startet früher.')}
    ${num('MaxOverlap', 'Höchstens so früh vor dem Ende (s)', 0, 30, 1)}
  </div>
  <h5>Musikautomatik</h5>
  <p class="hint">Wird die Playlist in der Automation leer, legt Radiofrog zufällig Titel aus diesem Ordner nach – so gibt es nie Stille.</p>
  <div class="form">
    ${chk('AutoFill', 'Leere Playlist automatisch auffüllen')}
    <label class="k" for="f-fill">Ordner</label><div style="display:flex;gap:6px"><input id="f-fill" data-k="AutoFillFolder" value="${esc(W.AutoFillFolder || '')}"><button class="btn" data-pick="AutoFillFolder" data-title="Musikordner für die Automatik">Wählen …</button></div>
  </div>`;

const cartwall = () => `<h4>Cartwall</h4>
  <p class="hint">Jede Seite hat 64 Tasten (8 × 8) – genau wie das Grid des APC mini. Auf dem APC wird immer die gerade gewählte Seite gesteuert.</p>
  <div class="form">
    ${num('CartPages', 'Anzahl Seiten', 1, 12, 1)}
    ${chk('CartExclusive', 'Immer nur ein Cart gleichzeitig (startet ein neues, stoppt das alte)')}
  </div>`;

// ── MIDI ──
function midi() {
  const m = W.Midi;
  const ins = P.midiIn || [], outs = P.midiOut || [];
  return `<h4>Fernsteuerung (MIDI)</h4>
  <p class="hint">Der AKAI APC mini wird automatisch erkannt (mk1 und mk2): Grid = Cartwall 1–64, Tasten unten = Player/Weiter/Automation, Tasten rechts = Mikrofone, Fader 1–2 = Player A/B, Fader 3–9 = Lautstärke von Cart 1–7. Die Tasten leuchten passend zum Zustand. Vorhandene MIDI-Belegungen lassen sich importieren.</p>
  <div class="status-line ${S_midi().connected ? 'ok' : 'err'}" role="status"><i aria-hidden="true"></i><span>${S_midi().connected ? 'Verbunden: ' : 'Nicht verbunden: '}${esc(S_midi().status)}</span><span class="spacer"></span><span class="muted">Zuletzt: <span id="midi-last">${esc(lastMidi || '–')}</span></span></div>
  <div class="form">
    ${sel('Midi.Profile', 'Gerät', [['auto', 'Automatisch (APC mini suchen)'], ['apcmini', 'AKAI APC mini (mk1)'], ['apcmini2', 'AKAI APC mini mk2'], ['other', 'Anderer MIDI-Controller'], ['none', 'Aus']])}
    ${sel('Midi.InputDevice', 'MIDI-Eingang', [['', 'automatisch'], ...ins.map((n) => [n, n])])}
    ${sel('Midi.OutputDevice', 'MIDI-Ausgang (LEDs)', [['', 'wie Eingang'], ...outs.map((n) => [n, n])])}
    ${chk('Midi.Leds', 'LED-Rückmeldung senden')}
  </div>
  <h5>Belegung</h5>
  <div style="display:flex;gap:6px;flex-wrap:wrap;margin-bottom:8px">
    <button class="btn sm" data-mx="default1">APC mini mk1 – Standard</button>
    <button class="btn sm" data-mx="default2">APC mini mk2 – Standard</button>
    <button class="btn sm" data-mx="fadercarts" title="Fader 3 = Cart 1 … Fader 9 = Cart 7 (Lautstärke der einzelnen Tasten)">Fader 3–9 → Cart 1–7</button>
    <button class="btn sm" data-mx="faderchannels" title="Fader 3 = alle Carts, 4–7 = Mikro 1–4, 8 = Aux, 9 = Summe">Fader 3–9 → Mikros &amp; Summe</button>
    <button class="btn sm" data-mx="import">MIDI-Belegung importieren …</button>
    <button class="btn sm" data-mx="export">Exportieren …</button>
    <span class="spacer"></span>
    <button class="btn sm" data-mx="add">+ Zeile</button>
    <button class="btn sm" data-mx="learnNew">+ Taste lernen</button>
  </div>
  <div class="map-wrap"><table class="map"><thead><tr><th>Taste</th><th>Status</th><th>Data1</th><th>Bedingung</th><th>Befehl</th><th>an</th><th></th></tr></thead><tbody id="map-body">${mapRows()}</tbody></table></div>
  <datalist id="cmd-list">${(P.commands || []).map((c) => `<option value="${esc(c)}">`).join('')}</datalist>
  <p class="hint" style="margin-top:10px">Status: 144 = Taste (Note On), 176 = Regler/Fader (CC). Bedingung „größer 0“ reagiert nur aufs Drücken. In Befehlen steht $DATA2 für den Reglerwert (0–127), z. B. „PLAYER 1-1 VOLUME $DATA2/127“.</p>`;
}
const S_midi = () => window.__radiofrog?.tick?.midi || { connected: false, status: '' };
function mapRows() {
  return W.Midi.Map.map((m, i) => { const n = esc(m.Label || 'Zeile ' + (i + 1)); return `<tr data-row="${i}">
    <th scope="row" style="font-weight:400">${esc(m.Label || '')}</th>
    <td class="n"><input type="number" data-m="Status" value="${m.Status}" aria-label="Status ${n}"></td>
    <td class="n"><input type="number" data-m="Data1" value="${m.Data1}" aria-label="Data1 ${n}"></td>
    <td><select data-m="Condition" aria-label="Bedingung ${n}">${[['Greater', 'größer'], ['Any', 'immer'], ['Equal', 'gleich'], ['Less', 'kleiner']].map(([v, t]) => `<option value="${v}" ${m.Condition === v ? 'selected' : ''}>${t}</option>`).join('')}</select></td>
    <td><input data-m="Command" list="cmd-list" value="${esc(m.Command)}" aria-label="Befehl ${n}"></td>
    <td><input type="checkbox" data-m="Enabled" ${m.Enabled ? 'checked' : ''} aria-label="${n} aktiv"></td>
    <td><button class="btn sm" data-learn="${i}" title="Taste am Controller drücken" aria-label="${n}: Taste lernen">Lernen</button> <button class="btn sm icon danger" data-del="${i}" title="Zeile löschen" aria-label="${n} löschen">✕</button></td></tr>`; }).join('');
}
function collectMap() {
  const body = $('#map-body');
  if (!body) return;
  for (const tr of $$('tr[data-row]', body)) {
    const m = W.Midi.Map[+tr.dataset.row];
    if (!m) continue;
    for (const inp of $$('[data-m]', tr)) {
      const k = inp.dataset.m;
      m[k] = inp.type === 'checkbox' ? inp.checked : inp.type === 'number' ? +inp.value : inp.value;
    }
  }
}
let learnCb = null;
on('midi.learned', (m) => { if (learnCb) { const cb = learnCb; learnCb = null; announce('Gelernt: ' + m.desc); cb(m); } });
on('midi.map', (m) => {
  if (!W) return;
  collect();
  W.Midi.Map = m.map;
  if (m.imported) toast(`${m.imported} MIDI-Befehle übernommen. Mit „Übernehmen“ speichern.`);
  if (section === 'midi') render();
});
function wireMidi() {
  const body = $('#set-body');
  body.querySelectorAll('[data-mx]').forEach((b) => b.addEventListener('click', () => {
    collect();
    const x = b.dataset.mx;
    if (x === 'default1' || x === 'default2') send({ type: 'midi.default', mk2: x === 'default2' });
    if (x === 'import') send({ type: 'midi.import' });
    if (x === 'fadercarts' || x === 'faderchannels') {
      const carts = x === 'fadercarts';
      const ch = ['PLAYER 1-1 VOLUME $DATA2/127', 'PLAYER 1-2 VOLUME $DATA2/127', 'CARTWALL VOLUME $DATA2/127', 'MIC 1 VOLUME $DATA2/127', 'MIC 2 VOLUME $DATA2/127', 'MIC 3 VOLUME $DATA2/127', 'MIC 4 VOLUME $DATA2/127', 'AUX VOLUME $DATA2/127', 'MASTER VOLUME $DATA2/127'];
      for (let i = 2; i < 9; i++) {
        const cmdText = carts ? `CARTWALL ${i - 1} VOLUME $DATA2/127` : ch[i];
        const row = W.Midi.Map.find((m) => (m.Status & 0xF0) === 0xB0 && m.Data1 === 48 + i);
        if (row) { row.Command = cmdText; row.Label = 'Fader ' + (i + 1); }
        else W.Midi.Map.push({ Status: 176, Data1: 48 + i, Condition: 'Any', Data2: 0, Command: cmdText, Enabled: true, Label: 'Fader ' + (i + 1) });
      }
      toast(carts ? 'Fader 3–9 steuern jetzt Cart 1–7. Mit „Übernehmen“ speichern.' : 'Fader 3–9 steuern jetzt Carts gesamt, Mikros, Aux und Summe. Mit „Übernehmen“ speichern.');
      render();
    }
    if (x === 'export') { send({ type: 'settings.save', settings: W }); send({ type: 'midi.export' }); }
    if (x === 'add') { W.Midi.Map.push({ Status: 144, Data1: 0, Condition: 'Greater', Data2: 0, Command: '', Enabled: true, Label: '' }); render(); }
    if (x === 'learnNew') learn(b, (m) => { W.Midi.Map.push({ Status: (m.status & 0xF0) === 0xB0 ? m.status : (m.status & 0x0F) | 0x90, Data1: m.data1, Condition: (m.status & 0xF0) === 0xB0 ? 'Any' : 'Greater', Data2: 0, Command: (m.status & 0xF0) === 0xB0 ? 'PLAYER 1-1 VOLUME $DATA2/127' : '', Enabled: true, Label: m.desc }); render(); });
  }));
  body.querySelectorAll('[data-learn]').forEach((b) => b.addEventListener('click', () => {
    collect();
    const i = +b.dataset.learn;
    learn(b, (m) => { Object.assign(W.Midi.Map[i], { Status: (m.status & 0xF0) === 0xB0 ? m.status : (m.status & 0x0F) | 0x90, Data1: m.data1, Condition: (m.status & 0xF0) === 0xB0 ? 'Any' : 'Greater', Label: m.desc }); render(); });
  }));
  body.querySelectorAll('[data-del]').forEach((b) => b.addEventListener('click', () => { collect(); W.Midi.Map.splice(+b.dataset.del, 1); render(); }));
}
function learn(btn, cb) {
  btn.textContent = 'Drück eine Taste …';
  announce('Jetzt eine Taste oder einen Regler am Controller bewegen');
  learnCb = cb;
  send({ type: 'midi.learn' });
}

function keys() {
  const entries = Object.entries(W.Keys || {});
  return `<h4>Tastatur</h4>
  <p class="hint">Tasten wie „F1“, „Space“ (Leertaste), „Escape“, „Ctrl+M“ oder ein Buchstabe. Befehle wie bei MIDI.</p>
  <table class="map"><thead><tr><th style="width:160px">Taste</th><th>Befehl</th><th></th></tr></thead><tbody>
  ${entries.map(([k, v], i) => `<tr><td><input data-key-k="${i}" value="${esc(k)}" aria-label="Taste ${i + 1}"></td><td><input data-key-v="${i}" list="cmd-list2" value="${esc(v)}" aria-label="Befehl für ${esc(k)}"></td><td><button class="btn sm icon danger" data-key-del="${i}" aria-label="${esc(k)} löschen">✕</button></td></tr>`).join('')}
  </tbody></table><datalist id="cmd-list2">${(P.commands || []).map((c) => `<option value="${esc(c)}">`).join('')}</datalist>
  <button class="btn" id="key-add" style="margin-top:8px">+ Taste</button>`;
}
document.addEventListener('input', (e) => {
  if (!W || !e.target.matches('[data-key-k],[data-key-v]')) return;
  const rows = $$('[data-key-k]').map((k, i) => [k.value.trim(), $$('[data-key-v]')[i].value.trim()]);
  W.Keys = Object.fromEntries(rows.filter(([k]) => k));
});
document.addEventListener('click', (e) => {
  if (!W) return;
  if (e.target.id === 'key-add') { W.Keys = { ...W.Keys, ['Neu' + Object.keys(W.Keys).length]: '' }; render(); }
  const d = e.target.closest('[data-key-del]');
  if (d) { const ks = Object.keys(W.Keys); delete W.Keys[ks[+d.dataset.keyDel]]; render(); }
});

const library = () => `<h4>Bibliothek</h4>
  <p class="hint">Ordner mit deiner Musik, deinen Jingles und Werbung. Unterordner werden mitgelesen; Jingles/Werbung/Nachrichten erkennt Radiofrog am Ordnernamen.</p>
  ${(W.LibraryFolders || []).map((f) => `<div class="status-line"><span class="selectable">${esc(f)}</span><span class="spacer"></span><button class="btn sm danger" data-rmfolder="${esc(f)}">Entfernen</button></div>`).join('') || '<p class="muted">Noch keine Ordner.</p>'}
  <div style="display:flex;gap:6px"><button class="btn primary" id="lib-add">Ordner hinzufügen …</button><button class="btn" id="lib-rescan">Neu einlesen</button></div>`;
document.addEventListener('click', (e) => {
  if (e.target.id === 'lib-add') { send({ type: 'library.addFolder' }); setTimeout(() => { if (W && P) { W.LibraryFolders = P.settings.LibraryFolders; render(); } }, 1500); }
  if (e.target.id === 'lib-rescan') { send({ type: 'library.rescan' }); toast('Bibliothek wird neu eingelesen …'); }
  const r = e.target.closest('[data-rmfolder]');
  if (r) { send({ type: 'library.removeFolder', folder: r.dataset.rmfolder }); W.LibraryFolders = W.LibraryFolders.filter((x) => x !== r.dataset.rmfolder); render(); }
});

const look = () => `<h4>Darstellung & Barrierefreiheit</h4><div class="form">
  ${sel('ScreenReader', 'Screenreader-Modus', [['auto', 'Automatisch (NVDA, JAWS, Sprachausgabe erkennen)'], ['on', 'Immer an'], ['off', 'Aus']], 'Im Screenreader-Modus nutzt Radiofrog eine voll zugängliche Darstellung (ohne Mica-Transparenz). Wirkt nach einem Neustart.')}
  ${chk('Announce', 'Ereignisse vorlesen: Titelstart, Mikrofone, Stream, Aufnahme, Automation')}
  ${num('AnnounceRemain1', 'Restzeit ansagen bei (s)', 0, 300, 5, 'Sekunden vor Titelende, 0 = aus')}
  ${num('AnnounceRemain2', 'Zweite Restzeit-Ansage (s)', 0, 300, 5)}
  ${txt('StationName', 'Sendername', 'Steht oben links und ist Vorgabe für neue Streams.')}
  ${sel('Theme', 'Farbschema', [['system', 'Wie Windows'], ['dark', 'Dunkel'], ['light', 'Hell']])}
  ${chk('Compact', 'Kompakte Darstellung (mehr Playlist-Zeilen)')}
  ${chk('ShowMixer', 'Mischpult unten anzeigen')}
  ${chk('ShowRamp', 'Intro-Countdown groß über der Playlist anzeigen', 'Erscheint, solange das Intro des laufenden Titels läuft (Punkt „Intro-Ende“ im Cue-Editor setzen – wird pro Datei gemerkt).')}
</div>`;

const about = () => `<h4>Radiofrog ${esc(P.version)}</h4>
  <p class="hint">Sendesoftware für Webradio: zwei Player mit Automation, Cartwall, bis zu vier Mikrofone plus Gäste-Leitung, Talkover, Stream an Icecast/Shoutcast, Aufnahme und AKAI-APC-mini-Steuerung – ohne Mischpult. ${esc(P.arch === 'arm64' ? 'ARM64-Version.' : 'x64-Version.')}</p>
  <div class="status-line"><span>Einstellungen: <span class="selectable">${esc(P.paths.data)}</span></span></div>
  <div class="status-line"><span>Sendeprotokoll: <span class="selectable">${esc(P.paths.log)}</span></span></div>
`;
function wireAbout() {}
