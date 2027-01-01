"""Hörerstatistik (wie src/Ui/ListenersDialog.cs): aktuelle Zahl, Spitze, Mountpoints und Verlauf. Alles als Text für Orca."""
from gi.repository import Gtk, GLib
import kit
from kit import T, F, acc, lbl
from dialogs import Dlg


class Listeners(Dlg):
    current = None
    last = None

    @staticmethod
    def on_state(m):
        Listeners.last = m
        if Listeners.current:
            Listeners.current.render(m)

    @staticmethod
    def show(app):
        if Listeners.current:
            Listeners.current.present()
            return
        d = Listeners(app)
        d.show_all()
        d.refresh_btn.grab_focus()

    def __init__(self, app):
        super().__init__(app, T('Hörerstatistik'), 700)
        Listeners.current = self
        self.set_modal(False)
        self.set_default_size(700, 680)
        self.refreshing = False
        self.hint(T('Zeigt die Hörer deines Icecast-Servers oder von laut.fm. Server, Port und Admin-Zugang trägst du unter Einstellungen → Hörerstatistik ein. Mit der Überwachung prüft Radiofrog regelmäßig und sagt neue und gegangene Hörer an.'))
        self.big = lbl('–', 'rf-head')
        self.big.set_markup('<span size="48000" weight="bold">–</span>')
        acc(self.big, T('Hörer jetzt'))
        self.body.pack_start(self.big, False, False, 4)
        self.summary = lbl(T('Noch nicht abgefragt.'), 'rf-head')
        self.summary.set_line_wrap(True)
        acc(self.summary, T('Stand'))
        self.body.pack_start(self.summary, False, False, 2)
        self.meta = lbl('', 'rf-dim')
        self.meta.set_line_wrap(True)
        self.body.pack_start(self.meta, False, False, 2)
        row = Gtk.Box(spacing=8)
        self.refresh_btn = kit.btn(T('Jetzt abfragen'), T('Jetzt abfragen'), T('Fragt den Server sofort ab und aktualisiert die Anzeige'), lambda: app.send(type='listeners.refresh'))
        row.pack_start(self.refresh_btn, False, False, 0)
        row.pack_start(kit.btn(T('Hörerzahl vorlesen'), T('Hörerzahl vorlesen'), T('Sagt die aktuelle Hörerzahl an. Strg+Umschalt+H'), lambda: app.send(type='cmd', command='LISTENERS')), False, False, 0)
        import settings as settings_ui
        row.pack_start(kit.btn(T('Einstellungen …'), T('Einstellungen …'), T('Öffnet die Einstellungen der Hörerstatistik'), lambda: settings_ui.open(app, 'listeners')), False, False, 0)
        self.body.pack_start(row, False, False, 4)
        self.watch = self.check(T('Hörer alle paar Sekunden prüfen und Änderungen ansagen'), False, T('Neue und gegangene Hörer werden angesagt. Das Intervall stellst du in den Einstellungen ein.'))
        self.watch.connect('toggled', lambda c: self.refreshing or app.send(type='cmd', command='LISTENERS WATCH ' + ('ON' if c.get_active() else 'OFF')))
        self.heading(T('Mountpoints'))
        self.mounts = Gtk.ListBox()
        acc(self.mounts, T('Mountpoints'))
        self.body.pack_start(self.mounts, False, False, 2)
        self.heading(T('Verlauf der Änderungen'))
        self.history = Gtk.ListBox()
        acc(self.history, T('Verlauf der Änderungen'))
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_min_content_height(140)
        sc.add(self.history)
        self.body.pack_start(sc, True, True, 2)
        self.foot(T('Schließen'), lambda: self.response(Gtk.ResponseType.CLOSE), cancel=True)
        self.connect('response', lambda *_: self.destroy())
        self.connect('destroy', self.closed)
        if Listeners.last:
            self.render(Listeners.last)
        GLib.idle_add(lambda: (app.send(type='listeners.state'), app.send(type='listeners.refresh'), False)[-1])

    def fill(self, box, lines):
        for c in box.get_children():
            box.remove(c)
        for t in lines:
            row = Gtk.ListBoxRow()
            l = lbl(t)
            l.set_margin_start(8)
            l.set_margin_top(3)
            l.set_margin_bottom(3)
            l.set_xalign(0)
            row.add(l)
            box.add(row)
        box.show_all()

    def render(self, m):
        self.refreshing = True
        try:
            configured = bool(m.get('configured'))
            err = m.get('error')
            n = '–' if err or not configured else str(m.get('listeners', 0))
            self.big.set_markup('<span size="48000" weight="bold">' + n + '</span>')
            kit.text(self.summary, m.get('summary') if configured else T('Noch nicht eingerichtet. Bitte unter Einstellungen → Hörerstatistik den Server eintragen.'))
            at = m.get('at') or '–'
            if m.get('source') == 'lautfm':
                kit.text(self.meta, F('Quelle: laut.fm · zuletzt geprüft {0}', at))
            else:
                kit.text(self.meta, F('Quelle: Icecast · Mountpoint {0} · alle Mountpoints zusammen {1} · zuletzt geprüft {2}', m.get('mount') or T('alle'), m.get('total', 0), at))
            self.watch.set_active(bool(m.get('watching')))
            self.fill(self.mounts, [F('{0}: {1} Hörer, Spitze {2}{3}', x['mount'], x['listeners'], x['peak'], (' · ' + x['title']) if x.get('title') else '') for x in m.get('mounts') or []] or [T('Keine Mountpoints.')])
            self.fill(self.history, [x['at'] + '  ' + x['text'] for x in m.get('history') or []] or [T('Noch keine Änderungen seit dem Start.')])
        finally:
            self.refreshing = False

    def closed(self, *_):
        if Listeners.current is self:
            Listeners.current = None
