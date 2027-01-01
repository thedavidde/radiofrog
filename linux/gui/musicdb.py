"""Musikdatenbank (wie src/Ui/MusicDbDialog.cs): suchen, filtern, Angaben bearbeiten, Titel in die Playlist legen.
Die Treffer stehen in einer Tabelle mit Spaltenüberschriften, die Orca Zeile für Zeile vorliest."""
from gi.repository import Gtk, GLib
import kit
from kit import T, F, acc, lbl, ftime
from dialogs import Dlg, entry, combo

KINDS = [('', T('Alle Arten')), ('music', T('Musik')), ('jingle', 'Jingle'), ('ad', T('Werbung')), ('news', T('Nachrichten')), ('voice', T('Wort'))]
SORTS = [('artist', T('Interpret')), ('title', T('Titel')), ('album', T('Album')), ('genre', T('Genre')), ('year', T('Jahr')), ('bpm', T('Tempo (BPM)')),
         ('duration', T('Dauer')), ('plays', T('Anzahl Spielungen')), ('last', T('Zuletzt gespielt')), ('rating', T('Bewertung'))]
# Spalte: (Überschrift, Sortierschlüssel, Feld)
COLS = [(T('Interpret'), 'artist', 'artist'), (T('Titel'), 'title', 'title'), (T('Album'), 'album', 'album'), (T('Genre'), 'genre', 'genre'), (T('Jahr'), 'year', 'year'),
        (T('BPM'), 'bpm', 'bpm'), (T('Dauer'), 'duration', 'dur'), (T('Stimmung'), None, 'mood'), (T('Bewertung'), 'rating', 'rating'),
        (T('Gespielt'), 'plays', 'plays'), (T('Zuletzt gespielt'), 'last', 'last')]


def cell(x, field):
    v = x.get(field)
    if field == 'dur':
        return ftime(v or 0)
    if field in ('year', 'bpm', 'rating', 'plays'):
        return str(int(v)) if v else ('0' if field in ('plays', 'rating') else '')
    return v or ''


class MusicDb(Dlg):
    current = None

    @staticmethod
    def show(app):
        if MusicDb.current:
            MusicDb.current.present()
            return
        d = MusicDb(app)
        d.show_all()
        d.q.grab_focus()

    def __init__(self, app):
        super().__init__(app, T('Musikdatenbank'), 1100)
        MusicDb.current = self
        self.set_modal(False)
        self.set_default_size(1100, 720)
        self.items = []
        self.fields = []
        self.sort = 'artist'
        self.desc = False
        self.timer = None
        self.loading = True
        self.hint(T('Durchsucht alle Titel deiner Bibliothek. Die Suche schaut in Interpret, Titel, Album, Genre, Jahr, Stimmung, Kommentar und eigenen Feldern. Enter in der Liste legt die markierten Titel in die Playlist, F2 bearbeitet sie.'))
        self.q = entry('')
        self.q.set_hexpand(True)
        self.field(T('_Suche'), self.q)
        self.q.connect('changed', lambda *_: self.later())
        self.q.connect('activate', lambda *_: self.search(True))
        self.q.connect('key-press-event', self.q_key)

        grid = Gtk.Grid(column_spacing=12, row_spacing=2)
        self.body.pack_start(grid, False, False, 4)
        self.kind = combo(KINDS, '')
        self.genre = combo([('', T('Alle Genres'))], '')
        self.mood = combo([('', T('Alle Stimmungen'))], '')
        self.ysp_from = Gtk.SpinButton.new_with_range(0, 2999, 1)
        self.ysp_to = Gtk.SpinButton.new_with_range(0, 2999, 1)
        self.rest = Gtk.SpinButton.new_with_range(0, 3650, 1)
        self.rating = Gtk.SpinButton.new_with_range(0, 5, 1)
        self.sortc = combo(SORTS, 'artist')
        specs = [(T('_Art'), self.kind), (T('_Genre'), self.genre), (T('Stimmu_ng'), self.mood), (T('Jahr _von (0 = egal)'), self.ysp_from), (T('Jahr _bis (0 = egal)'), self.ysp_to),
                 (T('Nicht gespielt seit … _Tagen (0 = egal)'), self.rest), (T('Mindest-Bewertung (0–5)'), self.rating), (T('Sortieren _nach'), self.sortc)]
        for i, (label, w) in enumerate(specs):
            l = Gtk.Label(label=label, use_underline=True, xalign=0)
            l.set_mnemonic_widget(w)
            acc(w, label.replace('_', ''))
            grid.attach(l, i % 4, (i // 4) * 2, 1, 1)
            grid.attach(w, i % 4, (i // 4) * 2 + 1, 1, 1)
            if isinstance(w, Gtk.ComboBoxText):
                w.connect('changed', lambda *_: self.later())
            else:
                w.connect('value-changed', lambda *_: self.later())
        row = Gtk.Box(spacing=16)
        self.never = self.check(T('Nur noch nie gespielte Titel'), False, into=row)
        self.never.connect('toggled', lambda *_: self.later())
        self.sdesc = self.check(T('Absteigend sortieren'), False, into=row)
        self.sdesc.connect('toggled', lambda *_: self.later())
        self.body.pack_start(row, False, False, 0)
        self.sortc.connect('changed', lambda *_: self.sort_changed())

        self.status = lbl('', 'rf-head')
        self.status.set_margin_top(6)
        self.status.set_line_wrap(True)
        acc(self.status, T('Ergebnis'))
        self.body.pack_start(self.status, False, False, 2)

        self.store = Gtk.ListStore(*([str] * len(COLS)))
        self.tree = Gtk.TreeView(model=self.store)
        self.tree.set_headers_clickable(True)
        self.tree.set_enable_search(False)
        self.tree.get_selection().set_mode(Gtk.SelectionMode.MULTIPLE)
        acc(self.tree, T('Treffer'), T('Enter legt die markierten Titel in die Playlist, F2 öffnet die Angaben zum Bearbeiten.'))
        for i, (title, key, field) in enumerate(COLS):
            col = Gtk.TreeViewColumn(title, Gtk.CellRendererText(ellipsize=3, xalign=1.0 if field in ('year', 'bpm', 'dur', 'plays', 'rating') else 0.0), text=i)
            col.set_resizable(True)
            if field in ('artist', 'title', 'album'):
                col.set_expand(True)
            col.set_min_width(60 if field in ('year', 'bpm', 'dur', 'rating', 'plays') else 100)
            if key:
                col.set_clickable(True)
                col.connect('clicked', lambda c, k=key: self.header(k))
            self.tree.append_column(col)
        self.tree.connect('row-activated', lambda *_: self.add_selected())
        self.tree.connect('key-press-event', self.tree_key)
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.AUTOMATIC)
        sc.set_min_content_height(280)
        sc.add(self.tree)
        self.body.pack_start(sc, True, True, 2)

        tools = Gtk.Box(spacing=8)
        self.add_btn = kit.btn(T('In Playlist einlegen'), T('In Playlist einlegen'), T('Legt die markierten Titel ans Ende der Playlist. Enter'), self.add_selected)
        self.edit_btn = kit.btn(T('Bearbeiten …'), T('Bearbeiten …'), T('Ändert Titel, Interpret, Album, Genre, Jahr, Tempo, Stimmung, Bewertung und eigene Felder der markierten Titel. F2'), self.edit_selected)
        tools.pack_start(self.add_btn, False, False, 0)
        tools.pack_start(self.edit_btn, False, False, 0)
        tools.pack_start(kit.btn(T('Neu einlesen'), T('Neu einlesen'), T('Liest alle Bibliotheksordner neu ein. Stimmung, Bewertung und Spielzähler bleiben erhalten.'), lambda: (app.send(type='library.rescan'), app.toast(T('Bibliothek wird neu eingelesen …')), GLib.timeout_add(2500, self.once, self.search))), False, False, 0)
        tools.pack_start(kit.btn(T('Filter zurücksetzen'), T('Filter zurücksetzen'), T('Setzt Suche und alle Filter zurück'), self.reset), False, False, 0)
        self.body.pack_start(tools, False, False, 6)
        self.foot(T('Schließen'), lambda: self.response(Gtk.ResponseType.CLOSE), cancel=True)
        self.connect('response', lambda *_: self.destroy())
        self.connect('destroy', self.closed)
        self.loading = False
        GLib.idle_add(lambda: (self.search(False), False)[-1])

    def once(self, fn):
        fn()
        return False

    # ── Abfrage ──
    def later(self):
        if self.loading:
            return
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add(300, lambda: (self.search(True), False)[-1])

    def sort_changed(self):
        self.sort = self.sortc.get_active_id() or 'artist'
        self.later()

    def header(self, key):
        self.desc = (not self.desc) if key == self.sort else False
        self.sort = key
        self.loading = True
        self.sortc.set_active_id(key)
        self.sdesc.set_active(self.desc)
        self.loading = False
        self.search(True)

    def reset(self):
        self.loading = True
        self.q.set_text('')
        for c in (self.kind, self.genre, self.mood):
            c.set_active(0)
        for s in (self.ysp_from, self.ysp_to, self.rest, self.rating):
            s.set_value(0)
        self.never.set_active(False)
        self.sdesc.set_active(False)
        self.sortc.set_active_id('artist')
        self.sort, self.desc = 'artist', False
        self.loading = False
        self.search(True)
        self.q.grab_focus()

    def search(self, speak=False):
        self.sort = self.sortc.get_active_id() or 'artist'
        self.desc = self.sdesc.get_active()
        msg = {'type': 'music.query', 'q': self.q.get_text(), 'kind': self.kind.get_active_id() or '', 'genre': self.genre.get_active_id() or '', 'mood': self.mood.get_active_id() or '',
               'yearFrom': self.ysp_from.get_value_as_int(), 'yearTo': self.ysp_to.get_value_as_int(), 'restDays': self.rest.get_value_as_int(),
               'minRating': self.rating.get_value_as_int(), 'never': self.never.get_active(), 'sort': self.sort, 'desc': self.desc}
        self.app.request(msg, lambda m: self.got(m, speak))

    def facet(self, c, first, values):
        cur = c.get_active_id() or ''
        self.loading = True
        c.remove_all()
        c.append('', first)
        for v in values:
            c.append(v, v)
        if not c.set_active_id(cur):
            c.set_active(0)
        self.loading = False

    def got(self, m, speak):
        self.items = m.get('items') or []
        self.fields = m.get('fields') or []
        self.facet(self.genre, T('Alle Genres'), m.get('genres') or [])
        self.facet(self.mood, T('Alle Stimmungen'), m.get('moods') or [])
        self.store.clear()
        for x in self.items:
            self.store.append([cell(x, f) for _, _, f in COLS])
        total = m.get('total', 0)
        n = len(self.items)
        if total == 0:
            text = T('Die Bibliothek ist leer. Unter Einstellungen › Bibliothek Musikordner hinzufügen.')
        elif m.get('scanning'):
            text = F('{0} Treffer. Die Bibliothek wird noch eingelesen ({1}).', n, m.get('status') or '')
        elif n >= 1000:
            text = F('Mehr als {0} Treffer von {1} Titeln – Suche oder Filter eingrenzen.', n, total)
        else:
            text = F('{0} Treffer von {1} Titeln', n, total)
        kit.text(self.status, text)
        if n:
            self.tree.set_cursor(Gtk.TreePath.new_first())
        if speak and self.q.has_focus():
            self.app.say(text)

    # ── Aktionen ──
    def selected(self):
        model, paths = self.tree.get_selection().get_selected_rows()
        return [self.items[p.get_indices()[0]] for p in paths if p.get_indices()[0] < len(self.items)]

    def add_selected(self):
        sel = self.selected()
        if not sel:
            self.app.say(T('Nichts markiert'))
            return
        self.app.send(type='playlist.add', paths=[x['path'] for x in sel])
        self.app.say(F('{0} Titel in die Playlist gelegt', len(sel)) if len(sel) > 1 else F('{0} in die Playlist gelegt', sel[0].get('title') or ''))

    def edit_selected(self):
        sel = self.selected()
        if not sel:
            self.app.say(T('Nichts markiert'))
            return
        EditDlg(self, sel, self.fields).run_edit()

    def q_key(self, w, e):
        from gi.repository import Gdk
        if e.keyval == Gdk.KEY_Down and self.items:
            self.tree.grab_focus()
            return True
        return False

    def tree_key(self, w, e):
        from gi.repository import Gdk
        if e.keyval == Gdk.KEY_F2:
            self.edit_selected()
            return True
        return False

    def closed(self, *_):
        if MusicDb.current is self:
            MusicDb.current = None


class EditDlg(Dlg):
    """Angaben eines oder mehrerer Titel ändern. Bei mehreren gilt: leer gelassene Felder bleiben unverändert."""

    def __init__(self, win, sel, fields):
        super().__init__(win, T('Titel bearbeiten') if len(sel) == 1 else F('{0} Titel bearbeiten', len(sel)), 560)
        self.win, self.sel, self.fields = win, sel, fields
        self.multi = len(sel) > 1
        one = sel[0]
        if self.multi:
            self.hint(T('Nur ausgefüllte Felder werden bei allen markierten Titeln geändert. Leere Felder bleiben, wie sie sind.'))
        self.e = {}
        order = [('title', T('_Titel')), ('artist', T('_Interpret')), ('album', T('_Album')), ('genre', T('_Genre')), ('year', T('_Jahr')), ('bpm', T('Tempo (_BPM)')), ('mood', T('_Stimmung')), ('comment', T('_Kommentar'))]
        for key, label in order:
            if key == 'title' and self.multi:
                continue
            self.e[key] = self.field(label, entry('' if self.multi else cell(one, key) if key not in ('year', 'bpm') else (str(one.get(key)) if one.get(key) else '')))
        self.rating = self.field(T('Bewertung (0 bis 5)'), combo([('', T('(unverändert)'))] + [(str(i), str(i)) for i in range(6)], '' if self.multi else str(one.get('rating') or 0)))
        self.custom = {}
        for name in fields:
            v = '' if self.multi else (one.get('custom') or {}).get(name, '')
            self.custom[name] = self.field(name, entry(v))
        self.write = self.check(T('Änderungen auch in die Audiodatei schreiben (Titel, Interpret, Album, Genre, Jahr, Tempo, Kommentar)'), True,
                                T('Stimmung, Bewertung und eigene Felder liegen immer nur in der Datenbank, nicht in der Datei.'))
        self.foot(T('Abbrechen'), self.destroy, cancel=True)
        self.foot(T('Speichern'), self.save, primary=True)

    def save(self):
        patch = {}
        for key, w in self.e.items():
            v = w.get_text().strip()
            if self.multi:
                if v:
                    patch[key] = v
            else:
                old = self.sel[0].get(key)
                old = ('' if not old else str(int(old)) if key in ('year', 'bpm') else str(old))
                if v != old:
                    patch[key] = v
        r = self.rating.get_active_id() or ''
        if r != '' and (self.multi or r != str(self.sel[0].get('rating') or 0)):
            patch['rating'] = r
        for name, w in self.custom.items():
            v = w.get_text().strip()
            if self.multi:
                if v:
                    patch['c:' + name] = v
            elif v != (self.sel[0].get('custom') or {}).get(name, ''):
                patch['c:' + name] = v
        if not patch:
            self.response(Gtk.ResponseType.CANCEL)
            return
        win = self.win

        def done(m):
            errs = m.get('errors') or []
            if errs:
                kit.message(win.app, T('Nicht alles konnte gespeichert werden:') + '\n' + '\n'.join(errs[:6]))
            else:
                win.app.say(F('{0} Titel gespeichert', m.get('changed', 0)))
            win.search(False)
        win.app.request({'type': 'music.edit', 'paths': [x['path'] for x in self.sel], 'set': patch, 'writeTags': self.write.get_active()}, done)
        self.response(Gtk.ResponseType.OK)

    def run_edit(self):
        first = next(iter(self.e.values()))
        self.show_all()
        first.grab_focus()
        self.run()
        self.destroy()
