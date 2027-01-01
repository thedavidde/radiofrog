"""Bibliothek (Suche), Ordner, Sendeprotokoll und Encoder-Status als Reiter."""
import os, time
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, popup, ftime, fsay, type_name, num
from widgets import Meter
import dialogs, settings as settings_ui


class LibRow(Gtk.ListBoxRow):
    def __init__(self, owner, path, title, artist='', dur=0, typ='music', is_dir=False, is_up=False):
        super().__init__()
        self.path, self.title, self.artist, self.dur, self.type, self.is_dir, self.is_up = path, title, artist, dur, typ, is_dir, is_up
        ev = Gtk.EventBox()
        g = Gtk.Box(spacing=8)
        g.set_margin_start(4)
        g.set_margin_end(6)
        g.set_margin_top(2)
        g.set_margin_bottom(2)
        icon = lbl('‹' if is_up else '›' if is_dir else '', 'rf-dim', xalign=0.5)
        icon.set_size_request(14, -1)
        col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        col.pack_start(lbl(title or '', ellipsize=True), False, False, 0)
        sub = '' if is_dir else (artist or '') + ((' · ' if artist else '') + type_name(typ) if typ and typ != 'music' else '')
        if sub:
            col.pack_start(lbl(sub, 'rf-dim rf-small', ellipsize=True), False, False, 0)
        g.pack_start(icon, False, False, 0)
        g.pack_start(col, True, True, 0)
        if not is_dir:
            g.pack_end(lbl(ftime(dur), 'rf-mono rf-dim', xalign=1), False, False, 0)
        ev.add(g)
        self.add(ev)
        for w in kit_walk(g):
            if isinstance(w, Gtk.Label):
                kit.quiet(w)
        acc(self, T('Eine Ebene höher') if is_up else T('Ordner ') + (title or '') if is_dir else (title or '') + (T(' von ') + artist if artist else '') + (', ' + fsay(dur) if dur else '') + (', ' + type_name(typ) if typ and typ != 'music' else ''))
        if not is_dir:
            owner.drag_source(ev, 'lib', lambda: owner.drag_paths(self))
        ev.connect('button-press-event', owner.lib_press, self)


def kit_walk(w):
    yield w
    if isinstance(w, Gtk.Container):
        for c in w.get_children():
            yield from kit_walk(c)


class BrowserMixin:

    def notes_changed(self, *_):
        if self.notes_loading:
            return
        if self.notes_timer:
            GLib.source_remove(self.notes_timer)
        self.notes_timer = GLib.timeout_add(700, lambda: (self.notes_flush(), False)[-1])

    def notes_flush(self):
        if self.notes_timer:
            GLib.source_remove(self.notes_timer)
            self.notes_timer = None
            b = self.notes_buf
            self.send(type='notes.save', text=b.get_text(b.get_start_iter(), b.get_end_iter(), True))

    def apply_notes(self):
        """Reiter „Notizen“ ein-/ausblenden und Text übernehmen (nicht während des Tippens)."""
        s = (self.full or {}).get('settings', {})
        show = s.get('showNotes', True)
        self.notes_page.set_visible(show)
        if not show and self.tabs.get_current_page() == self.tabs.page_num(self.notes_page):
            self.tabs.set_current_page(0)
        text = s.get('notesText') or ''
        b = self.notes_buf
        if not self.notes_view.has_focus() and b.get_text(b.get_start_iter(), b.get_end_iter(), True) != text:
            self.notes_loading = True
            b.set_text(text)
            self.notes_loading = False

    def build_browser(self):
        pane = kit.frame(T('Bibliothek, Ordner und Protokoll'))
        self.browser_pane = pane
        self.tabs = Gtk.Notebook()
        acc(self.tabs, T('Ansicht'), T('Strg+Tab wechselt zwischen Bibliothek, Ordner, Protokoll und Encoder.'))
        # ── Bibliothek ──
        lib = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        lib.set_margin_top(6)
        q = Gtk.Box(spacing=8)
        self.lib_q = Gtk.SearchEntry()
        self.lib_q.set_placeholder_text(T('Interpret oder Titel suchen …'))
        acc(self.lib_q, T('Bibliothek durchsuchen'), T('Pfeil runter springt in die Treffer.'))
        self.lib_q.connect('search-changed', lambda *_: self.search())
        self.lib_q.connect('key-press-event', self.search_keys)
        self.lib_status = lbl('', 'rf-dim')
        q.pack_start(self.lib_q, True, True, 0)
        q.pack_end(self.lib_status, False, False, 0)
        lib.pack_start(q, False, False, 0)
        self.lib_list = self.make_list(T('Suchergebnisse'), T('Eingabe hängt an die Playlist an, Umschalt+Eingabe fügt als Nächstes ein. Kontextmenü-Taste für weitere Aktionen.'))
        ov = Gtk.Overlay()
        ov.add(kit.scrolled(self.lib_list))
        self.lib_empty = lbl('', 'rf-dim', xalign=0.5, wrap=True)
        self.lib_empty.set_justify(Gtk.Justification.CENTER)
        self.lib_empty.set_halign(Gtk.Align.CENTER)
        self.lib_empty.set_valign(Gtk.Align.CENTER)
        ov.add_overlay(self.lib_empty)
        ov.set_overlay_pass_through(self.lib_empty, True)
        lib.pack_start(ov, True, True, 0)
        self.tabs.append_page(lib, Gtk.Label(label=T('Bibliothek')))
        # ── Ordner ──
        d = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        d.set_margin_top(6)
        self.dir_path = lbl(T('Orte'), 'rf-dim', ellipsize=True)
        d.pack_start(self.dir_path, False, False, 0)
        self.dir_list = self.make_list(T('Ordnerinhalt'), T('Eingabe öffnet einen Ordner oder hängt einen Titel an. Rücktaste geht eine Ebene höher.'))
        d.pack_start(kit.scrolled(self.dir_list), True, True, 0)
        self.tabs.append_page(d, Gtk.Label(label=T('Ordner')))
        self.dir_loaded = False
        self.dir_current = ''
        # ── Protokoll ──
        lg = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        lg.set_margin_top(6)
        tools = Gtk.Box()
        tools.pack_start(btn(T('Protokoll-Ordner öffnen'), None, T('Sendeprotokoll im Dateimanager zeigen'), lambda: self.send(type='log.open')), False, False, 0)
        lg.pack_start(tools, False, False, 0)
        self.log_list = Gtk.ListBox()
        self.log_list.set_selection_mode(Gtk.SelectionMode.SINGLE)
        acc(self.log_list, T('Zuletzt gesendet'))
        self.log_rows = []
        lg.pack_start(kit.scrolled(self.log_list), True, True, 0)
        self.tabs.append_page(lg, Gtk.Label(label=T('Protokoll')))
        # ── Encoder ──
        self.enc_list = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        self.enc_list.set_margin_top(6)
        acc(self.enc_list, T('Encoder-Status'), role=Atk.Role.PANEL)
        self.tabs.append_page(kit.scrolled(self.enc_list), Gtk.Label(label='Encoder'))
        self.enc_ids = None
        self.enc_cards = []
        self.rec_card = None
        # ── Notizen ──
        self.notes_view = Gtk.TextView()
        self.notes_view.set_wrap_mode(Gtk.WrapMode.WORD_CHAR)
        self.notes_view.set_left_margin(8)
        self.notes_view.set_right_margin(8)
        self.notes_view.set_top_margin(6)
        self.notes_view.set_accepts_tab(False)
        acc(self.notes_view, T('Notizen für die Sendung'), T('Freier Text für deine Live-Sendung, zum Beispiel Ablauf, Namen oder Hinweise. Wird beim Tippen gespeichert. Ausblenden unter Ansicht, Notizen anzeigen.'))
        self.notes_buf = self.notes_view.get_buffer()
        self.notes_loading = False
        self.notes_timer = None
        self.notes_buf.connect('changed', self.notes_changed)
        self.notes_view.connect('focus-out-event', lambda *_: (self.notes_flush(), False)[-1])
        self.notes_page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.notes_page.pack_start(kit.scrolled(self.notes_view), True, True, 0)
        self.notes_page.show_all()
        self.tabs.append_page(self.notes_page, Gtk.Label(label=T('Notizen')))
        self.tabs.connect('switch-page', self.tab_switched)
        pane.pack_start(self.tabs, True, True, 0)
        self.search_timer = None
        return pane

    def tab_switched(self, nb, page, n):
        if n == 1 and not self.dir_loaded:
            self.dir_loaded = True
            self.load_dir('', False)
        if n == 3:
            self.enc_ids = None
            if self.tick:
                GLib.idle_add(lambda: (self.render_encoders(self.tick), False)[-1])

    def make_list(self, name, help_):
        l = Gtk.ListBox()
        l.set_selection_mode(Gtk.SelectionMode.MULTIPLE)
        l.set_activate_on_single_click(False)
        acc(l, name, help_)
        l.connect('row-activated', lambda w, r: self.lib_activate(w, r, False))
        l.connect('key-press-event', self.lib_keys)
        return l

    def drag_paths(self, row):
        lst = row.get_parent()
        paths = [r.path for r in lst.get_selected_rows() if isinstance(r, LibRow) and not r.is_dir]
        return paths if row.path in paths else [row.path]

    def lib_press(self, ev, e, row):
        lst = row.get_parent()
        if e.type == Gdk.EventType._2BUTTON_PRESS and e.button == 1:
            if row.is_dir:
                self.load_dir(row.path, False)
            else:
                self.send(type='playlist.add', paths=[row.path], index=-1)
                self.toast(T('An die Playlist angehängt.'))
            return True
        if e.button == 3:
            if not row.is_selected():
                lst.unselect_all()
                lst.select_row(row)
            row.grab_focus()
            self.lib_menu(lst, e)
            return True
        return False

    def lib_activate(self, lst, r, shift):
        if not isinstance(r, LibRow):
            return
        if r.is_dir:
            self.load_dir(r.path, True)
            return
        paths = [x.path for x in lst.get_selected_rows() if isinstance(x, LibRow) and not x.is_dir] or [r.path]
        self.send(type='playlist.add', paths=paths, index=self.next_insert_index() if shift else -1)
        self.say(T('Als Nächstes eingefügt') if shift else T('An die Playlist angehängt'))

    def lib_keys(self, lst, e):
        k = e.keyval
        shift = bool(e.state & Gdk.ModifierType.SHIFT_MASK)
        f = self.get_focus()
        r = f if isinstance(f, LibRow) else None
        rows = lst.get_children()
        if k in (Gdk.KEY_Up, Gdk.KEY_KP_Up) and lst is self.lib_list and (not rows or r is rows[0]) and not shift:
            self.lib_q.grab_focus()
            return True
        if k == Gdk.KEY_BackSpace and lst is self.dir_list:
            up = next((x for x in rows if x.is_up), None)
            if up:
                self.load_dir(up.path, True)
            return True
        if k in (Gdk.KEY_Return, Gdk.KEY_KP_Enter) and r:
            self.lib_activate(lst, r, shift)
            return True
        if k == Gdk.KEY_Menu or (k == Gdk.KEY_F10 and shift):
            self.lib_menu(lst, None)
            return True
        return False

    def lib_menu(self, lst, event):
        paths = [x.path for x in lst.get_selected_rows() if isinstance(x, LibRow) and not x.is_dir]
        f = self.get_focus()
        if not paths and isinstance(f, LibRow) and not f.is_dir:
            paths = [f.path]
        if not paths:
            sel = [x for x in lst.get_selected_rows() if isinstance(x, LibRow)]
            if not sel and isinstance(f, LibRow):
                sel = [f]
            if len(sel) == 1 and sel[0].is_dir and not sel[0].is_up and sel[0].path:
                d = sel[0].path
                popup([(T('Sendung füllen aus diesem Ordner …'), lambda: dialogs.FillDialog.show(self, d))],
                      f if isinstance(f, Gtk.Widget) else lst, event)
            return
        popup([(T('An die Playlist anhängen'), lambda: (self.send(type='playlist.add', paths=paths, index=-1), self.say(T('Angehängt'))), T('Eingabe')),
               (T('Als Nächstes einfügen'), lambda: (self.send(type='playlist.add', paths=paths, index=self.next_insert_index()), self.say(T('Als Nächstes eingefügt'))), T('Umschalt+Eingabe')),
               (T('Auf eine Cart-Taste legen …'), lambda: dialogs.AskCart.show(self, None, lambda page, index: self.send(type='cart.assign', page=page, index=index, paths=paths)))],
              f if isinstance(f, Gtk.Widget) else lst, event)

    def search_keys(self, w, e):
        if e.keyval in (Gdk.KEY_Down, Gdk.KEY_KP_Down):
            rows = self.lib_list.get_children()
            if rows:
                self.focus_list(self.lib_list)
                return True
        return False

    def focus_list(self, lst):
        rows = lst.get_children()
        if not rows:
            lst.grab_focus()
            return
        sel = lst.get_selected_rows()
        r = sel[0] if sel else rows[0]
        if not sel:
            lst.select_row(r)
        r.grab_focus()

    def search(self):
        q = self.lib_q.get_text() if hasattr(self, 'lib_q') else ''

        def got(m):
            for c in self.lib_list.get_children():
                self.lib_list.remove(c)
            items = m.get('items') or []
            for x in items:
                self.lib_list.add(LibRow(self, x['path'], x.get('title'), x.get('artist'), x.get('dur') or 0, x.get('type') or 'music'))
            self.lib_list.show_all()
            if items:
                self.lib_list.select_row(self.lib_list.get_row_at_index(0))
            has_folders = bool(((self.full or {}).get('settings') or {}).get('folders'))
            if not items:
                text(self.lib_empty, T('Nichts gefunden – andere Schreibweise versuchen.') if has_folders else T('Noch keine Musikordner.\nUnter Datei › Systemsteuerung › Bibliothek Ordner hinzufügen.'))
                vis(self.lib_empty, True)
                if q and self.lib_q.has_focus():
                    self.say(T('Keine Treffer'))
            else:
                vis(self.lib_empty, False)
                if q and self.lib_q.has_focus():
                    self.say(T('Mehr als 400 Treffer') if len(items) >= 400 else str(len(items)) + T(' Treffer. Pfeil runter zur Liste'))
        self.request({'type': 'library.search', 'q': q}, got)

    def load_dir(self, path, speak):
        def got(m):
            self.dir_current = m.get('path') or ''
            text(self.dir_path, self.dir_current or T('Orte'))
            for c in self.dir_list.get_children():
                self.dir_list.remove(c)
            if self.dir_current:
                self.dir_list.add(LibRow(self, m.get('parent') or '', T('Eine Ebene höher'), is_dir=True, is_up=True))
            if m.get('error'):
                self.toast(m['error'], 'error')
            n = 0
            for x in m.get('items') or []:
                self.dir_list.add(LibRow(self, x['path'], x['name'], is_dir=x.get('dir', False)))
                n += 1
            self.dir_list.show_all()
            acc(self.dir_list, T('Ordnerinhalt ') + (self.dir_current or T('Orte')))
            first = self.dir_list.get_row_at_index(0)
            if first:
                self.dir_list.select_row(first)
            if speak:
                self.say(F('{0}, {1} Einträge', os.path.basename(self.dir_current.rstrip('/')) if self.dir_current else T('Orte'), n))
                self.focus_list(self.dir_list)
        self.request({'type': 'folder.list', 'path': path}, got)

    def render_log(self):
        rows = [(l.get('time'), l.get('kind'), ((l.get('artist') + ' – ') if l.get('artist') else '') + (l.get('title') or '')) for l in (self.full or {}).get('log', [])]
        if rows == self.log_rows:
            return
        self.log_rows = rows
        for c in self.log_list.get_children():
            self.log_list.remove(c)
        for tm, kind, txt in rows:
            r = Gtk.ListBoxRow()
            b = Gtk.Box(spacing=10)
            b.set_margin_start(4)
            b.pack_start(kit.quiet(lbl(tm or '', 'rf-mono rf-dim')), False, False, 0)
            b.pack_start(kit.quiet(lbl(kind or '', 'rf-dim rf-small')), False, False, 0)
            b.pack_start(kit.quiet(lbl(txt, ellipsize=True)), True, True, 0)
            r.add(b)
            acc(r, f'{tm}, {kind}, {txt}')
            self.log_list.add(r)
        self.log_list.show_all()

    # ══════════════ Encoder-Status ══════════════
    def enc_card(self, name, stream):
        c = {'last_bytes': 0, 'last_t': 0, 'kbps': 0}
        b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        cls(b, 'rf-strip')
        acc(b, ('Encoder ' if stream else '') + name, role=Atk.Role.PANEL)
        head = Gtk.Box(spacing=10)
        head.pack_start(lbl(name, 'rf-head'), False, False, 0)
        c['status'] = lbl('')
        head.pack_start(c['status'], False, False, 0)
        c['toggle'] = Gtk.Button(label='')
        head.pack_end(c['toggle'], False, False, 0)
        b.pack_start(head, False, False, 0)
        if stream:
            c['meter'] = Meter(horizontal=True, height=12)
            b.pack_start(c['meter'], False, False, 0)
        g = Gtk.Grid(column_spacing=8, row_spacing=2)
        row = [0]

        def line(label):
            l = lbl(label, 'rf-dim')
            v = lbl('', wrap=True, selectable=False)
            v.set_hexpand(True)
            l.set_mnemonic_widget(None)
            v.get_accessible().add_relationship(Atk.RelationType.LABELLED_BY, l.get_accessible())
            g.attach(l, 0, row[0], 1, 1)
            g.attach(v, 1, row[0], 1, 1)
            row[0] += 1
            return l, v
        if stream:
            for key, label in (('server', 'Server'), ('format', 'Format'), ('online', 'Online'), ('sent', T('Gesendet')), ('buffer', T('Puffer')), ('meta', T('Titel'))):
                c[key] = line(label)[1]
        else:
            c['server'] = line(T('Datei'))[1]
            c['format'] = line(T('Dauer'))[1]
        c['error_label'], c['error'] = line(T('Fehler'))
        cls(c['error'], 'rf-onair')
        b.pack_start(g, False, False, 0)
        c['root'] = b
        return c

    def render_encoders(self, t):
        streams = t.get('streams') or []
        ids = ','.join(s['id'] + s['name'] for s in streams) + '|'
        if ids != self.enc_ids:
            self.enc_ids = ids
            for w in self.enc_list.get_children():
                self.enc_list.remove(w)
            self.enc_cards = []
            if not streams:
                self.enc_list.pack_start(btn(T('Stream einrichten …'), T('Kein Stream eingerichtet. Stream einrichten'), T('Server-Zugang unter Systemsteuerung › Stream eintragen'), lambda: settings_ui.open(self, 'stream')), False, False, 0)
            for s in streams:
                c = self.enc_card(s['name'], True)
                c['id'] = s['id']
                c['toggle'].connect('clicked', lambda *_, i=s['id']: self.stream_toggle(i))
                self.enc_cards.append(c)
                self.enc_list.pack_start(c['root'], False, False, 0)
            self.rec_card = self.enc_card(T('Aufnahme'), False)
            self.rec_card['toggle'].connect('clicked', lambda *_: self.cmd('RECORD ON/OFF'))
            self.enc_list.pack_start(self.rec_card['root'], False, False, 0)
            self.enc_list.show_all()
        now = time.monotonic()
        for c in self.enc_cards:
            s = next((x for x in streams if x['id'] == c['id']), None)
            if not s:
                continue
            online = s.get('status') == 'online'
            text(c['status'], T('sendet') if online else s.get('status') if s.get('running') else T('aus'))
            for k in ('rf-go', 'rf-onair', 'rf-pfl', 'rf-dim'):
                cls(c['status'], k, k == ('rf-go' if online else 'rf-onair' if s.get('error') and s.get('running') else 'rf-pfl' if s.get('running') else 'rf-dim'))
            c['toggle'].set_label(T('Trennen') if s.get('running') else T('Verbinden'))
            acc(c['toggle'], s['name'] + ' ' + (T('trennen') if s.get('running') else T('verbinden')))
            c['meter'].set(s.get('meter') if online else [-90, -90])
            if now - c['last_t'] >= 2:
                if c['last_t']:
                    c['kbps'] = max(0, (s.get('bytes', 0) - c['last_bytes']) * 8 / 1000 / (now - c['last_t']))
                c['last_bytes'], c['last_t'] = s.get('bytes', 0), now
            shout = s.get('server') == 'shoutcast'
            text(c['server'], f"{'Shoutcast' if shout else 'Icecast'} · {s.get('host')}:{s.get('port')}{'' if shout else s.get('mount') or ''}")
            text(c['format'], f"{(s.get('format') or '').upper()} · {s.get('kbps')} kbit/s" + (F(' (tatsächlich {0})', round(c['kbps'])) if online and c['kbps'] > 0 else ''))
            text(c['online'], f"seit {s.get('since')} · {ftime(s.get('online', 0))}" if online else '–')
            text(c['sent'], num(s.get('bytes', 0) / 1048576.0) + ' MB' if s.get('bytes') else '–')
            text(c['buffer'], (num(s.get('buffer', 0), 2) + ' s' + (' – Server nimmt zu langsam ab' if s.get('buffer', 0) > 2 else '') + (' · Daten verworfen' if s.get('dropped') else '')) if online else '–')
            text(c['meta'], s.get('meta') or '–')
            text(c['error'], s.get('error') or '')
            vis(c['error'], bool(s.get('error')))
            vis(c['error_label'], bool(s.get('error')))
            acc(c['root'], f"Encoder {s['name']}: " + (T('sendet') if online else s.get('status') if s.get('running') else T('aus')) + ((T(', Fehler ') + s['error']) if s.get('error') else ''))
        rc = self.rec_card
        if rc:
            rec = t.get('rec') or {}
            text(rc['status'], T('nimmt auf') if rec.get('on') else T('aus'))
            cls(rc['status'], 'rf-onair', bool(rec.get('on')))
            rc['toggle'].set_label(T('Beenden') if rec.get('on') else T('Starten'))
            acc(rc['toggle'], T('Aufnahme beenden') if rec.get('on') else T('Aufnahme starten'))
            text(rc['server'], os.path.basename(rec['file']) if rec.get('file') else '–')
            text(rc['format'], ftime(rec.get('secs', 0)) if rec.get('on') else '–')
            text(rc['error'], rec.get('error') or '')
            vis(rc['error'], bool(rec.get('error')))
            vis(rc['error_label'], bool(rec.get('error')))
