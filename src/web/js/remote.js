// Tablet-Fernbedienung: Kopplung per PIN, Verbindungsanzeige und die Reiter Notizen, Musik und Hörer.
import { send, on, request, onConnection, pair, forget, isRemote } from './bridge.js';
import { $, $$, esc, dialog, closeDialog, fmt, toast } from './ui.js';
import { announce } from './a11y.js';

function pairDialog(message) {
  const d = dialog(`<div class="d-head"><h3>Mit dem Sende-PC koppeln</h3></div>
    <form class="d-body" id="pair-form" autocomplete="off">
      <p>Gib die PIN ein, die am Sende-PC unter Einstellungen → Tablet-Fernbedienung steht. Das Tablet merkt sich die Kopplung.</p>
      <label for="pair-pin">PIN (6 Ziffern)</label>
      <input id="pair-pin" inputmode="numeric" pattern="[0-9]*" maxlength="6" autocomplete="one-time-code" required>
      <p id="pair-err" role="alert" class="err">${esc(message || '')}</p>
      <div class="d-foot"><button class="btn primary" type="submit">Koppeln</button></div>
    </form>`, 'pair');
  d.addEventListener('cancel', (e) => e.preventDefault());
  const pin = $('#pair-pin', d);
  pin.focus();
  $('#pair-form', d).addEventListener('submit', async (e) => {
    e.preventDefault();
    $('#pair-err', d).textContent = '';
    try { await pair(pin.value.trim()); location.reload(); }
    catch (ex) { $('#pair-err', d).textContent = ex.message; pin.select(); }
  });
}

export function initRemote(S) {
  onConnection((st) => {
    const c = $('#conn');
    if (!c) return;
    if (st === 'pair') { c.hidden = true; pairDialog(); return; }
    if (st === 'online') { c.hidden = true; if (c.dataset.was === 'off') announce('Wieder verbunden'); c.dataset.was = ''; closeDialog(); return; }
    c.dataset.was = 'off';
    c.hidden = false;
    c.textContent = st === 'connecting' ? 'Verbinde mit dem Sende-PC …' : 'Verbindung zum Sende-PC getrennt. Versuche es erneut …';
    if (st === 'offline') announce('Verbindung zum Sende-PC getrennt');
  });
  document.addEventListener('rf-forget', () => { forget(); location.reload(); });

  // ── Notizen ──
  const notes = $('#notes-text');
  let notesTimer;
  notes.addEventListener('input', () => { clearTimeout(notesTimer); notesTimer = setTimeout(() => send({ type: 'notes.save', text: notes.value }), 700); });
  notes.addEventListener('blur', () => { clearTimeout(notesTimer); send({ type: 'notes.save', text: notes.value }); });
  on('full', (m) => { const t = m.settings?.notesText ?? ''; if (document.activeElement !== notes && notes.value !== t) notes.value = t; });
  on('notice', () => {});

  // ── Musikdatenbank ──
  let mTimer;
  const fillSel = (sel, values, first) => {
    const cur = sel.value;
    sel.innerHTML = `<option value="">${first}</option>` + values.map((v) => `<option>${esc(v)}</option>`).join('');
    sel.value = values.includes(cur) ? cur : '';
  };
  async function musicSearch(speak) {
    const r = await request({ type: 'music.query', q: $('#music-q').value, genre: $('#music-genre').value, mood: $('#music-mood').value, never: $('#music-never').checked, kind: 'music', sort: 'artist' }, 'music.result');
    fillSel($('#music-genre'), r.genres || [], 'Alle'); fillSel($('#music-mood'), r.moods || [], 'Alle');
    const text = r.total ? `${r.items.length} Treffer von ${r.total} Titeln` : 'Die Bibliothek ist leer.';
    $('#music-status').textContent = text;
    $('#music-list').innerHTML = r.items.slice(0, 300).map((x) => `<div class="li" role="listitem"><div class="li-main"><b>${esc(x.title || '')}</b><span class="muted">${esc([x.artist, x.album, x.genre, x.year || ''].filter(Boolean).join(' · '))}</span><span class="muted">${x.plays ? 'gespielt ' + x.plays + '×' + (x.last ? ', zuletzt ' + esc(x.last) : '') : 'noch nie gespielt'}${x.mood ? ' · ' + esc(x.mood) : ''}</span></div><span class="muted">${fmt(x.dur)}</span><button class="btn sm" data-path="${esc(x.path)}" aria-label="${esc((x.artist ? x.artist + ' – ' : '') + x.title)} in die Playlist legen">In Playlist</button></div>`).join('');
    if (speak) announce(text);
  }
  const later = () => { clearTimeout(mTimer); mTimer = setTimeout(() => musicSearch(true), 300); };
  ['#music-q', '#music-genre', '#music-mood', '#music-never'].forEach((s) => $(s).addEventListener(s === '#music-q' ? 'input' : 'change', later));
  $('#music-list').addEventListener('click', (e) => {
    const b = e.target.closest('button[data-path]'); if (!b) return;
    send({ type: 'playlist.add', paths: [b.dataset.path], index: -1 });
    toast('In die Playlist gelegt'); announce('In die Playlist gelegt');
  });

  // ── Hörer ──
  on('listeners', (m) => {
    $('#ears-big').textContent = m.configured && !m.error ? String(m.listeners) : '–';
    $('#ears-sum').textContent = m.configured ? m.summary : 'Noch nicht eingerichtet. Am Sende-PC unter Einstellungen → Hörerstatistik den Server eintragen.';
    $('#ears-list').innerHTML = (m.history || []).map((x) => `<div class="li" role="listitem">${esc(x.at)}  ${esc(x.text)}</div>`).join('') || '<div class="li muted">Noch keine Änderungen seit dem Start.</div>';
  });
  $('#ears-refresh').addEventListener('click', () => send({ type: 'listeners.refresh' }));
  document.addEventListener('rf-tab', (e) => {
    if (e.detail === 'music') musicSearch(false);
    if (e.detail === 'ears') { send({ type: 'listeners.state' }); send({ type: 'listeners.refresh' }); }
  });
}
