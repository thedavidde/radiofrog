"""„In O-Töne aufteilen“ (wie src/Ui/SoundBitesDialog.cs): Pausen in einer Datei finden, jeden Abschnitt als eigenen
Playlist-Eintrag anlegen. Die Wellenform ist nur Anzeige; die Liste und die Regler sind der Tastaturweg für Orca."""
import math
from gi.repository import Gtk, Gdk, GLib
import kit
from kit import T, F, acc, lbl, num
from dialogs import Dlg
from cueeditor import fms, rgb, CueWave

COLORS = [(0x3d, 0xdc, 0x84), (0x7c, 0xc4, 0xff), (0xff, 0xd2, 0x3f), (0xff, 0x6b, 0xd6)]


class SoundBites(Dlg):
    current = None

    @staticmethod
    def show(app, it):
        if not it or not it.get('t'):
            return
        d = SoundBites(app, it)
        d.show_all()
        d.th.grab_focus()
        d.run()
        d.destroy()

    def __init__(self, app, it):
        super().__init__(app, T('In O-Töne aufteilen: ') + (it['t'].get('title') or ''), 860)
        SoundBites.current = self
        self.it = it
        self.segs = []
        self.selected = -1
        self.last_count = -1
        self.timer = None
        self.dur = it['t'].get('dur') or 1
        self.hint(T('Radiofrog sucht die Pausen zwischen den O-Tönen. Jeder O-Ton wird ein eigener Playlist-Eintrag; die Datei selbst bleibt unverändert. Mit der Schwelle bestimmst du, was als Pause zählt, mit der Mindestpause, wie lang sie sein muss.'))
        self.wave = Gtk.DrawingArea()
        self.wave.set_size_request(-1, 150)
        self.wave.add_events(Gdk.EventMask.BUTTON_PRESS_MASK)
        kit.quiet(self.wave)
        self.wave.connect('draw', self.draw)
        self.wave.connect('button-press-event', self.pick)
        self.body.pack_start(self.wave, False, False, 6)

        def slider(label, lo, hi, val, step, help_):
            row = Gtk.Box(spacing=8)
            l = Gtk.Label(label=label, xalign=0)
            l.set_size_request(260, -1)
            s = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, lo, hi, step)
            s.set_value(val)
            s.set_digits(1 if step < 1 else 0)
            s.set_value_pos(Gtk.PositionType.RIGHT)
            acc(s, label, help_)
            l.set_mnemonic_widget(s)
            row.pack_start(l, False, False, 0)
            row.pack_start(s, True, True, 0)
            self.body.pack_start(row, False, False, 2)
            s.connect('value-changed', lambda *_: self.changed())
            return s
        self.th = slider(T('Pause, wenn leiser als'), -60, -20, -45, 1, T('In Dezibel. Höher (z. B. −35) erkennt Pausen auch bei Hintergrundgeräusch.'))
        self.gap = slider(T('Mindestpause'), 0.3, 3, 0.8, 0.1, T('In Sekunden. Kürzere Pausen (Atmer, Denkpausen) trennen nicht.'))
        self.th.connect('format-value', lambda _, v: num(v, 0) + ' dB')
        self.gap.connect('format-value', lambda _, v: num(v, 1) + ' s')
        self.status = lbl(T('Suche O-Töne …'), 'rf-head')
        self.status.set_margin_top(8)
        self.body.pack_start(self.status, False, False, 0)
        self.list = Gtk.ListBox()
        self.list.set_selection_mode(Gtk.SelectionMode.SINGLE)
        acc(self.list, T('Gefundene O-Töne'), T('Eingabe oder Leertaste hört den O-Ton vor (nur Vorhörgerät).'))
        self.list.connect('row-activated', lambda *_: self.preview())
        self.list.connect('row-selected', lambda _, r: (setattr(self, 'selected', r.get_index() if r else -1), self.wave.queue_draw()))
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_min_content_height(120)
        sc.set_max_content_height(220)
        sc.set_propagate_natural_height(True)
        sc.add(self.list)
        self.body.pack_start(sc, False, False, 4)
        tools = Gtk.Box(spacing=8)
        tools.pack_start(kit.btn('🎧 ' + T('Vorhören'), T('Ausgewählten O-Ton vorhören'), T('Nur am Vorhörgerät (Eingabe)'), self.preview), False, False, 0)
        tools.pack_start(kit.btn('■ ' + T('Stopp'), T('Vorhören stoppen'), T('Vorhören stoppen'), lambda: app.send(type='preview.stop')), False, False, 0)
        self.body.pack_start(tools, False, False, 4)
        self.stop = self.check(T('Nach jedem O-Ton die Automation anhalten'), True, T('Dann moderierst du zwischen den O-Tönen und startest den nächsten mit Weiter.'))
        self.foot(T('Abbrechen'), lambda: self.response(Gtk.ResponseType.CANCEL))
        self.apply_b = self.foot(T('Aufteilen'), self.apply, primary=True)
        self.apply_b.set_sensitive(False)
        self.connect('destroy', self.closed)
        GLib.idle_add(lambda: (self.detect(), False)[-1])

    def changed(self):
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add(250, lambda: (setattr(self, 'timer', None), self.detect(), False)[-1])

    def detect(self):
        self.app.send(type='otone.detect', id=self.it['id'], threshold=self.th.get_value(), minGap=round(self.gap.get_value(), 2))

    def on_result(self, m):
        if m.get('id') != self.it['id']:
            return
        if m.get('error'):
            kit.text(self.status, T('Analyse nicht möglich: ') + m['error'])
            self.app.say(self.status.get_text(), True)
            return
        self.segs = [tuple(s) for s in (m.get('segments') or [])]
        if m.get('dur'):
            self.dur = m['dur']
        sel = max(0, self.selected)
        for c in self.list.get_children():
            self.list.remove(c)
        for i, (a, b) in enumerate(self.segs):
            row = Gtk.ListBoxRow()
            l = lbl(F('O-Ton {0}: {1} bis {2} · {3} s', i + 1, fms(a), fms(b), num(b - a, 1)))
            l.set_margin_start(8)
            l.set_margin_top(4)
            l.set_margin_bottom(4)
            row.add(l)
            self.list.add(row)
        self.list.show_all()
        if self.segs:
            self.list.select_row(self.list.get_row_at_index(min(sel, len(self.segs) - 1)))
        n = len(self.segs)
        txt = T('Keine O-Töne gefunden – Schwelle erhöhen oder Mindestpause verkürzen.') if n == 0 else T('1 O-Ton gefunden – keine Pause lang genug.') if n == 1 else F('{0} O-Töne gefunden.', n)
        kit.text(self.status, txt)
        self.apply_b.set_sensitive(n > 1)
        self.apply_b.set_label(F('In {0} O-Töne aufteilen', n) if n > 1 else T('Aufteilen'))
        if n != self.last_count:
            self.last_count = n
            self.app.say(txt)
        self.wave.queue_draw()

    def pick(self, _, e):
        t = e.x / max(1, self.wave.get_allocated_width()) * self.dur
        for i, (a, b) in enumerate(self.segs):
            if a <= t <= b:
                self.list.select_row(self.list.get_row_at_index(i))
                self.preview()
                break
        return True

    def preview(self):
        r = self.list.get_selected_row()
        if r is None or r.get_index() >= len(self.segs):
            return
        a, b = self.segs[r.get_index()]
        self.app.send(type='preview.start', id=self.it['id'], seconds=a, end=b)

    def apply(self):
        if len(self.segs) < 2:
            return
        self.app.send(type='otone.apply', id=self.it['id'], stopAfter=self.stop.get_active(), segments=[list(s) for s in self.segs])
        self.response(Gtk.ResponseType.OK)

    def closed(self, *_):
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = None
        self.app.send(type='preview.stop')
        if SoundBites.current is self:
            SoundBites.current = None

    def draw(self, _, cr):
        w, h = self.wave.get_allocated_width(), self.wave.get_allocated_height()
        hc = kit.CONTRAST
        cr.set_source_rgba(*((1, 1, 1, 1) if hc else rgb((0x10, 0x15, 0x1c))))
        CueWave.rrect(cr, 0, 0, w, h, 10)
        cr.fill()
        if w <= 0 or self.dur <= 0:
            return
        X = lambda s: s / self.dur * w
        for i, (a, b) in enumerate(self.segs):
            c = COLORS[i % len(COLORS)]
            cr.set_source_rgba(*((0, 0, 0, .3) if hc else rgb(c, .33 if i == self.selected else .15)))
            CueWave.rrect(cr, X(a), 4, max(2, X(b) - X(a)), h - 8, 6)
            cr.fill()
            if i == self.selected:
                cr.set_source_rgba(*((0, 0, 0, 1) if hc else rgb(c)))
                cr.set_line_width(2)
                CueWave.rrect(cr, X(a), 4, max(2, X(b) - X(a)), h - 8, 6)
                cr.stroke()
            cr.set_source_rgba(*((0, 0, 0, 1) if hc else rgb(c)))
            cr.move_to(X(a) + 5, 18)
            cr.show_text(str(i + 1))
        pk = self.app.peaks(self.it['t'].get('path'))
        if not pk:
            return
        top, bottom = 26, h - 8
        mid, half = (top + bottom) / 2, (bottom - top) / 2
        n = len(pk)
        cr.set_source_rgba(*((0, 0, 0, 1) if hc else (0.79, 0.82, 0.86, .8)))
        for x in range(int(w)):
            i0 = int(x / w * n)
            i1 = max(i0 + 1, int((x + 1) / w * n))
            v = max(pk[i0:min(i1, n)] or [0]) / 255.0
            bh = max(.5, v * half)
            cr.rectangle(x, mid - bh, 1, 2 * bh)
        cr.fill()
