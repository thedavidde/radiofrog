"""Radiofrog-Hauptfenster (GTK). Spricht mit der Engine über dieselben Nachrichten wie die Windows-Oberfläche:
„full“ bei Änderungen, „tick“ 20× pro Sekunde, Befehle zurück. Die Engine läuft als eigener Prozess (private Pipes)."""
import json, os, pathlib, queue, subprocess, threading, base64
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, Toggle, frame, scrolled, Speech
from top import TopMixin
from players import PlayersMixin
from playlist import PlaylistMixin
from carts import CartsMixin
from browser import BrowserMixin
from mixer import MixerMixin
from keys import KeysMixin
from layout import LayoutHost, LayoutMixin
import dialogs, settings as settings_ui, frogmix, otone, studio, listeners, musicdb

BASE = pathlib.Path(__file__).resolve().parent.parent


class App(Gtk.Window, LayoutMixin, TopMixin, PlayersMixin, PlaylistMixin, CartsMixin, BrowserMixin, MixerMixin, KeysMixin):

    def __init__(self):
        super().__init__(title='Radiofrog')
        cls(self, 'rf')
        self.set_default_size(1440, 900)
        self.set_position(Gtk.WindowPosition.CENTER)
        icon = BASE / 'icon.png'
        if not icon.exists():
            icon = BASE.parent / 'src' / 'Assets' / 'icon-256.png'
        if icon.exists():
            self.set_icon_from_file(str(icon))
        self.tick = None
        self.full = None
        self.set = None
        self.waves = {}
        self.auto_cues = {}
        self.wave_requested = set()
        self.replies = {}
        self.seq = 0
        self.closing = False
        self.ready = False
        self.zoom = 1.0
        self.tick_count = 0
        self.simple = False
        self.view_announce = False
        self.write_lock = threading.Lock()
        self.messages = queue.Queue()
        self.midi = None
        kit.apply_theme('system')

        overlay = Gtk.Overlay()
        self.add(overlay)
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        overlay.add(root)
        # unsichtbare Zeile für Ansagen (Ersatz, falls Orca keine Benachrichtigungen bekommt)
        self.live = lbl('')
        acc(self.live, None, None, Atk.Role.STATUSBAR)
        self.speech = Speech(self, self.live)
        root.pack_start(self.build_top(), False, False, 0)
        self.host = LayoutHost()
        self.players_w = self.build_players()
        # Einfache Ansicht: statt der Player eine einzige Zeile „Läuft gerade“
        self.simple_now = Gtk.Box(spacing=16)
        cls(self.simple_now, 'rf-pane')
        self.simple_title = lbl('', 'rf-title', ellipsize=True)
        self.simple_title.set_halign(Gtk.Align.START)
        self.simple_time = kit.quiet(lbl('', 'rf-clock rf-mono'))
        self.simple_now.pack_start(self.simple_title, True, True, 0)
        self.simple_now.pack_end(self.simple_time, False, False, 0)
        acc(self.simple_now, T('Läuft gerade'), role=Atk.Role.PANEL)
        self.simple_title.show()
        self.simple_time.show()
        self.simple_now.set_no_show_all(True)
        self.host.register('players', self.players_w)
        self.host.register('playlist', self.build_playlist())
        self.host.register('carts', self.build_carts())
        self.host.register('library', self.build_browser())
        mixer = self.build_mixer()
        for m in ('start', 'end', 'bottom'):
            getattr(mixer, 'set_margin_' + m)(0)
        self.host.register('mixer', mixer)
        self.host.set_simple_now(self.simple_now)
        root.pack_start(self.host, True, True, 0)
        root.pack_end(self.live, False, False, 0)
        self.live.set_size_request(1, 1)
        self.live.set_opacity(0)
        self.toasts = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        self.toasts.set_halign(Gtk.Align.END)
        self.toasts.set_valign(Gtk.Align.END)
        self.toasts.set_margin_end(18)
        self.toasts.set_margin_bottom(18)
        self.toasts.set_size_request(380, -1)
        overlay.add_overlay(self.toasts)
        overlay.set_overlay_pass_through(self.toasts, True)
        self.init_keys()
        self.connect('delete-event', self.on_close)
        self.start_engine()
        GLib.timeout_add(25, self.drain)
        # Prüfhilfe (nur mit gesetzter Umgebungsvariable): Python-Anweisungen aus einer Datei gegen das Fenster ausführen
        self.test_eval = os.environ.get('RADIOFROG_TEST_EVAL')
        if self.test_eval:
            GLib.timeout_add(300, self.run_test_eval)
        self.show_all()
        self.after_show()

    def after_show(self):
        vis(self.ramp, False)
        vis(self.pl_empty, True)
        vis(self.ad_btn, False)
        vis(self.news_btn, False)
        vis(self.rotation_info, False)
        vis(self.cart_mode, False)
        for t in self.tiles:
            vis(t.vol, False)
        for p in self.players.values():
            vis(p['error'], False)
            vis(p['next'], False)
            vis(p['type'], False)

    # ══════════════ Verbindung zur Engine ══════════════

    def start_engine(self):
        engine = os.environ.get('RADIOFROG_ENGINE') or str(BASE / 'engine' / 'Radiofrog.Linux')
        args = [engine] if not engine.endswith('.dll') else ['dotnet', engine]
        # Fehlerausgabe der Engine in ein Protokoll (für Fehlerberichte), höchstens 1 MB
        logdir = pathlib.Path(os.environ.get('XDG_STATE_HOME') or pathlib.Path.home() / '.local' / 'state') / 'radiofrog'
        try:
            logdir.mkdir(parents=True, exist_ok=True)
            log = logdir / 'engine.log'
            if log.exists() and log.stat().st_size > 1024 * 1024:
                log.replace(logdir / 'engine.old.log')
            self.engine_log = open(log, 'a', encoding='utf-8')
        except OSError:
            self.engine_log = subprocess.DEVNULL
        try:
            self.process = subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=self.engine_log, text=True, bufsize=1, encoding='utf-8')
        except OSError as ex:
            self.process = None
            kit.message(self, T('Engine konnte nicht gestartet werden: ') + str(ex))
            return
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        for line in self.process.stdout:
            try:
                self.messages.put(json.loads(line))
            except ValueError:
                pass
        self.messages.put({'type': 'exit', 'code': self.process.wait()})

    def drain(self):
        batch = []
        while True:
            try:
                batch.append(self.messages.get_nowait())
            except queue.Empty:
                break
        # nur den neuesten Tick zeichnen (falls die Oberfläche kurz nicht hinterherkommt)
        last_tick = max((i for i, m in enumerate(batch) if m.get('type') == 'tick'), default=-1)
        for i, m in enumerate(batch):
            if m.get('type') == 'tick' and i != last_tick:
                continue
            try:
                self.receive(m)
            except Exception as ex:  # eine fehlerhafte Nachricht darf die Sendung nicht anhalten
                import traceback
                traceback.print_exc()
        return not self.closing

    def send(self, msg=None, **kw):
        msg = dict(msg or {}, **kw)
        if not self.process or self.process.poll() is not None:
            return
        try:
            with self.write_lock:
                self.process.stdin.write(json.dumps(msg, ensure_ascii=False) + '\n')
                self.process.stdin.flush()
        except (OSError, ValueError):
            self.toast(T('Verbindung zur Audio-Engine beendet.'), 'error')

    def cmd(self, command):
        self.send(type='cmd', command=command)

    def request(self, msg, reply):
        self.seq += 1
        msg['id'] = 'g' + str(self.seq)
        self.replies[msg['id']] = reply
        self.send(msg)

    def receive(self, m):
        kind = m.get('type')
        rid = m.get('id')
        if rid and rid in self.replies:
            self.replies.pop(rid)(m)
            return
        if kind == 'tick':
            self.on_tick(m)
        elif kind == 'full':
            self.on_full(m)
        elif kind == 'settings':
            self.set = m
            self.on_settings()
            if settings_ui.current:
                settings_ui.current.on_payload(m)
        elif kind == 'notice':
            self.toast(m.get('text'), m.get('kind') or 'info')
        elif kind == 'say':
            self.say(m.get('text'), m.get('urgent', False), force=True)
        elif kind == 'wave':
            if m.get('path') and isinstance(m.get('auto'), dict):
                au = m['auto']
                self.auto_cues[m['path']] = (au.get('cueIn') or 0, au.get('cueOut') or 0, au.get('startNext') or 0)
            if m.get('path') and m.get('peaks'):
                self.waves[m['path']] = base64.b64decode(m['peaks'])
                self.redraw_waves()
        elif kind == 'listeners':
            listeners.Listeners.on_state(m)
        elif kind == 'remote':
            if settings_ui.current:
                settings_ui.current.on_remote(m)
        elif kind == 'studio.wave':
            studio.Studio.on_wave(m)
        elif kind in ('studio', 'studio.status', 'studio.progress', 'studio.busy', 'studio.done'):
            if studio.Studio.current:
                studio.Studio.current.on_message(m)
        elif kind == 'otone.result':
            if otone.SoundBites.current:
                otone.SoundBites.current.on_result(m)
        elif kind == 'cue.wave':
            if dialogs.CueEditor.current:
                dialogs.CueEditor.current.on_detail(m)
        elif kind == 'library.updated':
            self.search()
        elif kind == 'midi.activity':
            if settings_ui.current:
                settings_ui.current.on_midi_activity(m.get('desc'))
        elif kind in ('midi.learned', 'midi.map'):
            if settings_ui.current:
                settings_ui.current.on_message(m)
        elif kind in ('update.info', 'update.progress', 'update.result'):
            if settings_ui.current:
                settings_ui.current.on_message(m)
            elif kind == 'update.result':
                self.say(m.get('message') if m.get('ok') else T('Update fehlgeschlagen: ') + str(m.get('error')), not m.get('ok'))
        elif kind == 'midi.leds':
            if self.midi:
                self.midi.leds(m.get('leds') or [])
        elif kind == 'midi.reconnect':
            if self.midi:
                self.midi.reconnect()
        elif kind == 'theme':
            # neues Farbschema sofort übernehmen (die Engine schickt dafür kein neues „full“)
            if self.set and self.set.get('settings') is not None:
                self.set['settings']['Theme'] = m.get('mode')
            if self.full:
                self.full['settings']['theme'] = m.get('mode')
            self.apply_look()
        elif kind == 'started':
            self.send(type='ready')
            self.send(type='settings.get')
            from midi import Midi
            self.midi = Midi(self)
        elif kind and kind.startswith('production'):
            frogmix.receive(self, m)
        elif kind == 'app.quit':
            self.quit_app()
        elif kind == 'app.restart':
            self.restart()
        elif kind == 'fatal':
            self.closing = True
            kit.message(self, m.get('text') or T('Radiofrog konnte nicht gestartet werden.'))
            Gtk.main_quit()
        elif kind == 'exit':
            if not self.closing:
                kit.message(self, T('Die Audio-Engine wurde beendet.') if not m.get('code') else T('Radiofrog konnte nicht gestartet werden. Bitte Testzugang und Internetverbindung prüfen.'))
                self.closing = True
                Gtk.main_quit()

    def peaks(self, path):
        if not path:
            return None
        if path in self.waves:
            return self.waves[path]
        if path not in self.wave_requested:
            self.wave_requested.add(path)
            self.send(type='wave', path=path)
        return None

    def retry_waves(self):
        self.wave_requested = {p for p in self.wave_requested if p in self.waves}

    def redraw_waves(self):
        for p in self.players.values():
            p['wave'].queue_draw()
        if dialogs.CueEditor.current:
            dialogs.CueEditor.current.wave.queue_draw()

    # ══════════════ Zustand ══════════════

    def on_full(self, f):
        first = self.full is None
        self.full = f
        st = f.get('settings') or {}
        try:
            self.apply_notes()
        except Exception:
            pass
        self.set_title((st.get('station') or 'Radiofrog') + ' – Radiofrog')
        self.render_playlist()
        self.render_carts()
        self.render_log()
        vis(self.mixer_pane, st.get('showMixer', True) and not st.get('simpleView', False))
        self.apply_view(bool(st.get('simpleView', False)))
        self.apply_layout()
        self.apply_mixer_parts()
        if first:
            self.search()
            self.apply_look()
            if not st.get('tourDone'):
                GLib.timeout_add(600, lambda: (dialogs.Tour.show(self), False)[-1])
            GLib.idle_add(lambda: (self.focus_area('playlist'), False)[-1])

    def apply_view(self, simple):
        """Einfache Ansicht: nur Playlist, „Läuft gerade“ und die wichtigsten Knöpfe; Tab bleibt in der Playlist."""
        changed = simple != self.simple
        self.simple = simple
        vis(self.players_w, not simple)
        vis(self.simple_now, simple)
        vis(self.cart_pane, not simple)
        vis(self.browser_pane, not simple)
        self.host.simple = simple
        self.host.queue_resize()
        for b in (self.autonext_btn, self.talk_btn, self.mon_btn, self.rec_btn, self.midi_chip):
            vis(b, not simple)
        if simple:
            vis(self.ad_btn, False)
            vis(self.news_btn, False)
        first = not getattr(self, 'view_ready', False)
        self.view_ready = True
        if not changed:
            return
        GLib.idle_add(lambda: (self.focus_area('playlist'), False)[-1])
        if not first:
            self.view_announce = False
            self.say(T('Einfache Ansicht. Nur Playlist und laufender Titel. Tab bleibt in der Playlist, F6 springt zur Kopfleiste, F10 öffnet die Menüleiste. Zurück mit Strg+Umschalt+E.') if simple
                     else T('Erweiterte Ansicht. Alle Bereiche sind wieder da.'), True)

    def set_view(self, simple):
        if simple == self.simple:
            return
        self.view_announce = True
        self.send(type='ui.prefs', simpleView=simple)

    def render_simple_now(self, t):
        if not self.simple:
            return
        pd = next((p for p in sorted(t.get('players', []), key=lambda x: x.get('pos', 0)) if p['state'] == 'playing'), None)
        tr = self.player_track(pd['name']) if pd else None
        if not pd or not tr:
            text(self.simple_title, T('Nichts läuft'))
            text(self.simple_time, '')
            return
        title = tr.get('title') or os.path.splitext(os.path.basename(tr.get('path') or ''))[0]
        text(self.simple_title, title + (' – ' + tr['artist'] if tr.get('artist') else ''))
        text(self.simple_time, '−' + kit.ftime(max(0, tr['cueOut'] - pd.get('pos', 0)), False))

    def on_tick(self, t):
        prev = self.tick
        self.tick = t
        self.render_voice(t)
        self.render_rotation(t)
        if dialogs.CueEditor.current:
            dialogs.CueEditor.current.preview_position(t.get('editorPreview'))
        frogmix.preview_position(self, t.get('editorPreview'))
        if self.full is None:
            return
        if prev is None or prev['carts']['page'] != t['carts']['page']:
            self.render_carts()
        if prev is None or [i.get('name') for i in prev.get('inputs', [])] != [i.get('name') for i in t.get('inputs', [])]:
            self.build_strips()
        self.apply_player_count(any(p.get('name') == 'C' for p in t.get('players', [])))
        self.render_top(t)
        self.render_simple_now(t)
        self.render_players(t)
        self.render_ramp(t)
        self.watch(prev, t)
        self.tick_carts(t)
        self.tick_mixer(t)
        self.update_schedule()
        if self.tabs.get_current_page() == 3:
            self.render_encoders(t)
        lib = t.get('library') or {}
        text(self.lib_status, (lib.get('status') or '') if lib.get('scanning') else (str(lib.get('count')) + T(' Titel')) if lib.get('count') else '')
        self.tick_count += 1
        if self.tick_count % 60 == 0:
            self.retry_waves()

    def on_settings(self):
        s = (self.set or {}).get('settings') or {}
        self.build_strips()
        self.speech.via = s.get('SpeechVia') or 'auto'
        self.speech.mode = s.get('StatusOutputMode') or 'both'
        self.zoom = s.get('UiScale') or 1.0
        self.show_cart_faders(s.get('CartFaders', True), False)
        self.apply_look()
        if self.midi:
            self.midi.configure(s.get('Midi') or {})

    def apply_look(self):
        s = (self.set or {}).get('settings') or {}
        compact = (self.full or {}).get('settings', {}).get('compact', s.get('Compact', False))
        kit.apply_theme(s.get('Theme') or (self.full or {}).get('settings', {}).get('theme') or 'system', self.zoom, compact)
        # selbst gezeichnete Teile (Wellenform, Pegel, Carts) mit den neuen Farben neu malen
        def redraw(w):
            w.queue_draw()
            if isinstance(w, Gtk.Container):
                for c in w.get_children():
                    redraw(c)
        redraw(self)

    def set_zoom(self, z, save):
        z = max(0.7, min(2.0, round(z * 20) / 20))
        if abs(z - self.zoom) < 0.001:
            return
        self.zoom = z
        self.apply_look()
        if save:
            if self.set and self.set.get('settings') is not None:
                self.set['settings']['UiScale'] = z
            self.send(type='ui.prefs', uiScale=z)
            self.say('Zoom ' + str(round(z * 100)) + ' Prozent')

    # ══════════════ Hinweise ══════════════

    def toast(self, text_, kind='info'):
        if not text_ or not str(text_).strip():
            return
        b = lbl(text_, 'rf-toast', wrap=True)
        cls(b, kind)
        b.set_max_width_chars(48)
        kit.quiet(b)
        self.toasts.pack_end(b, False, False, 0)
        b.show()
        kids = self.toasts.get_children()
        while len(kids) > 4:
            self.toasts.remove(kids[0])
            kids = self.toasts.get_children()
        GLib.timeout_add(9000 if kind == 'error' else 5000, lambda: (b.get_parent() and self.toasts.remove(b), False)[-1])
        self.say(text_, kind == 'error')

    def say(self, text_, urgent=False, force=False):
        """Ansage für Screenreader – Ereignismeldungen nur, wenn eingeschaltet; Abfragen per Alt-Taste immer."""
        self.speech.say(text_, urgent)

    def run_test_eval(self):
        try:
            if os.path.exists(self.test_eval):
                code = open(self.test_eval, encoding='utf-8').read()
                os.unlink(self.test_eval)
                out = {}
                try:
                    exec(code, {'app': self, 'Gtk': Gtk, 'GLib': GLib, 'out': out})
                except Exception as ex:
                    out['error'] = repr(ex)
                with open(self.test_eval + '.out', 'w', encoding='utf-8') as f:
                    json.dump(out, f, ensure_ascii=False, default=str)
        except OSError:
            pass
        return not self.closing

    def add_library_folder(self, parent=None):
        f = kit.choose(parent or self, T('Musikordner hinzufügen'), folder=True)
        if f:
            self.send(type='library.addFolder', path=f[0])

    # ══════════════ Beenden ══════════════

    def on_close(self, *_):
        self.quit_app()
        return True

    def quit_app(self):
        if self.closing:
            Gtk.main_quit()
            return
        self.closing = True
        # offene modale Dialoge (Einführung, Cue-Editor …) zuerst schließen, sonst endet nur deren Schleife
        for w in Gtk.Window.list_toplevels():
            if isinstance(w, Gtk.Dialog) and w.get_visible():
                w.response(Gtk.ResponseType.DELETE_EVENT)
        self.send(type='quit')
        if self.midi:
            self.midi.close()
        try:
            if self.process:
                self.process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            self.process.kill()
        Gtk.main_quit()

    def restart(self):
        """Nach einem Update: neu starten."""
        self.quit_app()
        os.execv('/usr/bin/radiofrog' if os.path.exists('/usr/bin/radiofrog') else '/usr/bin/python3', ['/usr/bin/radiofrog'] if os.path.exists('/usr/bin/radiofrog') else ['/usr/bin/python3', str(BASE / 'gui' / 'main.py')])


def main():
    GLib.set_prgname('radiofrog')
    GLib.set_application_name('Radiofrog')
    App()
    Gtk.main()
