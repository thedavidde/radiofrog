"""Frogmix – Übergänge hören und gestalten. Die Arbeitskopie liegt in der Engine (FrogmixSession), dieses Fenster
schickt Bearbeitungsschritte und zeigt den Stand. Alles per Tastatur bedienbar, die Zeitleiste ist nur Zugabe."""
import math, uuid
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, popup, parse_num
from widgets import Timeline

current = None


def open(app, ids):
    global current
    if current is not None:
        current.present()
        return
    current = Frogmix(app)
    current.show_all()
    current.after_show()
    app.send(type='production.new', ids=ids)


def receive(app, m):
    if current is not None:
        current.on_message(m)


def preview_position(app, st):
    if current is not None:
        current.preview_position(st)


def clock(t):
    t = max(0.0, t or 0)
    h, r = divmod(t, 3600)
    mi, s = divmod(r, 60)
    return f'{int(h):02}:{int(mi):02}:{s:04.1f}'


def parse_clock_time(s):
    parts = (s or '').strip().replace(',', '.').split(':')
    if len(parts) > 3:
        return None
    v = 0.0
    for i, p in enumerate(parts):
        try:
            n = float(p)
        except ValueError:
            return None
        if n < 0 or (i > 0 and n >= 60):
            return None
        v = v * 60 + n
    return v


class Frogmix(Gtk.Window):
    def __init__(self, app):
        super().__init__(title=T('Frogmix – Übergänge hören und gestalten'))
        cls(self, 'rf')
        self.app = app
        self.set_transient_for(app)
        self.set_modal(True)
        self.set_default_size(1220, 900)
        self.set_position(Gtk.WindowPosition.CENTER_ON_PARENT)
        self.clips = []
        self.index = 0
        self.busy = False
        self.dirty = False
        self.preview = None
        self.preview_from = 0
        self.cursor = 0.0
        self.audition = 0.0
        self.paused = False
        self.changed = set()
        self.loading = False
        self.wave_req = None
        self.buttons = []
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        outer.set_margin_start(20)
        outer.set_margin_end(20)
        outer.set_margin_top(12)
        outer.set_margin_bottom(12)
        sc = kit.scrolled(outer)
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        root.pack_start(sc, True, True, 0)
        self.add(root)
        outer.pack_start(lbl(T('Übergang wählen, vorhören und den Einsatz früher oder später setzen. Fertige Sendung unten exportieren. Änderungen bleiben zunächst in dieser Arbeitskopie.'), 'rf-dim', wrap=True), False, False, 0)
        tb = Gtk.Box(spacing=6)
        outer.pack_start(tb, False, False, 4)
        self.add_btn(tb, T('Dateien hinzufügen …'), self.add_files)
        self.add_menu(tb, T('Projekt …'), [(T('Öffnen …'), self.open_project), (T('Speichern …'), self.save_project)])
        self.add_btn(tb, T('Rückgängig'), lambda: self.send('production.history', redo=False))
        self.add_btn(tb, T('Wiederholen'), lambda: self.send('production.history', redo=True))
        self.summary = lbl('', 'rf-dim')
        outer.pack_start(self.summary, False, False, 0)
        editor = Gtk.Box(spacing=18)
        editor.set_valign(Gtk.Align.START)
        outer.pack_start(editor, False, False, 8)
        left = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        left.set_size_request(260, -1)
        left.set_valign(Gtk.Align.START)
        left.set_halign(Gtk.Align.START)
        editor.pack_start(left, False, False, 0)
        left.pack_start(lbl(T('Deine Sendung'), 'rf-head'), False, False, 0)
        self.list = Gtk.ListBox()
        self.list.set_selection_mode(Gtk.SelectionMode.MULTIPLE)
        l = Gtk.Label(label=T('_Sendungsfolge'), use_underline=True, xalign=0)
        l.set_mnemonic_widget(self.list)
        left.pack_start(l, False, False, 0)
        acc(self.list, T('Sendungsfolge'), T('Pfeiltasten wählen den Übergang vom vorherigen zu diesem Element. Strg+A wählt alle für Details. Alt+Links und Alt+Rechts wechseln den Übergang.'))
        self.list.connect('selected-rows-changed', self.selection_changed)
        lsc = kit.scrolled(self.list)
        lsc.set_size_request(260, 360)
        left.pack_start(lsc, False, False, 0)
        order = Gtk.Box()
        left.pack_start(order, False, False, 0)
        self.add_menu(order, T('Element bearbeiten …'), [(T('Nach oben'), lambda: self.send('production.move', direction=-1)), (T('Nach unten'), lambda: self.send('production.move', direction=1)), (T('Entfernen'), self.remove)])
        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        right.set_valign(Gtk.Align.START)
        editor.pack_start(right, True, True, 0)
        self.pair = lbl(T('Übergang'), 'rf-head')
        right.pack_start(self.pair, False, False, 0)
        self.overlap = lbl('', 'rf-dim', wrap=True)
        self.overlap.set_selectable(True)
        acc(self.overlap, T('Übergang in Worten'))
        right.pack_start(self.overlap, False, False, 0)
        self.timeline = Timeline()
        self.timeline.move_incoming = lambda s: self.send('production.nudge', seconds=s)
        self.timeline.change_fade = lambda s: self.send('production.fade', seconds=s)
        self.timeline.seek = self.seek_to
        right.pack_start(self.timeline, False, False, 4)
        tr = Gtk.Box(spacing=6)
        right.pack_start(tr, False, False, 0)
        self.add_btn(tr, T('Zurück'), lambda: self.navigate(-1), T('Vorherigen Übergang wählen, Alt+Links'))
        self.add_btn(tr, T('Vorhören'), lambda: self.do_preview(False), T('Aktuellen Übergang vorhören, Strg+Leertaste'))
        self.add_btn(tr, T('Pause / weiter'), self.pause)
        self.add_btn(tr, T('Stopp'), self.stop)
        self.add_btn(tr, T('Weiter'), lambda: self.navigate(1), T('Nächsten Übergang wählen, Alt+Rechts'))
        self.position = lbl('', 'rf-dim')
        acc(self.position, T('Vorhörposition'))
        right.pack_start(self.position, False, False, 0)
        nudge = Gtk.Box(spacing=6)
        right.pack_start(nudge, False, False, 0)
        self.add_btn(nudge, T('Früher'), lambda: self.do_nudge(-1), T('Einsatz früher, Strg+Links'))
        self.add_btn(nudge, T('Später'), lambda: self.do_nudge(1), T('Einsatz später, Strg+Rechts'))
        self.step = Gtk.ComboBoxText()
        for v in ('0.1', '0.5', '1.0'):
            self.step.append(v, v + ' s')
        self.step.set_active_id('0.5')
        acc(self.step, T('Schrittweite für Einsatz und Blende'))
        nudge.pack_start(self.step, False, False, 8)
        fl = Gtk.Label(label=T('Blende'))
        nudge.pack_start(fl, False, False, 0)
        self.fade = Gtk.ComboBoxText()
        for v in (0, .25, .5, 1, 2, 4, 8):
            self.fade.append(f'{v:g}', f'{v:g} s')
        acc(self.fade, T('Ausblenddauer des vorherigen Titels'))
        fl.set_mnemonic_widget(self.fade)
        self.fade.connect('changed', self.fade_changed)
        nudge.pack_start(self.fade, False, False, 0)
        pr = Gtk.Box(spacing=6)
        right.pack_start(pr, False, False, 6)
        self.add_btn(pr, T('Weich überblenden'), lambda: self.send('production.transition', overlap=2))
        self.add_btn(pr, T('Sprache über Musik'), lambda: self.send('production.voice'))
        self.add_menu(pr, T('Mehr …'), [(T('Direkt anschließen'), lambda: self.send('production.transition', overlap=0)), (T('Original hören'), lambda: self.do_preview(True)),
                                        (T('Zeitfenster vergrößern'), lambda: self.zoom(0.5)), (T('Zeitfenster verkleinern'), lambda: self.zoom(2)),
                                        (T('Vorhörposition 5 Sekunden zurück'), lambda: self.seek(-5)), (T('Vorhörposition 5 Sekunden vor'), lambda: self.seek(5))])
        self.details = Gtk.Expander(label=T('Details: Cue-Punkte, Titel und weitere Einstellungen'))
        acc(self.details, T('Erweiterte Einstellungen ein- oder ausklappen'))
        outer.pack_start(self.details, False, False, 10)
        for w in (outer,):
            w.set_valign(Gtk.Align.START)
        db = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        self.details.add(db)
        db.pack_start(lbl(T('Nur geänderte Felder werden für die gewählten Elemente übernommen. Änderungen werden beim Vorhören, Speichern oder Auswahlwechsel automatisch geprüft und übernommen.'), 'rf-dim', wrap=True), False, False, 0)
        grid = Gtk.Grid(column_spacing=12, row_spacing=2, column_homogeneous=True)
        db.pack_start(grid, False, False, 0)
        self.fields = {}
        for i, (key, name) in enumerate([('start', T('Start ab Sendungsbeginn')), ('cueIn', 'Cue-In'), ('cueOut', 'Cue-Out'), ('gain', T('Pegel (dB)')), ('fadeIn', T('Einblenden (Sekunden)')),
                                         ('fadeOut', T('Ausblenden (Sekunden)')), ('intro', T('Ramp / Intro-Ende (Dateizeit)')), ('title', T('Titel')), ('artist', T('Interpret'))]):
            cell = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
            l = Gtk.Label(label=name, xalign=0)
            e = Gtk.Entry()
            l.set_mnemonic_widget(e)
            acc(e, name)
            e.connect('changed', lambda w, k=key: None if self.loading else self.changed.add(k))
            cell.pack_start(l, False, False, 0)
            cell.pack_start(e, False, False, 0)
            grid.attach(cell, i % 3, i // 3, 1, 1)
            self.fields[key] = e
        tl = Gtk.Label(label=T('Art'), xalign=0)
        self.type = Gtk.ComboBoxText()
        for v, n in (('music', T('Musik')), ('voice', 'Voicetrack'), ('jingle', 'Jingle'), ('ad', T('Werbung')), ('news', T('Nachrichten')), ('other', T('Sonstiges'))):
            self.type.append(v, n)
        tl.set_mnemonic_widget(self.type)
        acc(self.type, T('Art'))
        self.type.connect('changed', lambda *_: None if self.loading else self.changed.add('type'))
        db.pack_start(tl, False, False, 0)
        db.pack_start(self.type, False, False, 0)
        dbt = Gtk.Box(spacing=6)
        db.pack_start(dbt, False, False, 4)
        self.add_btn(dbt, T('Änderungen übernehmen'), self.commit)
        self.add_btn(dbt, T('Titeldaten in Playlist übernehmen'), self.apply_playlist)
        self.add_btn(dbt, T('Alle Übergänge weich setzen'), lambda: self.send('production.arrange'))
        ml = Gtk.Label(label=T('Master-Pegel (dB)'), xalign=0)
        self.master = Gtk.Entry()
        self.master.set_text('-6')
        ml.set_mnemonic_widget(self.master)
        acc(self.master, T('Master-Pegel (dB)'), T('Der Export-Spitzenbegrenzer schützt bei -1 dBFS.'))
        self.master.connect('changed', lambda *_: None if self.loading else self.changed.add('master'))
        db.pack_start(ml, False, False, 0)
        db.pack_start(self.master, False, False, 0)
        self.duck = Gtk.CheckButton(label=T('Musik unter Sprache automatisch absenken'))
        self.duck.set_active(True)
        self.duck.connect('toggled', lambda *_: None if self.loading else self.changed.add('duck'))
        db.pack_start(self.duck, False, False, 0)
        self.insert = Gtk.CheckButton(label=T('Fertige Sendung zusätzlich in die Playlist einfügen'))
        outer.pack_start(self.insert, False, False, 4)
        outer.pack_start(lbl(T('Tastatur: Strg+Leertaste vorhören · Strg+Punkt stoppen · Strg+Links/Rechts früher/später · Alt+Links/Rechts Übergang wechseln · Strg+Z/Y rückgängig/wiederholen · Strg+E exportieren · Strg+S Projekt speichern.'), 'rf-dim', wrap=True), False, False, 0)
        self.status = lbl(T('Bereit.'), wrap=True)
        acc(self.status, T('Vorproduktion: Status'), None, Atk.Role.STATUSBAR)
        self.status.set_margin_start(20)
        self.status.set_margin_end(20)
        self.status.set_selectable(True)
        root.pack_start(self.status, False, False, 4)
        self.progress = Gtk.ProgressBar()
        self.progress.set_margin_start(20)
        self.progress.set_margin_end(20)
        root.pack_start(self.progress, False, False, 0)
        foot = Gtk.Box(spacing=8)
        foot.set_margin_start(20)
        foot.set_margin_end(20)
        foot.set_margin_bottom(14)
        foot.set_margin_top(6)
        self.abort = btn(T('Vorgang abbrechen'), None, None, lambda: self.app.send(type='production.cancel'))
        foot.pack_start(self.abort, False, False, 0)
        foot.pack_end(btn(T('Schließen'), None, None, self.try_close), False, False, 0)
        exp = btn(T('Frogmix als WAV exportieren …'), None, None, self.export)
        self.buttons.append(exp)
        foot.pack_end(exp, False, False, 0)
        root.pack_start(foot, False, False, 0)
        self.connect('key-press-event', self.keys)
        self.connect('delete-event', lambda *_: (self.try_close(), True)[-1])

    def after_show(self):
        vis(self.abort, False)
        vis(self.progress, False)
        self.list.grab_focus()

    # ── Bausteine ──
    def add_btn(self, box, label, action, name=None):
        b = btn(label, name or label, None, lambda: None if self.busy else action())
        self.buttons.append(b)
        box.pack_start(b, False, False, 0)
        return b

    def add_menu(self, box, label, items):
        b = btn(label, label, T('Mit Eingabe oder Leertaste öffnen; Pfeiltasten wählen, Eingabe ausführen.'), None)
        b.connect('clicked', lambda w: None if self.busy else popup([(t, a) for t, a in items], w))
        self.buttons.append(b)
        box.pack_start(b, False, False, 0)

    def say(self, s, urgent=False):
        text(self.status, s)
        self.app.say(s, urgent)

    def send(self, kind, **kw):
        if self.busy:
            return
        if kind not in ('production.history',) and not self.commit(refresh=False):
            return
        self.app.send(type=kind, index=self.index, **kw)

    def step_value(self):
        return float(self.step.get_active_id() or 0.5)

    # ── Nachrichten der Engine ──
    def on_message(self, m):
        k = m.get('type')
        if k == 'production':
            if m.get('clips') is None:
                return
            self.clips = list(m['clips'])
            self.index = m.get('index', 0)
            self.dirty = m.get('dirty', False)
            self.project_master = m.get('masterDb', -6)
            self.project_duck = m.get('duckVoice', True)
            self.refresh()
            text(self.summary, F('{0} Elemente · Sendungslänge {1}', len(self.clips), clock(m.get('duration', 0))))
            if m.get('message'):
                self.say(m['message'])
        elif k == 'production.status':
            self.say(m.get('text') or '', m.get('error', False))
            if m.get('error'):
                self.details.set_expanded(True) if any(self.changed) else None
        elif k == 'production.busy':
            self.busy = m.get('busy', False)
            for b in self.buttons:
                b.set_sensitive(not self.busy)
            self.list.set_sensitive(not self.busy)
            vis(self.abort, self.busy)
            if not self.busy and getattr(self, 'close_when_done', False):
                self.close_when_done = False
                self.destroy_now()
        elif k == 'production.progress':
            v = m.get('value', -1)
            vis(self.progress, v >= 0)
            if v >= 0:
                self.progress.set_fraction(v)
        elif k == 'production.previewing':
            self.preview = m.get('path')
            self.preview_from = m.get('from', 0)
            self.paused = False
        elif k == 'production.waves':
            if m.get('req') == self.wave_req:
                self.timeline.peaks = m.get('peaks') or {}
                self.timeline.queue_draw()

    def refresh(self):
        self.loading = True
        for c in self.list.get_children():
            self.list.remove(c)
        for c in self.clips:
            r = Gtk.ListBoxRow()
            b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
            b.set_margin_start(5)
            b.set_margin_top(4)
            b.set_margin_bottom(4)
            t1 = kit.quiet(lbl(c.get('label') or '', wrap=True))
            t2 = kit.quiet(lbl(c.get('timing') or '', 'rf-small rf-dim'))
            b.pack_start(t1, False, False, 0)
            b.pack_start(t2, False, False, 0)
            r.add(b)
            r.clip = c
            acc(r, c.get('description') or c.get('label'))
            self.list.add(r)
        self.list.show_all()
        row = self.list.get_row_at_index(min(self.index, len(self.clips) - 1)) if self.clips else None
        if row:
            self.list.unselect_all()
            self.list.select_row(row)
            row.grab_focus() if self.list.get_focus_child() is not None or self.get_focus() is None else None
        self.loading = False
        self.load_fields()
        self.show_transition()

    def selected(self):
        return [r.clip for r in self.list.get_selected_rows() if hasattr(r, 'clip')]

    def selection_changed(self, *_):
        if self.loading:
            return
        rows = self.list.get_selected_rows()
        if not rows:
            return
        if not self.commit(refresh=False):
            return
        f = self.get_focus()
        cur = f if isinstance(f, Gtk.ListBoxRow) and f.is_selected() else rows[0]
        self.index = cur.get_index()
        self.stop()
        self.load_fields()
        self.show_transition()

    def load_fields(self):
        sel = self.selected()
        c = sel[0] if sel else (self.clips[self.index] if 0 <= self.index < len(self.clips) else None)
        self.editing = [x['id'] for x in sel] or ([c['id']] if c else [])
        if not c:
            return
        self.loading = True
        f = self.fields
        f['start'].set_text(clock(c['start']))
        f['cueIn'].set_text(clock(c['cueIn']))
        f['cueOut'].set_text(clock(c['cueOut']))
        f['intro'].set_text('' if (c.get('intro') or -1) < 0 else clock(c['intro']))
        f['gain'].set_text(f"{c.get('gain', 0):.1f}")
        f['fadeIn'].set_text(f"{c['fadeIn']:.2f}")
        f['fadeOut'].set_text(f"{c['fadeOut']:.2f}")
        f['title'].set_text(c.get('title') or '')
        f['artist'].set_text(c.get('artist') or '')
        self.type.set_active_id(c.get('type') or 'music')
        self.master.set_text(f"{getattr(self, 'project_master', -6):.1f}")
        self.duck.set_active(getattr(self, 'project_duck', True))
        self.loading = False
        self.changed = set()

    def invalid(self, e, msg):
        cls(e, 'rf-invalid')
        acc(e, None, T('ungültig'))
        self.details.set_expanded(True)
        e.grab_focus()
        self.say(msg, True)
        return None

    def commit(self, refresh=True):
        if not self.changed:
            return True
        fields = {}
        for k in self.changed:
            if k in ('start', 'cueIn', 'cueOut', 'intro'):
                e = self.fields[k]
                if k == 'intro' and not e.get_text().strip():
                    fields[k] = -1
                    continue
                v = parse_clock_time(e.get_text())
                if v is None:
                    return self.invalid(e, T('Ungültige Zeit: ') + {'start': 'Start', 'cueIn': 'Cue-In', 'cueOut': 'Cue-Out', 'intro': 'Ramp'}[k]) is not None
                fields[k] = v
            elif k in ('gain', 'fadeIn', 'fadeOut'):
                v = parse_num(self.fields[k].get_text())
                if v is None or math.isnan(v) or math.isinf(v):
                    return self.invalid(self.fields[k], T('Ungültige Zahl: ') + {'gain': T('Pegel'), 'fadeIn': T('Einblenden'), 'fadeOut': T('Ausblenden')}[k]) is not None
                fields[k] = v
            elif k in ('title', 'artist'):
                fields[k] = self.fields[k].get_text()
            elif k == 'type':
                fields[k] = self.type.get_active_id() or 'music'
            elif k == 'master':
                v = parse_num(self.master.get_text())
                if v is None:
                    return self.invalid(self.master, T('Ungültige Zahl: ') + T('Master-Pegel')) is not None
                fields['masterDb'] = v
            elif k == 'duck':
                fields['duckVoice'] = self.duck.get_active()
        for e in list(self.fields.values()) + [self.master]:
            cls(e, 'rf-invalid', False)
        self.changed = set()
        self.app.send(type='production.commit', index=self.index, ids=self.editing, fields=fields)
        return True

    def show_transition(self):
        i = self.index
        n = len(self.clips)
        text(self.pair, T('Sendungsbeginn') if i <= 0 else F('Übergang {0} von {1}', i, max(0, n - 1)))
        c = self.clips[i] if 0 <= i < n else None
        text(self.overlap, c.get('describe') if c else T('Dateien hinzufügen oder eine Playlist-Auswahl öffnen.'))
        tl = self.timeline
        tl.clips = self.clips
        tl.incoming = max(0, i)
        self.cursor = c['start'] if c else 0
        self.audition = max(0, self.cursor - 5)
        tl.start = max(0, self.cursor - tl.seconds * 0.3)
        tl.cursor = self.cursor
        tl.peaks = {}
        tl.queue_draw()
        self.loading = True
        fade = self.clips[i - 1]['fadeOut'] if i > 0 else 0
        fid = f'{round(fade, 2):g}'
        if not self.fade.set_active_id(fid):
            self.fade.append(fid, fid + ' s')
            self.fade.set_active_id(fid)
        self.loading = False
        self.show_position()
        self.load_waves()

    def load_waves(self):
        tl = self.timeline
        ids = [c['id'] for c in tl.visible_clips()]
        if not ids:
            return
        self.wave_req = uuid.uuid4().hex
        self.app.send(type='production.waves', req=self.wave_req, ids=ids, **{'from': tl.start}, seconds=tl.seconds, bins=1000)

    def fade_changed(self, *_):
        if self.loading or self.busy:
            return
        v = self.fade.get_active_id()
        if v is None:
            return
        if self.index < 1:
            self.say(T('Bitte einen Übergang wählen.'))
            return
        self.send('production.fade', value=float(v))

    def do_nudge(self, d):
        self.send('production.nudge', seconds=d * self.step_value())

    def navigate(self, d):
        if not self.commit(refresh=False) or not self.clips:
            return
        i = max(0, min(len(self.clips) - 1, self.index + d))
        row = self.list.get_row_at_index(i)
        self.list.unselect_all()
        self.list.select_row(row)
        row.grab_focus()
        self.index = i
        self.show_transition()
        c = self.clips[i]
        self.say(c.get('describe') or '')

    def zoom(self, scale):
        self.timeline.seconds = max(5, min(120, self.timeline.seconds * scale))
        self.show_transition()
        self.say(T('Zeitfenster ') + f'{self.timeline.seconds:.0f}' + T(' Sekunden.'))

    def seek(self, s):
        dur = max((c['end'] for c in self.clips), default=0)
        self.cursor = max(0, min(max(0, dur - 0.01), self.cursor + s))
        self.audition = self.cursor
        self.timeline.cursor = self.cursor
        self.timeline.queue_draw()
        self.show_position()
        self.say(T('Vorhörposition ') + clock(self.cursor))

    def seek_to(self, at):
        dur = max((c['end'] for c in self.clips), default=0)
        self.cursor = max(0, min(dur - 0.01, at))
        self.audition = self.cursor
        self.show_position()

    def show_position(self):
        text(self.position, 'Position ' + clock(self.cursor) + T('  ·  Vorschau nur am Vorhörgerät'))

    def preview_position(self, st):
        if not self.preview or not st or st.get('path') != self.preview or self.busy:
            return
        self.cursor = self.preview_from + (st.get('pos') or 0)
        self.timeline.cursor = self.cursor
        self.timeline.queue_draw()
        self.show_position()

    def do_preview(self, original):
        if self.busy or not self.commit(refresh=False):
            return
        c = self.clips[self.index] if 0 <= self.index < len(self.clips) else None
        self.app.send(type='production.preview', original=original, clip=c['id'] if c else None, **{'from': self.audition})

    def pause(self):
        if not self.preview:
            return
        self.paused = not self.paused
        self.app.send(type='production.pause', paused=self.paused)
        self.say(T('Vorhören pausiert.') if self.paused else T('Vorhören fortgesetzt.'))

    def stop(self):
        if self.preview:
            self.app.send(type='production.stop')
        self.preview = None
        self.paused = False

    def remove(self):
        ids = [c['id'] for c in self.selected()]
        if ids:
            self.send('production.remove', ids=ids)

    def add_files(self):
        if not self.commit(refresh=False):
            return
        f = kit.choose(self, T('Songs, Sprache oder Jingles hinzufügen'), multiple=True, filters=[('Audio', ['*.wav', '*.mp3', '*.flac', '*.m4a', '*.aac', '*.ogg', '*.wma', '*.aif', '*.aiff', '*.opus'])])
        if f:
            self.app.send(type='production.add', index=self.index, paths=f)

    def save_project(self):
        if not self.commit(refresh=False):
            return
        f = kit.choose(self, T('Projekt speichern'), save=True, filters=[('Radiofrog-Projekt', ['*.radiofrog-show'])], name='Sendung.radiofrog-show')
        if f:
            self.app.send(type='production.save', index=self.index, path=f[0] if f[0].endswith('.radiofrog-show') else f[0] + '.radiofrog-show')

    def open_project(self):
        if not self.commit(refresh=False):
            return
        if self.dirty and not kit.ask(self, T('Ungespeicherte Änderungen verwerfen?'), T('Projekt öffnen')):
            return
        f = kit.choose(self, T('Projekt öffnen'), filters=[('Radiofrog-Projekt', ['*.radiofrog-show'])])
        if f:
            self.stop()
            self.app.send(type='production.open', path=f[0])

    def apply_playlist(self):
        if not self.commit(refresh=False):
            return
        if kit.ask(self, T('Titeldaten und Cue-Punkte in die zugeordneten Playlist-Einträge übernehmen? Laufende Titel sind geschützt. Die Mehrspur-Timeline gilt für den Frogmix.'), T('Playlist aktualisieren')):
            self.app.send(type='production.apply')

    def export(self):
        if self.busy or not self.commit(refresh=False):
            return
        f = kit.choose(self, T('Fertige Sendung exportieren'), save=True, filters=[('WAV Stereo 48 kHz, 16 Bit', ['*.wav'])], name='Sendung.wav')
        if f:
            self.stop()
            self.app.send(type='production.export', path=f[0] if f[0].lower().endswith('.wav') else f[0] + '.wav', insert=self.insert.get_active())

    def keys(self, _, e):
        ctrl = bool(e.state & Gdk.ModifierType.CONTROL_MASK)
        alt = bool(e.state & Gdk.ModifierType.MOD1_MASK)
        in_text = isinstance(self.get_focus(), Gtk.Entry)
        k = e.keyval
        if self.busy:
            if ctrl and k == Gdk.KEY_period:
                self.app.send(type='production.cancel')
                return True
            return False
        act = None
        if alt and k == Gdk.KEY_Left:
            act = lambda: self.navigate(-1)
        elif alt and k == Gdk.KEY_Right:
            act = lambda: self.navigate(1)
        elif ctrl:
            act = {Gdk.KEY_space: lambda: self.do_preview(False), Gdk.KEY_period: self.stop, Gdk.KEY_e: self.export, Gdk.KEY_s: self.save_project,
                   Gdk.KEY_o: self.open_project, Gdk.KEY_Return: self.commit}.get(k)
            if act is None and not in_text:
                act = {Gdk.KEY_Left: lambda: self.do_nudge(-1), Gdk.KEY_Right: lambda: self.do_nudge(1), Gdk.KEY_z: lambda: self.send('production.history', redo=False),
                       Gdk.KEY_y: lambda: self.send('production.history', redo=True), Gdk.KEY_a: self.list.select_all}.get(k)
        if act:
            act()
            return True
        return False

    def try_close(self):
        if self.busy:
            self.close_when_done = True
            self.app.send(type='production.cancel')
            self.say(T('Vorgang wird abgebrochen …'))
            return
        if self.changed and not kit.ask(self, T('Ungültige Detailänderungen verwerfen?'), T('Vorproduktion schließen')):
            return
        if self.dirty and not kit.ask(self, T('Ungespeicherte Projektänderungen verwerfen?'), T('Vorproduktion schließen')):
            return
        self.destroy_now()

    def destroy_now(self):
        global current
        self.stop()
        self.app.send(type='production.close')
        if current is self:
            current = None
        self.destroy()
