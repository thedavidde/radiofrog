// Verbindung zur Windows-Engine (WebView2). Im normalen Browser läuft ein Demo-Modus (mock.js) – nur für Vorschau/Tests.
const host = window.chrome && window.chrome.webview;
const handlers = new Map();
let mock = null;

export const isDesktop = !!host;
/** Tablet-Fernbedienung: die Seite kommt vom Radiofrog-PC im selben Netzwerk, Nachrichten laufen über WebSocket. */
export let isRemote = false;
let ws = null;
let status = () => {};
export const onConnection = (fn) => { status = fn; };

export function send(msg, files) {
  if (isRemote) {
    if (ws && ws.readyState === 1) ws.send(JSON.stringify(msg));
  } else if (host) {
    if (files && files.length && host.postMessageWithAdditionalObjects) host.postMessageWithAdditionalObjects(msg, files);
    else host.postMessage(msg);
  } else if (mock) mock.handle(msg);
}

export function on(type, fn) {
  if (!handlers.has(type)) handlers.set(type, []);
  handlers.get(type).push(fn);
}

export function dispatch(m) {
  (handlers.get(m.type) || []).forEach((fn) => fn(m));
  (handlers.get('*') || []).forEach((fn) => fn(m));
}

/** Befehl im MIDI-Belegung-Stil ausführen („PLAYER 1-1 START/STOP“). */
export const cmd = (command) => send({ type: 'cmd', command });

/** Anfrage mit Antwort (Antwort trägt dieselbe id). */
let seq = 0;
export function request(msg, replyType) {
  const id = 'r' + ++seq;
  return new Promise((resolve) => {
    const fn = (m) => { if (m.id === id) { resolve(m); const l = handlers.get(replyType); l.splice(l.indexOf(fn), 1); } };
    on(replyType, fn);
    send({ ...msg, id });
  });
}

const TOKEN_KEY = 'rf-remote-token';
const getToken = () => { try { return localStorage.getItem(TOKEN_KEY) || ''; } catch { return ''; } };
const setToken = (t) => { try { t ? localStorage.setItem(TOKEN_KEY, t) : localStorage.removeItem(TOKEN_KEY); } catch { /* privater Modus */ } };

/** PIN am Radiofrog-PC eingeben → Schlüssel für dieses Tablet. */
export async function pair(pin) {
  const r = await fetch('api/pair', { method: 'POST', body: JSON.stringify({ pin }) });
  const j = await r.json().catch(() => ({}));
  if (!r.ok || !j.token) throw new Error(j.error || 'Kopplung fehlgeschlagen.');
  setToken(j.token);
}
export const forget = () => setToken('');

let failures = 0;
function connect() {
  const token = getToken();
  if (!token) { status('pair'); return; }
  status('connecting');
  const url = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws?t=' + encodeURIComponent(token);
  let opened = false;
  ws = new WebSocket(url);
  ws.onopen = () => { opened = true; failures = 0; status('online'); ws.send(JSON.stringify({ type: 'ready' })); };
  ws.onmessage = (e) => { try { dispatch(JSON.parse(e.data)); } catch { /* defekte Nachricht ignorieren */ } };
  ws.onclose = () => {
    if (!opened && ++failures >= 3) { fetch('api/hello').then((r) => r.ok).catch(() => false).then((up) => { if (up) { setToken(''); failures = 0; status('pair'); } else { status('offline'); setTimeout(connect, 3000); } }); return; }
    status('offline'); setTimeout(connect, 1500);
  };
}

export async function start() {
  if (!host && location.protocol.startsWith('http')) {
    try { const h = await (await fetch('api/hello', { cache: 'no-store' })).json(); isRemote = h && h.app === 'Radiofrog' && h.remote === 1; } catch { isRemote = false; }
  }
  if (isRemote) { document.documentElement.classList.add('remote'); connect(); return; }
  if (host) host.addEventListener('message', (e) => dispatch(e.data));
  else {
    
  }
  send({ type: 'ready' });
}
