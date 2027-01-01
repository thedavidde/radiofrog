"""Sendungs-Studio (wie src/Ui/StudioDialog.cs): Titel, Jingles und Moderationen anordnen, Übergänge wählen, Moderation
aufnehmen und die Sendung als MP3 erzeugen. Die Logik liegt in der Engine (StudioSession); dieses Fenster schickt nur
„studio“-Befehle und zeigt den Stand. Alles per Tastatur und Orca bedienbar."""
from gi.repository import Gtk, Gdk, GLib
import kit
from kit import T, F, acc, lbl
from dialogs import Dlg, entry, combo

import base64
import math
import cairo

TITLE_H, LANE_H, RULER_H = 22, 96, 28


def hms(t):
    t = max(0.0, t)
    m, sec = divmod(t, 60)
    h, m = divmod(int(m), 60)
    return ('%d:%02d:%06.3f' % (h, m, sec)) if h else ('%d:%06.3f' % (m, sec))


class StudioLanes(Gtk.DrawingArea):
    """Zeitleiste: ein Streifen je Baustein, Wellenform mit Cue In, F (Blende) und Cue Out,
    Zeitachse unten. Ziehen verschiebt (mit Einrasten an den Nachbarn), die Ränder kürzen, die Blenden-Griffe blenden.
    Die Zeichnung ist nur Ansicht; alle Schritte gibt es auch über Liste, Felder und Tasten."""

    def __init__(self, owner):
        super().__init__()
        self.o = owner
        self.items = []
        self.waves = Studio.wave_cache
        self.sel = 0
        self.pps = 12.0
        self.cursor = 0.0
        self.play = None
        self.drag = None
        self.snap_at = None
        self.fitted = False
        self.set_can_focus(True)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.SCROLL_MASK | Gdk.EventMask.KEY_PRESS_MASK)
        self.connect('draw', self.draw)
        self.connect('button-press-event', self.press)
        self.connect('button-release-event', self.release)
        self.connect('motion-notify-event', self.motion)
        self.connect('scroll-event', self.scroll)
        acc(self, T('Zeitleiste'), T('Grafische Zeitleiste. Ziehen verschiebt einen Baustein, die Ränder kürzen ihn. Mit der Tastatur: Liste und Felder darunter.'))

    # --- Geometrie -------------------------------------------------------
    def total(self):
        return max([it['end'] for it in self.items] + [10.0])

    def update_size(self):
        w = int(self.total() * self.pps + 120)
        h = TITLE_H + max(1, len(self.items)) * LANE_H + RULER_H
        self.set_size_request(w, h)
        self.queue_draw()

    def geo(self, i):
        it = self.items[i]
        if self.drag and self.drag['idx'] == i:
            it = dict(it, **self.drag['cur'])
        x0 = it['start'] * self.pps
        return it, x0, it['end'] * self.pps, TITLE_H + i * LANE_H

    def fit(self, width):
        self.pps = max(2.0, (width - 100) / self.total())
        self.update_size()

    def zoom(self, f):
        self.pps = max(1.0, min(400.0, self.pps * f))
        self.update_size()

    # --- Zeichnen --------------------------------------------------------
    def draw(self, _, c):
        W, H = self.get_allocated_width(), self.get_allocated_height()
        c.set_source_rgb(0.105, 0.141, 0.188)
        c.paint()
        c.set_source_rgb(0, 0, 0)
        c.rectangle(0, 0, W, TITLE_H)
        c.fill()
        c.select_font_face('Sans', cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_NORMAL)
        n = len(self.items)
        for i in range(n):
            it, x0, x1, y = self.geo(i)
            c.set_line_width(1)
            c.set_source_rgb(0, 0, 0)
            c.move_to(0, y + LANE_H - .5)
            c.line_to(W, y + LANE_H - .5)
            c.stroke()
            # Titel oben
            c.set_font_size(12)
            c.set_source_rgb(1, 1, 1)
            c.save()
            c.rectangle(x0, 0, max(0, x1 - x0), TITLE_H)
            c.clip()
            c.move_to(x0 + 4, 15)
            c.show_text(it['title'])
            c.restore()
            self.draw_clip(c, i, it, x0, x1, y)
        # Zeitachse
        ry = TITLE_H + max(1, n) * LANE_H
        c.set_source_rgb(0, 0, 0)
        c.rectangle(0, ry, W, RULER_H)
        c.fill()
        step = next((s for s in (1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800) if s * self.pps >= 70), 3600)
        c.set_font_size(11)
        t = 0
        while t * self.pps < W:
            x = t * self.pps
            c.set_source_rgb(.8, .85, .9)
            c.move_to(x + .5, ry)
            c.line_to(x + .5, ry + 6)
            c.stroke()
            c.move_to(x + 3, ry + 19)
            c.show_text('%d:%02d' % divmod(int(t), 60))
            t += step
        if self.snap_at is not None:
            c.set_source_rgba(1, .9, .2, .9)
            c.set_line_width(1.5)
            c.move_to(self.snap_at * self.pps, TITLE_H)
            c.line_to(self.snap_at * self.pps, ry)
            c.stroke()
        x = self.cursor * self.pps
        c.set_source_rgba(.4, .8, 1, .9)
        c.set_line_width(1)
        c.move_to(x + .5, TITLE_H)
        c.line_to(x + .5, ry)
        c.stroke()
        if self.play is not None:
            c.set_source_rgb(1, .3, .3)
            c.set_line_width(2)
            c.move_to(self.play * self.pps, 0)
            c.line_to(self.play * self.pps, ry)
            c.stroke()
        return False

    def draw_clip(self, c, i, it, x0, x1, y):
        w = max(2.0, x1 - x0)
        h = LANE_H
        sel = i == self.sel
        c.set_source_rgb(.12, .17, .23)
        c.rectangle(x0, y + 1, w, h - 2)
        c.fill()
        peaks = self.waves.get(it['path'])
        dur = it['duration'] or 1
        mid, half = y + h / 2, h / 2 - 8
        c.set_source_rgb(.18, .70, .43)
        if peaks:
            n = len(peaks)
            step = max(1, int(w // 600))
            px = 0
            c.move_to(x0, mid)
            top = []
            while px <= w:
                t = it['cueIn'] + px / self.pps
                k = min(n - 1, max(0, int(t / dur * n)))
                v = peaks[k] / 255.0
                top.append((x0 + px, v))
                px += max(1, step)
            for (x, v) in top:
                c.line_to(x, mid - v * half)
            for (x, v) in reversed(top):
                c.line_to(x, mid + v * half)
            c.close_path()
            c.fill()
        else:
            c.set_source_rgba(.18, .70, .43, .35)
            c.rectangle(x0, mid - 1, w, 2)
            c.fill()
        # Überlappung/Blenden als dunkle Dreiecke
        c.set_source_rgba(0, 0, 0, .45)
        fi, fo = it['fadeIn'] * self.pps, it['fadeOut'] * self.pps
        if fi > 1:
            c.move_to(x0, y + 1)
            c.line_to(x0 + fi, y + 1)
            c.line_to(x0, y + h - 1)
            c.close_path()
            c.fill()
        if fo > 1:
            c.move_to(x0 + w, y + 1)
            c.line_to(x0 + w - fo, y + 1)
            c.line_to(x0 + w, y + h - 1)
            c.close_path()
            c.fill()
        # Rahmen
        c.set_line_width(2 if sel else 1)
        if sel:
            c.set_source_rgb(1, .85, .2)
        else:
            c.set_source_rgb(.9, .93, .96)
        c.rectangle(x0 + .5, y + 1.5, w - 1, h - 3)
        c.stroke()
        c.set_font_size(12)
        c.select_font_face('Sans', cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
        c.set_source_rgb(.15, 1, .3)
        if w > 90:
            c.move_to(x0 + 4, y + 15)
            c.show_text('Cue In')
            c.move_to(x0 + 4, y + h - 6)
            c.show_text(hms(it['cueIn']))
        c.set_source_rgb(1, .15, .15)
        if w > 90:
            tw = c.text_extents(hms(it['cueOut'])).x_advance
            c.move_to(x0 + w - tw - 4, y + h - 6)
            c.show_text(hms(it['cueOut']))
            c.move_to(x0 + w - 56, y + 15)
            c.show_text('Cue Out')
            c.set_source_rgb(.55, .75, 1)
            c.move_to(x0 + w - 70, y + 15)
            c.show_text('F')
        c.select_font_face('Sans', cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_NORMAL)
        # Blenden-Griffe
        c.set_source_rgb(.55, .75, 1)
        for gx in (x0 + fi, x0 + w - fo):
            c.rectangle(gx - 4, y + 3, 8, 8)
            c.fill()
        c.set_source_rgb(1, .15, .15)
        c.rectangle(x0 + w - 2, y + 1, 2, h - 2)
        c.fill()

    # --- Maus ------------------------------------------------------------
    def hit(self, x, y):
        n = len(self.items)
        i = int((y - TITLE_H) // LANE_H)
        if i < 0 or i >= n:
            return None, None
        it, x0, x1, ly = self.geo(i)
        if x < x0 - 4 or x > x1 + 4:
            return i, 'empty'
        fi, fo = it['fadeIn'] * self.pps, it['fadeOut'] * self.pps
        if abs(x - (x0 + fi)) <= 7 and abs(y - (ly + 7)) <= 7:
            return i, 'fadein'
        if abs(x - (x1 - fo)) <= 7 and abs(y - (ly + 7)) <= 7:
            return i, 'fadeout'
        if x - x0 <= 7:
            return i, 'trimin'
        if x1 - x <= 7:
            return i, 'trimout'
        return i, 'move'

    def press(self, _, e):
        self.grab_focus()
        i, zone = self.hit(e.x, e.y)
        t = e.x / self.pps
        if i is None or zone == 'empty':
            self.cursor = max(0.0, t)
            if i is not None:
                self.o.select(i)
            self.o.cursor_changed()
            self.queue_draw()
            return True
        self.o.select(i)
        it = self.items[i]
        self.drag = {'idx': i, 'zone': zone, 'x': e.x, 'orig': dict(it), 'cur': {}}
        return True

    def snap(self, idx, start, length):
        """Start so wählen, dass Anfang oder Ende des Bausteins an Nachbarn einrastet (±10 Pixel)."""
        tol = 10 / self.pps
        cands = [0.0]
        for j, it in enumerate(self.items):
            if j != idx:
                cands += [it['start'], it['end']]
        best, hit = start, None
        bd = tol
        for cnd in cands:
            for off in (0.0, length):
                d = abs(start + off - cnd)
                if d < bd:
                    bd, best, hit = d, cnd - off, cnd
        return max(0.0, best), hit

    def motion(self, _, e):
        d = self.drag
        if not d:
            i, zone = self.hit(e.x, e.y)
            cur = {'trimin': 'w-resize', 'trimout': 'e-resize', 'move': 'grab', 'fadein': 'col-resize', 'fadeout': 'col-resize'}.get(zone)
            win = self.get_window()
            if win:
                win.set_cursor(Gdk.Cursor.new_from_name(self.get_display(), cur) if cur else None)
            return False
        o = d['orig']
        dt = (e.x - d['x']) / self.pps
        z = d['zone']
        if z == 'move':
            length = o['end'] - o['start']
            st, self.snap_at = self.snap(d['idx'], o['start'] + dt, length)
            d['cur'] = {'start': st, 'end': st + length}
        elif z == 'trimin':
            ci = min(max(0.0, o['cueIn'] + dt), o['cueOut'] - 0.2)
            delta = ci - o['cueIn']
            d['cur'] = {'cueIn': ci, 'start': o['start'] + delta}
        elif z == 'trimout':
            co = max(o['cueIn'] + 0.2, min(o['duration'], o['cueOut'] + dt))
            d['cur'] = {'cueOut': co, 'end': o['start'] + (co - o['cueIn'])}
        elif z == 'fadein':
            d['cur'] = {'fadeIn': max(0.0, min(o['end'] - o['start'], o['fadeIn'] + dt))}
        elif z == 'fadeout':
            d['cur'] = {'fadeOut': max(0.0, min(o['end'] - o['start'], o['fadeOut'] - dt))}
        self.queue_draw()
        return True

    def release(self, _, e):
        d = self.drag
        self.drag = None
        self.snap_at = None
        if not d or not d['cur']:
            return True
        it, c, z = self.items[d['idx']], d['cur'], d['zone']
        if z == 'move':
            self.o.op('setStart', id=it['id'], start=round(c['start'], 3))
        elif z == 'trimin':
            self.o.op('trim', id=it['id'], cueIn=round(c['cueIn'], 3), cueOut=it['cueOut'], keep=True)
        elif z == 'trimout':
            self.o.op('trim', id=it['id'], cueIn=it['cueIn'], cueOut=round(c['cueOut'], 3))
        elif z == 'fadein':
            self.o.op('fade', id=it['id'], **{'in': round(c['fadeIn'], 2)})
        elif z == 'fadeout':
            self.o.op('fade', id=it['id'], out=round(c['fadeOut'], 2))
        return True

    def scroll(self, _, e):
        if e.state & Gdk.ModifierType.CONTROL_MASK:
            self.zoom(1.25 if e.direction == Gdk.ScrollDirection.UP else 0.8)
            return True
        return False


TRANSITIONS = [('-1', 'Wie voreingestellt'), ('0', 'Hart (ohne Überblendung)'), ('1', 'Kurz (1 Sekunde)'), ('3', 'Normal (3 Sekunden)'), ('6', 'Weich (6 Sekunden)'), ('10', 'Lang (10 Sekunden)')]
KINDS = [('music', 'Musik'), ('voice', 'Moderation'), ('jingle', 'Jingle'), ('ad', 'Werbung'), ('other', 'Sonstiges')]


def num(v):
    return ('%.1f' % v).rstrip('0').rstrip('.') if v % 1 else str(int(v))


class Studio(Dlg):
    current = None
    wave_cache = {}

    @staticmethod
    def on_wave(m):
        """Wellenformen kommen oft schon an, bevor das Fenster offen ist – deshalb global merken."""
        try:
            Studio.wave_cache[m['path']] = base64.b64decode(m['peaks'])
        except Exception:
            return
        if Studio.current:
            Studio.current.lanes.queue_draw()

    @staticmethod
    def show(app, ids=None):
        if Studio.current:
            Studio.current.present()
        else:
            d = Studio(app)
            d.show_all()
            d.lanes.grab_focus()
        if ids:
            Studio.current.op('addPlaylist', ids=list(ids))

    def __init__(self, app):
        super().__init__(app, T('Sendungs-Studio'), 1180)
        Studio.current = self
        self.set_modal(False)
        self.set_default_size(1180, 860)
        self.refreshing = False
        self.items = []
        self.recording = False
        self.playing = None
        self.play_timer = None
        self.hint(T('So geht es: Titel, Jingles und Moderationen hinzufügen. Dann auf der Zeitleiste ziehen: Ein Baustein lässt sich verschieben (er rastet an den Nachbarn ein), an den Rändern kürzen und mit den Griffen oben ein- und ausblenden. Wo sich zwei Bausteine überlappen, blenden sie automatisch ineinander. Mit Vorhören prüfst du den Übergang, und am Ende erzeugst du die Sendung als MP3.'))

        self.name = entry('Meine Sendung')
        acc(self.name, T('Name der Sendung'))
        self.name.connect('focus-out-event', lambda *_: (self.op('title', title=self.name.get_text()), False)[-1])
        self.field(T('Name der Sendung'), self.name)

        add = Gtk.Box(spacing=8)
        add.pack_start(kit.btn(T('Titel hinzufügen …'), T('Titel hinzufügen …'), T('Musik oder andere Audiodateien wählen. Sie kommen hinter den ausgewählten Baustein.'), lambda: self.add_files(None)), False, False, 0)
        add.pack_start(kit.btn(T('Jingle hinzufügen …'), T('Jingle hinzufügen …'), T('Jingle oder Sound-Effekt wählen'), lambda: self.add_files('jingle')), False, False, 0)
        add.pack_start(kit.btn(T('Moderation hinzufügen …'), T('Moderation hinzufügen …'), T('Fertig aufgenommene Moderation als Datei wählen'), lambda: self.add_files('voice')), False, False, 0)
        add.pack_start(kit.btn(T('Aus der Playlist'), T('Aus der Playlist'), T('Alle noch nicht gespielten Titel der Playlist übernehmen'), lambda: self.op('addPlaylist')), False, False, 0)
        self.rec = kit.btn(T('● Moderation aufnehmen'), T('Moderation aufnehmen'), T('Startet und beendet die Aufnahme über das Mikrofon. Strg+R. Die Aufnahme wird als Moderation eingefügt.'), lambda: self.op('record'))
        add.pack_start(self.rec, False, False, 0)
        add.pack_end(kit.btn(T('Automatisch anordnen'), T('Automatisch anordnen'), T('Setzt alle Bausteine hintereinander mit dem voreingestellten Übergang'), lambda: self.op('autoArrange')), False, False, 0)
        self.body.pack_start(add, False, False, 4)

        # Zeitleiste
        self.lanes = StudioLanes(self)
        self.lscroll = Gtk.ScrolledWindow()
        self.lscroll.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.AUTOMATIC)
        self.lscroll.set_min_content_height(250)
        self.lscroll.add(self.lanes)
        self.body.pack_start(self.lscroll, True, True, 2)
        self.lanes.connect('key-press-event', self.lane_key)

        # Transportleiste
        tr = Gtk.Box(spacing=6)
        tr.pack_start(kit.btn('▶ ' + T('Ab Cursor'), T('Ab Cursor vorhören'), T('Hört 30 Sekunden ab dem Cursor (Klick in die Zeitleiste) über das Vorhörgerät. Leertaste'), lambda: self.preview_from(self.lanes.cursor)), False, False, 0)
        tr.pack_start(kit.btn('⏮ ' + T('Von Anfang'), T('Von Anfang vorhören'), T('Hört die Sendung ab Sekunde 0, höchstens 30 Sekunden'), lambda: self.preview_from(0)), False, False, 0)
        tr.pack_start(kit.btn('■ ' + T('Stopp'), T('Vorhören stoppen'), T('Strg+Punkt'), lambda: self.op('previewStop')), False, False, 0)
        self.pos = lbl('0:00.000', 'rf-head')
        acc(self.pos, T('Cursor'))
        self.tot = lbl('/ 0:00', 'rf-dim')
        acc(self.tot, T('Gesamtlänge'))
        tr.pack_start(self.pos, False, False, 10)
        tr.pack_start(self.tot, False, False, 0)
        self.undo = kit.btn('↶', T('Rückgängig'), 'Strg+Z', lambda: self.op('undo'))
        self.redo = kit.btn('↷', T('Wiederholen'), 'Strg+Y', lambda: self.op('redo'))
        tr.pack_end(self.redo, False, False, 0)
        tr.pack_end(self.undo, False, False, 0)
        tr.pack_end(kit.btn('⤢', T('Ganze Sendung zeigen'), T('Zoom: alles sichtbar'), lambda: self.lanes.fit(self.lscroll.get_allocated_width())), False, False, 6)
        tr.pack_end(kit.btn('−', T('Verkleinern'), T('Zeitleiste verkleinern. Strg+Mausrad'), lambda: self.lanes.zoom(0.8)), False, False, 0)
        tr.pack_end(kit.btn('+', T('Vergrößern'), T('Zeitleiste vergrößern. Strg+Mausrad'), lambda: self.lanes.zoom(1.25)), False, False, 0)
        self.body.pack_start(tr, False, False, 4)

        self.summary = lbl('', 'rf-dim')
        self.body.pack_start(self.summary, False, False, 2)

        # Liste (Tastatur/Screenreader) und Felder
        cols = Gtk.Box(spacing=16)
        left = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        left.pack_start(lbl(T('Deine Sendung'), 'rf-head', xalign=0), False, False, 0)
        self.list = Gtk.ListBox()
        self.list.set_selection_mode(Gtk.SelectionMode.SINGLE)
        acc(self.list, T('Sendungsfolge'), T('Pfeiltasten wählen einen Baustein. Alt+Pfeil hoch oder runter ordnet um, Entf entfernt, Leertaste hört den Übergang vor.'))
        self.list.connect('row-selected', self.selected)
        self.list.connect('key-press-event', self.list_key)
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_min_content_height(130)
        sc.add(self.list)
        left.pack_start(sc, True, True, 0)
        row = Gtk.Box(spacing=6)
        for label, tip, fn in ((T('Nach oben'), T('Baustein früher spielen. Alt+Pfeil hoch'), lambda: self.op('move', by=-1)),
                               (T('Nach unten'), T('Baustein später spielen. Alt+Pfeil runter'), lambda: self.op('move', by=1)),
                               (T('Entfernen'), T('Baustein aus der Sendung nehmen. Entf'), lambda: self.op('remove')),
                               (T('Übergang vorhören'), T('Hört den Übergang zu diesem Baustein über das Vorhörgerät. Leertaste'), lambda: self.op('preview'))):
            row.pack_start(kit.btn(label, label, tip, fn), False, False, 0)
        left.pack_start(row, False, False, 0)
        cols.pack_start(left, True, True, 0)

        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        right.set_size_request(430, -1)
        right.pack_start(lbl(T('Gewählter Baustein'), 'rf-head', xalign=0), False, False, 0)
        self.kind = combo([(k, T(n)) for k, n in KINDS], 'music')
        self.kind.connect('changed', lambda c: self.refreshing or self.op('kind', kind=c.get_active_id()))
        self.field(T('Art'), self.kind, into=right)
        self.f_start = self.numfield(T('Start (Sekunden)'), right, lambda v: self.op('setStart', start=v), T('Wann der Baustein in der Sendung beginnt. Pfeil hoch/runter ändert in 0,1 s'))
        self.f_in = self.numfield(T('Cue In (Sekunden)'), right, lambda v: self.op('trim', cueIn=v, cueOut=self.cur_cue_out(), keep=True), T('Ab dieser Stelle der Datei wird gespielt'))
        self.f_out = self.numfield(T('Cue Out (Sekunden)'), right, lambda v: self.op('trim', cueIn=self.cur_cue_in(), cueOut=v), T('Bis zu dieser Stelle der Datei wird gespielt'))
        self.f_fi = self.numfield(T('Einblenden (Sekunden)'), right, lambda v: self.op('fade', **{'in': v}), T('Dauer der Einblendung. Automatisch aus der Überlappung, wenn nicht gesetzt'))
        self.f_fo = self.numfield(T('Ausblenden (Sekunden)'), right, lambda v: self.op('fade', out=v), T('Dauer der Ausblendung'))
        self.f_ov = self.numfield(T('Überlappung mit dem Baustein davor (Sekunden)'), right, lambda v: self.op('overlap', seconds=v), T('Setzt den Start so, dass sich beide überlappen. 0 = direkt danach, negativ = Pause'))
        self.trans = combo([(k, T(n)) for k, n in TRANSITIONS], '-1')
        self.trans.connect('changed', lambda c: self.refreshing or self.op('transition', seconds=float(c.get_active_id())))
        self.field(T('Übergang zum nächsten Baustein'), self.trans, into=right)
        self.over = self.check(T('Über das Intro der Musik davor sprechen'), False, None, into=right)
        acc(self.over, None, T('Nur bei einer Moderation hinter einem Musiktitel: Die Stimme spricht über den Anfang der Musik, die Musik wird währenddessen leiser.'))
        self.over.connect('toggled', lambda c: self.refreshing or self.op('overMusic', on=c.get_active()))
        self.deft = combo([(k, T(n)) for k, n in TRANSITIONS[1:]], '3')
        self.deft.connect('changed', lambda c: self.refreshing or self.op('defaultTransition', seconds=float(c.get_active_id())))
        self.field(T('Voreingestellter Übergang'), self.deft, into=right)
        self.norm = self.check(T('Alle Titel auf gleiche Lautstärke bringen'), True, None, into=right)
        acc(self.norm, None, T('Gleicht Titel mit unterschiedlicher Lautheit an, so wie auf Sendung.'))
        self.norm.connect('toggled', lambda c: self.refreshing or self.op('normalize', on=c.get_active()))
        self.bitrate = combo([('128', '128 kbit/s'), ('192', T('192 kbit/s (Standard)')), ('256', '256 kbit/s'), ('320', '320 kbit/s')], '192')
        self.field(T('MP3-Qualität'), self.bitrate, into=right)
        cols.pack_start(right, False, False, 0)
        self.body.pack_start(cols, False, False, 6)

        self.progress = Gtk.ProgressBar()
        acc(self.progress, T('Fortschritt'))
        self.body.pack_start(self.progress, False, False, 4)
        self.status = lbl(T('Bereit.'), 'rf-head')
        self.status.set_line_wrap(True)
        acc(self.status, T('Status'))
        self.body.pack_start(self.status, False, False, 4)

        self.foot(T('Schließen'), lambda: self.response(Gtk.ResponseType.CLOSE), cancel=True)
        self.export_b = self.foot(T('Sendung als MP3 erzeugen …'), self.export, primary=True)
        self.foot(T('Musikfolge …'), self.tracklist, left=True)
        self.foot(T('Speichern …'), self.save, left=True)
        self.foot(T('Öffnen …'), self.load, left=True)
        self.foot(T('Neu'), lambda: self.op('new'), left=True)
        self.connect('response', lambda *_: self.destroy())
        self.connect('destroy', self.closed)
        self.connect('key-press-event', self.keys)
        GLib.idle_add(lambda: (self.op('state'), False)[-1])

    def numfield(self, label, into, send, hint=None):
        sp = Gtk.SpinButton.new_with_range(-60, 21600, 0.1)
        sp.set_digits(2)
        acc(sp, label, hint)
        sp.connect('activate', lambda w: self.refreshing or send(w.get_value()))
        sp.connect('focus-out-event', lambda w, e: (self.refreshing or self.apply_if_changed(w, send), False)[-1])
        self.field(label, sp, None, into=into)
        acc(sp, label, hint)
        sp._last = None
        return sp

    def apply_if_changed(self, w, send):
        if w._last is not None and abs(w.get_value() - w._last) > 0.0005:
            send(w.get_value())

    def set_num(self, sp, v):
        sp.set_value(v)
        sp._last = v

    def cur(self):
        i = self.lanes.sel
        return self.items[i] if 0 <= i < len(self.items) else None

    def cur_cue_in(self):
        c = self.cur()
        return c['cueIn'] if c else 0

    def cur_cue_out(self):
        c = self.cur()
        return c['cueOut'] if c else 1

    def show_all(self):
        self.body.show_all()
        super(Dlg, self).show_all()
        self.progress.hide()

    def op(self, op, **kw):
        if 'id' not in kw and op in ('setStart', 'nudge', 'overlap', 'trim', 'fade', 'kind', 'transition', 'overMusic', 'remove', 'move', 'gain'):
            c = self.cur()
            if c:
                kw['id'] = c['id']
        self.app.send(type='studio', op=op, **kw)

    def select(self, i):
        if i != self.lanes.sel:
            self.lanes.sel = i
            self.op('select', index=i)
        self.lanes.queue_draw()

    def cursor_changed(self):
        kit.text(self.pos, hms(self.lanes.cursor))

    def preview_from(self, t):
        self.op('preview', **{'from': t, 'length': 30})
        self.start_playhead(t)

    def start_playhead(self, t):
        import time
        self.playing = (time.time(), t)
        if not self.play_timer:
            self.play_timer = GLib.timeout_add(80, self.tick_play)

    def tick_play(self):
        import time
        if not self.playing:
            self.play_timer = None
            self.lanes.play = None
            self.lanes.queue_draw()
            return False
        t0, from_ = self.playing
        self.lanes.play = from_ + (time.time() - t0) - 0.6
        if self.lanes.play < from_:
            self.lanes.play = from_
        if self.lanes.play > from_ + 30 or self.lanes.play > self.lanes.total():
            self.playing = None
        self.lanes.queue_draw()
        return True

    def add_files(self, kind):
        files = kit.choose(self, T('Dateien für die Sendung wählen'), multiple=True, filters=kit.AUDIO_FILTER)
        if files:
            self.op('add', paths=kit.expand_files(files), kind=kind)

    def export(self):
        f = kit.choose(self, T('Sendung als MP3 speichern'), save=True, filters=[('MP3', ['*.mp3'])], name='Meine Sendung.mp3')
        if f:
            self.op('export', path=f[0], kbps=int(self.bitrate.get_active_id() or 192))

    def tracklist(self):
        f = kit.choose(self, T('Musikfolge speichern'), save=True, filters=[(T('Textdatei'), ['*.txt'])], name='Musikfolge.txt')
        if f:
            self.op('tracklist', path=f[0])

    def save(self):
        f = kit.choose(self, T('Sendung speichern'), save=True, filters=[('Radiofrog-Sendung', ['*.rfstudio'])], name='Meine Sendung.rfstudio')
        if f:
            self.op('save', path=f[0] if f[0].endswith('.rfstudio') else f[0] + '.rfstudio')

    def load(self):
        f = kit.choose(self, T('Sendung öffnen'), filters=[('Radiofrog-Sendung', ['*.rfstudio', '*.json'])])
        if f:
            self.op('load', path=f[0])

    def keys(self, _, e):
        ctrl = e.state & Gdk.ModifierType.CONTROL_MASK
        k = Gdk.keyval_name(e.keyval)
        focus = self.get_focus()
        typing = isinstance(focus, (Gtk.Entry, Gtk.SpinButton))
        if ctrl and k in ('r', 'R'):
            self.op('record')
        elif ctrl and k in ('z', 'Z') and not typing:
            self.op('undo')
        elif ctrl and k in ('y', 'Y') and not typing:
            self.op('redo')
        elif ctrl and k == 'period':
            self.op('previewStop')
        elif k == 'space' and not typing and not isinstance(focus, Gtk.Button):
            self.preview_from(self.lanes.cursor)
        else:
            return False
        return True

    def lane_key(self, _, e):
        k = Gdk.keyval_name(e.keyval)
        step = 1.0 if e.state & Gdk.ModifierType.SHIFT_MASK else 0.1
        if k == 'Left':
            self.op('nudge', by=-step)
        elif k == 'Right':
            self.op('nudge', by=step)
        elif k == 'Up':
            self.select(max(0, self.lanes.sel - 1))
        elif k == 'Down':
            self.select(min(len(self.items) - 1, self.lanes.sel + 1))
        elif k == 'Delete':
            self.op('remove')
        else:
            return False
        return True

    def list_key(self, _, e):
        alt = e.state & Gdk.ModifierType.MOD1_MASK
        k = Gdk.keyval_name(e.keyval)
        if alt and k == 'Up':
            self.op('move', by=-1)
        elif alt and k == 'Down':
            self.op('move', by=1)
        elif k == 'Delete':
            self.op('remove')
        elif k == 'space':
            self.op('preview')
        else:
            return False
        return True

    def selected(self, _, row):
        if self.refreshing or row is None:
            return
        self.select(row.get_index())

    def on_message(self, m):
        kind = m.get('type')
        if kind == 'studio':
            self.render(m)
        elif kind == 'studio.status':
            kit.text(self.status, m.get('text'))
            if m.get('error'):
                self.app.say(m.get('text'), True)
        elif kind == 'studio.progress':
            self.progress.show()
            self.progress.set_fraction((m.get('percent') or 0) / 100)
            kit.text(self.status, m.get('text'))
        elif kind == 'studio.busy':
            if not m.get('busy'):
                self.progress.hide()
            self.export_b.set_sensitive(not m.get('busy'))
        elif kind == 'studio.done':
            self.progress.hide()
            kit.text(self.status, m.get('text'))

    def render(self, m):
        self.refreshing = True
        try:
            items = m.get('items') or []
            first = not self.items and bool(items)
            self.items = items
            sel = max(0, min(len(items) - 1, m.get('selected') or 0)) if items else 0
            self.lanes.items = items
            self.lanes.sel = sel
            self.lanes.update_size()
            if first or not self.lanes.fitted:
                if items:
                    self.lanes.fitted = True
                    GLib.idle_add(lambda: (self.lanes.fit(max(400, self.lscroll.get_allocated_width())), False)[-1])
            if not self.name.has_focus():
                self.name.set_text(m.get('title') or '')
            for c in self.list.get_children():
                self.list.remove(c)
            for i, it in enumerate(items):
                row = Gtk.ListBoxRow()
                tr = it.get('transitionText')
                l = lbl(F('{0}.  {1} · {2} · {3}', i + 1, it['kind'], it['title'], it['lengthText']) + (('   →  ' + tr) if tr else ''))
                l.set_margin_start(8)
                l.set_margin_top(4)
                l.set_margin_bottom(4)
                row.add(l)
                acc(row, it.get('describe'))
                self.list.add(row)
            self.list.show_all()
            cur = None
            if items:
                self.list.select_row(self.list.get_row_at_index(sel))
                cur = items[sel]
            for w in (self.kind, self.f_start, self.f_in, self.f_out, self.f_fi, self.f_fo):
                w.set_sensitive(cur is not None)
            self.trans.set_sensitive(cur is not None and sel + 1 < len(items))
            self.f_ov.set_sensitive(cur is not None and sel > 0)
            if cur:
                self.kind.set_active_id(cur['type'])
                self.trans.set_active_id(num(cur['transition']) if cur['transition'] >= 0 else '-1')
                can = cur['type'] == 'voice' and sel > 0 and items[sel - 1]['type'] == 'music' and not cur.get('manual')
                self.over.set_sensitive(can)
                self.over.set_active(bool(cur.get('overMusic')))
                self.set_num(self.f_start, round(cur['start'], 2))
                self.set_num(self.f_in, round(cur['cueIn'], 2))
                self.set_num(self.f_out, round(cur['cueOut'], 2))
                self.set_num(self.f_fi, round(cur['fadeIn'], 2))
                self.set_num(self.f_fo, round(cur['fadeOut'], 2))
                ov = (items[sel - 1]['end'] - cur['start']) if sel > 0 else 0
                self.set_num(self.f_ov, round(ov, 2))
            else:
                self.over.set_sensitive(False)
            self.deft.set_active_id(num(m.get('defaultTransition', 3)))
            self.norm.set_active(bool(m.get('normalize', True)))
            self.recording = bool(m.get('recording'))
            self.rec.set_label(T('■ Aufnahme beenden') if self.recording else T('● Moderation aufnehmen'))
            self.undo.set_sensitive((m.get('undo') or 0) > 0)
            self.redo.set_sensitive((m.get('redo') or 0) > 0)
            self.export_b.set_sensitive(not m.get('busy') and bool(items))
            kit.text(self.tot, '/ ' + (m.get('totalText') or '0:00'))
            warn = ' '.join(m.get('warnings') or [])
            kit.text(self.summary, T('Noch leer. Füge Titel hinzu oder nimm eine Moderation auf.') if not items else F('{0} Bausteine · Gesamtlänge {1}', len(items), m.get('totalText')) + (' · ' + warn if warn else ''))
            if m.get('message'):
                kit.text(self.status, m['message'])
                self.app.say(m['message'])
        finally:
            self.refreshing = False

    def closed(self, *_):
        self.app.send(type='studio', op='previewStop')
        if self.play_timer:
            GLib.source_remove(self.play_timer)
        if Studio.current is self:
            Studio.current = None
