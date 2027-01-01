"""Playlist: Zeilen werden nur aktualisiert, nicht neu angelegt (Auswahl und Fokus bleiben), Ziehen und Ablegen,
Intro-Countdown groß über der Liste, Tastatur wie unter Windows."""
import json, os, urllib.parse
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, popup, ftime, flong, fsay, type_name, parse_clock
import dialogs, frogmix, otone, studio

TARGETS = {'pl': 1, 'lib': 2, 'cart': 3, 'files': 4}
ENTRIES = [Gtk.TargetEntry.new('radiofrog/pl', Gtk.TargetFlags.SAME_APP, 1), Gtk.TargetEntry.new('radiofrog/lib', Gtk.TargetFlags.SAME_APP, 2),
           Gtk.TargetEntry.new('radiofrog/cart', Gtk.TargetFlags.SAME_APP, 3), Gtk.TargetEntry.new('text/uri-list', 0, 4)]
KIND = {1: 'pl', 2: 'lib', 3: 'cart', 4: 'files'}


class PlRow(Gtk.ListBoxRow):
    def __init__(self, item_id, owner):
        super().__init__()
        self.id = item_id
        self.item = None
        self.speak = ''
        self.vals = {}
        ev = Gtk.EventBox()
        self.add(ev)
        g = Gtk.Grid(column_spacing=8)
        g.set_margin_start(4)
        g.set_margin_end(6)
        g.set_margin_top(3)
        g.set_margin_bottom(3)
        ev.add(g)
        self.mark = lbl('', 'rf-go rf-head', xalign=0.5)
        self.mark.set_size_request(18, -1)
        self.num = lbl('', 'rf-faint rf-small', xalign=1)
        self.num.set_size_request(26, -1)
        self.time = lbl('', 'rf-dim rf-mono rf-small')
        self.time.set_size_request(64, -1)
        col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        col.set_hexpand(True)
        self.title = lbl('', ellipsize=True)
        self.artist = lbl('', 'rf-dim rf-small', ellipsize=True)
        col.pack_start(self.title, False, False, 0)
        col.pack_start(self.artist, False, False, 0)
        self.type = lbl('', 'rf-small')
        self.warn = lbl('', 'rf-onair')
        self.length = lbl('', 'rf-mono', xalign=1)
        for i, w in enumerate((self.mark, self.num, self.time, col, self.type, self.warn, self.length)):
            g.attach(w, i, 0, 1, 1)
            if w is not col:
                kit.quiet(w)
        kit.quiet(self.title)
        kit.quiet(self.artist)
        cls(self, 'rf-row')
        owner.drag_source(ev, 'pl', lambda: self.id)
        ev.connect('button-press-event', owner.pl_press, self)

    def setv(self, key, value):
        if self.vals.get(key) != value:
            self.vals[key] = value
            return True
        return False


class PlaylistMixin:

    def build_playlist(self):
        self.pl_pane = kit.frame('Playlist')
        head = Gtk.Box(spacing=8)
        head.set_margin_bottom(6)
        head.pack_start(lbl('Playlist', 'rf-head'), False, False, 0)
        self.pl_info = lbl('', 'rf-dim')
        head.pack_start(self.pl_info, False, False, 0)
        actions = Gtk.MenuButton(label=T('Aktionen ▾'))
        acc(actions, T('Playlist-Aktionen'), T('Strg+Umschalt+P öffnet dieses Menü. Pfeiltasten wählen, Eingabe führt aus, Escape schließt.'))
        menu = Gtk.Menu()
        for it in [(T('Moderation aufnehmen'), lambda: self.cmd('VOICETRACK RECORD'), T('Strg+Umschalt+F9')),
                   (T('Sendungs-Studio …'), self.open_production, T('Strg+Umschalt+F2')),
                   (T('Sendung füllen …'), lambda: dialogs.FillDialog.show(self), T('Strg+L')),
                   (T('Dateien hinzufügen …'), self.add_files_dialog, None),
                   (T('Soundpaket anlegen …'), self.package_dialog, None),
                   (T('Zeitversetzte Sender aufholen lassen'), lambda: self.send(type='package.catchup'), None), None,
                   (T('Playlist öffnen …'), lambda: self.playlist_open(False), T('Strg+O')),
                   (T('Playlist speichern …'), self.playlist_save, T('Strg+S')),
                   (T('Alle Titel wieder einplanen'), lambda: self.send(type='playlist.replan'), None),
                   (T('Playlist leeren'), self.clear_playlist, T('Umschalt+L')),
                   (T('Gespielte Titel entfernen'), lambda: self.send(type='playlist.removePlayed'), None)]:
            menu.append(Gtk.SeparatorMenuItem() if it is None else kit.menu_item(it[0], it[1], it[2]))
        menu.show_all()
        actions.set_popup(menu)
        self.pl_actions = actions
        head.pack_end(actions, False, False, 0)
        head.pack_end(btn(T('Playlist leeren'), T('Playlist leeren'), T('Leert sofort die gesamte Playlist und stoppt laufende Playlist-Titel sowie die Automation.'), lambda: self.send(type='playlist.clear', keepPlaying=False)), False, False, 0)
        self.voice_button = btn(T('Moderation aufnehmen'), T('Moderation aufnehmen'), T('Strg+Umschalt+F9: Moderation starten oder beenden und direkt in die Playlist einfügen. Das Mikrofon wird dadurch nicht auf Sendung geschaltet.'), lambda: self.cmd('VOICETRACK RECORD'))
        voice_head = Gtk.Box(spacing=8)
        voice_head.pack_start(self.voice_button, False, False, 0)
        self.voice_time = lbl('', 'rf-mono rf-small')
        self.voice_time.set_can_focus(True)
        acc(self.voice_time, T('Dauer der Moderationsaufnahme'))
        voice_head.pack_start(self.voice_time, False, False, 0)
        self.voice_menu = menu.get_children()[0]
        self.voice_menu_label = self.voice_menu.get_child().get_children()[0]
        self.rotation_info = lbl('', 'rf-dim rf-small', ellipsize=True)
        self.rotation_info.set_max_width_chars(22)
        acc(self.rotation_info, T('Status der automatischen laut.fm-Prüfung'))
        head.pack_end(self.rotation_info, False, False, 0)
        self.pl_pane.pack_start(head, False, False, 0)
        self.pl_pane.pack_start(voice_head, False, False, 4)

        self.pl_list = Gtk.ListBox()
        self.pl_list.set_selection_mode(Gtk.SelectionMode.MULTIPLE)
        self.pl_list.set_activate_on_single_click(False)
        acc(self.pl_list, 'Playlist', T('Pfeiltasten wählen, Eingabe lädt als Nächstes, F2 bearbeitet, Strg+Pfeil verschiebt, Entf entfernt, Kontextmenü-Taste zeigt alle Aktionen.'))
        self.pl_list.connect('row-activated', lambda _, r: self.cue(r))
        self.pl_list.connect('key-press-event', self.playlist_keys)
        self.pl_list.connect('button-press-event', lambda w, e: self.playlist_menu(e) if e.button == 3 else False)
        self.pl_rows = []
        self.pending_focus = -1
        self.rotation_announcement = ''
        sc = kit.scrolled(self.pl_list)
        self.pl_scroll = sc
        ov = Gtk.Overlay()
        ov.add(sc)
        self.pl_empty = lbl(T('Die Playlist ist leer.\nTitel aus der Bibliothek hierher ziehen, Dateien aus dem Dateimanager ablegen\noder oben „Aktionen“ › „Dateien hinzufügen“ wählen.'), 'rf-dim', xalign=0.5)
        self.pl_empty.set_justify(Gtk.Justification.CENTER)
        self.pl_empty.set_halign(Gtk.Align.CENTER)
        self.pl_empty.set_valign(Gtk.Align.CENTER)
        ov.add_overlay(self.pl_empty)
        ov.set_overlay_pass_through(self.pl_empty, True)
        ov.add_overlay(self.build_ramp())
        self.pl_pane.pack_start(ov, True, True, 0)
        self.drop_target(self.pl_list, self.pl_drop, allow=('pl', 'lib', 'cart', 'files'), mark=True)
        return self.pl_pane

    def render_voice(self, t):
        voice = t.get('voice') or {}
        cls(self.voice_button, 'rf-voice-recording', bool(voice.get('on')))
        title = T('Moderation beenden') if voice.get('on') else T('Moderation aufnehmen')
        if self.voice_button.get_label() != title:
            self.voice_button.set_label(title)
            acc(self.voice_button, title)
        text(self.voice_menu_label, title)
        acc(self.voice_menu, title)
        time = ftime(voice.get('secs', 0)) if voice.get('on') else ''
        text(self.voice_time, time)
        acc(self.voice_time, T('Dauer der Moderationsaufnahme') + (': ' + time if time else ''))

    # ── Intro-Countdown ──
    def build_ramp(self):
        ev = Gtk.EventBox()
        cls(ev, 'rf-ramp')
        st = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        st.set_halign(Gtk.Align.CENTER)
        st.set_valign(Gtk.Align.CENTER)
        st.pack_start(lbl('INTRO', 'rf-ramplabel rf-go', xalign=0.5), False, False, 0)
        self.ramp_time = kit.quiet(lbl('0:00.0', 'rf-ramptime rf-mono', xalign=0.5))
        self.ramp_title = kit.quiet(lbl('', 'rf-title', xalign=0.5, ellipsize=True))
        self.ramp_bar = Gtk.ProgressBar()
        self.ramp_bar.set_size_request(520, 10)
        kit.quiet(self.ramp_bar)
        hint = lbl(T('bis der Gesang einsetzt · Klick blendet aus'), 'rf-faint', xalign=0.5)
        for w in (self.ramp_time, self.ramp_title, self.ramp_bar, hint):
            st.pack_start(w, False, False, 0)
        ev.add(st)
        ev.set_tooltip_text(T('Klicken: für diesen Titel ausblenden'))
        # nur Anzeige – Screenreader bekommen „Intro noch 5 Sekunden“ und Alt+1/Alt+2
        kit.quiet(ev)
        self.ramp_hidden = None
        self.ramp_item = None
        ev.connect('button-press-event', lambda *_: (setattr(self, 'ramp_hidden', self.ramp_item), vis(ev, False), True)[-1])
        self.ramp = ev
        return ev

    def render_ramp(self, t):
        if not self.full or not self.full['settings'].get('showRamp', True):
            vis(self.ramp, False)
            return
        best = bt = None
        for pd in t.get('players', []):
            if pd['state'] != 'playing':
                continue
            tr = self.player_track(pd['name'])
            if not tr or not (tr.get('intro') or 0) > 0 or pd['pos'] >= tr['intro']:
                continue
            if best is None or pd['pos'] < best['pos']:
                best, bt = pd, tr
        if best is None or self.ramp_hidden == best.get('item'):
            vis(self.ramp, False)
            return
        self.ramp_item = best.get('item')
        left = bt['intro'] - best['pos']
        total = max(0.1, bt['intro'] - bt['cueIn'])
        vis(self.ramp, True)
        color = 'rf-onair' if left <= 3 else 'rf-pfl' if left <= 10 else 'rf-go'
        for c in ('rf-onair', 'rf-pfl', 'rf-go'):
            cls(self.ramp_time, c, c == color)
        text(self.ramp_time, flong(left))
        import datetime
        self.ramp_time.set_opacity(0.45 if left <= 3 and datetime.datetime.now().microsecond > 500000 else 1)
        text(self.ramp_title, bt['title'] if not bt.get('artist') else bt['artist'] + ' – ' + bt['title'])
        self.ramp_bar.set_fraction(max(0, min(1, 1 - left / total)))

    # ── Playlist aktualisieren (Zeilen wiederverwenden) ──
    def render_playlist(self):
        items = self.full['playlist']
        vis(self.pl_empty, not items)
        by_id = {r.id: r for r in self.pl_rows}
        keep = {i['id'] for i in items}
        focus = self.get_focus()
        for r in list(self.pl_rows):
            if r.id not in keep:
                self.pl_list.remove(r)
                self.pl_rows.remove(r)
        for i, it in enumerate(items):
            r = by_id.get(it['id'])
            if r is None:
                r = PlRow(it['id'], self)
                self.pl_list.insert(r, i)
                self.pl_rows.insert(i, r)
                r.show_all()
            elif self.pl_rows.index(r) != i:
                had = r.is_selected()
                had_focus = focus is r
                self.pl_list.remove(r)
                self.pl_rows.remove(r)
                self.pl_list.insert(r, i)
                self.pl_rows.insert(i, r)
                if had:
                    self.pl_list.select_row(r)
                if had_focus:
                    r.grab_focus()
            self.fill_row(r, it, i)
        sig = '|'.join(x['id'] + ':' + x['rotationWarning'] for x in items if x.get('rotationWarning'))
        if sig != self.rotation_announcement:
            had = bool(self.rotation_announcement)
            self.rotation_announcement = sig
            count = sum(1 for x in items if x.get('rotationWarning'))
            if count or had:
                self.say('laut.fm: ' + str(count) + T(' Titel mit Warnungen in der Playlist. Alt+G liest den Prüfstatus und die Warnung des gewählten Titels. Strg+Umschalt+R öffnet alle Prüfdetails.') if count else T('laut.fm: Die bisherigen Playlist-Warnungen sind aufgehoben. Die Prüfung kann weiterhin unvollständig sein.'))
        if self.pending_focus >= 0:
            i = min(self.pending_focus, len(self.pl_rows) - 1)
            self.pending_focus = -1
            if i >= 0 and (focus is None or isinstance(focus, PlRow)):
                    self.pl_list.unselect_all()
                    self.pl_list.select_row(self.pl_rows[i])
                    self.pl_rows[i].grab_focus()
        self.update_schedule()

    def fill_row(self, r, it, i):
        t = it.get('t') or {}
        r.item = it
        state = it['state']
        length = t.get('air') if (t.get('air') or 0) > 0 else t.get('len', 0)
        if r.setv('num', i + 1):
            text(r.num, str(i + 1))
        if r.setv('title', t.get('title')):
            text(r.title, t.get('title') or '')
        if r.setv('artist', t.get('artist')):
            text(r.artist, t.get('artist') or '')
            vis(r.artist, bool(t.get('artist')))
        if r.setv('type', t.get('type')):
            text(r.type, '' if t.get('type') == 'music' else type_name(t.get('type')))
            cls(r.type, 'rf-pfl', t.get('type') != 'music')
        if r.setv('len', round(length or 0)):
            text(r.length, ftime(length or 0))
        mark = '»' if state == 'playing' else it.get('player') or ('!' if state == 'error' else '')
        if r.setv('mark', mark):
            text(r.mark, mark)
            cls(r.mark, 'rf-onair', state == 'error')
        dim = state in ('played', 'skipped')
        cls(r, 'dim', dim)
        conflict = bool(it.get('rotationWarning'))
        cls(r, 'conflict', conflict)
        text(r.warn, ('⚠' if conflict else '') + (' ■' if it.get('stopAfter') else '') + (' ⏏' if it.get('endStream') or it.get('endRecording') else ''))
        parts = [f"{i + 1}. {t.get('title') or ''}"]
        if t.get('artist'):
            parts.append(T('von ') + t['artist'])
        if t.get('type') != 'music':
            parts.append(type_name(t.get('type')))
        parts.append(fsay(length or 0))
        parts.append({'loaded': T('geladen auf Player ') + str(it.get('player')), 'playing': T('läuft'), 'played': T('gespielt'), 'skipped': T('übersprungen'), 'error': T('Fehler')}.get(state, ''))
        if it.get('stopAfter'):
            parts.append(T('Automation hält danach an'))
        if it.get('endStream'):
            parts.append(T('trennt beim Start den Stream'))
        if it.get('endRecording'):
            parts.append(T('beendet beim Start die Aufnahme'))
        if it.get('error'):
            parts.append(it['error'])
        if conflict:
            parts.append(T('laut.fm-Warnung: ') + it['rotationWarning'])
        if it.get('rotationNote'):
            parts.append(T('Prüfung unvollständig: ') + it['rotationNote'])
        speak = ', '.join(p for p in parts if p)
        if r.speak != speak:
            # ohne die laufend wechselnde Startzeit – sonst würde der Eintrag dauernd neu vorgelesen
            r.speak = speak
            acc(r, speak)
        help_ = (t.get('path') or '') + ((T(' Warnung: ') + it['rotationWarning']) if conflict else '') + ((T(' Prüfung unvollständig: ') + it['rotationNote']) if it.get('rotationNote') else '')
        if r.setv('help', help_):
            r.set_tooltip_text(help_ or None)

    def update_schedule(self):
        if not self.full:
            return
        sched = (self.tick or {}).get('schedule') or {}
        for r in self.pl_rows:
            it = r.item or {}
            if it.get('state') in ('played', 'skipped'):
                s = it.get('playedAt') or '' if it.get('state') == 'played' else ''
            else:
                s = sched.get(r.id, '')
            if r.setv('time', s):
                text(r.time, s)
        open_ = [i for i in self.full['playlist'] if i['state'] in ('pending', 'loaded')]
        info = ''
        if open_:
            total = sum((i.get('t') or {}).get('air', 0) for i in open_)
            info = f'{len(open_)} offen · {ftime(total)}'
            last = open_[-1]
            start = parse_clock(sched.get(last['id']))
            if start is not None:
                end = int(start + round((last.get('t') or {}).get('air', 0))) % 86400
                info += T(' · Ende ') + f'{end // 3600:02}:{end % 3600 // 60:02}:{end % 60:02}'
        text(self.pl_info, info)

    def render_rotation(self, t):
        active = t.get('lautfmActive')
        vis(self.rotation_info, active)
        if not active:
            return
        status = t.get('rotationStatus') or T('Verlauf wird geladen …')
        n = t.get('rotationConflicts') or 0
        s = 'laut.fm: ' + str(n) + T(' Warnung(en)') if n > 0 else T('laut.fm: Abruf fehlgeschlagen') if T('fehlgeschlagen') in status else T('laut.fm: keine Songdaten') if T('keine auswertbaren') in status else T('laut.fm: Station fehlt') if T('bitte den Stationsnamen') in status else status
        text(self.rotation_info, s)
        self.rotation_info.set_tooltip_text(T('Automatische Prüfung: ') + status)
        cls(self.rotation_info, 'rf-onair', n > 0)

    # ── Aktionen ──
    def selected_rows(self):
        rows = [r for r in self.pl_list.get_selected_rows() if isinstance(r, PlRow)]
        return sorted(rows, key=lambda r: self.pl_rows.index(r))

    def current_row(self):
        f = self.get_focus()
        if isinstance(f, PlRow):
            return f
        sel = self.selected_rows()
        return sel[0] if sel else None

    def cue(self, r):
        if isinstance(r, PlRow):
            self.send(type='playlist.cue', id=r.id)
            self.say(T('Wird als Nächstes geladen'))

    def pl_press(self, ev, e, row):
        if e.button == 1 and e.type == Gdk.EventType._2BUTTON_PRESS:
            # Doppelklick öffnet den Cue-Editor; „als Nächstes laden“ bleibt auf der Eingabetaste
            dialogs.CueEditor.show(self, row.item)
            return True
        if e.button == 3:
            if not row.is_selected():
                self.pl_list.unselect_all()
                self.pl_list.select_row(row)
            row.grab_focus()
            self.playlist_menu(e)
            return True
        return False

    def clear_playlist(self):
        if not kit.ask(self, T('Die ganze Playlist leeren und laufende Playlist-Titel stoppen? Nicht gespeicherte Einträge werden entfernt.'), warn=True):
            return
        self.send(type='playlist.clear', keepPlaying=False)

    def remove_selected(self):
        ids = [r.id for r in self.selected_rows()]
        r = self.current_row()
        if not ids and r:
            ids = [r.id]
        if not ids:
            return
        idx = min(i for i, x in enumerate(self.pl_rows) if x.id in ids)
        self.send(type='playlist.remove', ids=ids)
        self.say(T('Eintrag entfernt') if len(ids) == 1 else str(len(ids)) + T(' Einträge entfernt'))
        self.pending_focus = idx

    def move_row(self, r, to):
        if to < 0 or to >= len(self.pl_rows):
            return
        self.send(type='playlist.move', id=r.id, index=to)
        self.say(T('Verschoben auf Position ') + str(to + 1))

    def playlist_keys(self, _, e):
        ctrl = bool(e.state & Gdk.ModifierType.CONTROL_MASK)
        shift = bool(e.state & Gdk.ModifierType.SHIFT_MASK)
        k = e.keyval
        r = self.current_row()
        # Leere Playlist: Pfeiltasten und Co. bleiben hier und sagen nur „Liste leer“, statt in die Menüs zu springen
        if not self.pl_rows and not ctrl and not shift and k in (Gdk.KEY_Up, Gdk.KEY_KP_Up, Gdk.KEY_Down, Gdk.KEY_KP_Down, Gdk.KEY_Home, Gdk.KEY_End, Gdk.KEY_Page_Up, Gdk.KEY_Page_Down):
            self.say(T('Liste leer'), True)
            return True
        if k in (Gdk.KEY_Up, Gdk.KEY_KP_Up) and ctrl and r:
            self.move_row(r, self.pl_rows.index(r) - 1)
            return True
        if k in (Gdk.KEY_Down, Gdk.KEY_KP_Down) and ctrl and r:
            self.move_row(r, self.pl_rows.index(r) + 1)
            return True
        if k in (Gdk.KEY_Return, Gdk.KEY_KP_Enter) and r and not ctrl:
            self.cue(r)
            return True
        if k == Gdk.KEY_F2 and (r or (ctrl and shift)):
            if (ctrl and shift) or len(self.selected_rows()) > 1:
                self.open_production()
            else:
                dialogs.CueEditor.show(self, r.item)
            return True
        if k == Gdk.KEY_Delete:
            self.remove_selected()
            return True
        if k in (Gdk.KEY_a, Gdk.KEY_A) and ctrl:
            self.pl_list.select_all()
            self.say(T('Alle ausgewählt'))
            return True
        if k == Gdk.KEY_Menu or (k == Gdk.KEY_F10 and shift):
            self.playlist_menu(None)
            return True
        return False

    def open_production(self):
        ids = [r.id for r in self.selected_rows()]
        studio.Studio.show(self, ids)

    def playlist_menu(self, event):
        r = self.current_row()
        widget = r or self.pl_list
        if r is None:
            popup([(T('Dateien hinzufügen …'), self.add_files_dialog),
                   (T('Soundpaket anlegen …'), self.package_dialog),
                   (T('Playlist öffnen …'), lambda: self.playlist_open(False), T('Strg+O')),
                   (T('Playlist anhängen …'), lambda: self.playlist_open(True)), None,
                   (T('Gespielte entfernen'), lambda: self.send(type='playlist.removePlayed')),
                   (T('Alle Titel wieder einplanen'), lambda: self.send(type='playlist.replan')),
                   (T('Playlist leeren'), self.clear_playlist, T('Umschalt+L'))], widget, event)
            return True
        it = r.item
        ids = [x.id for x in self.selected_rows()] or [r.id]
        idx = self.pl_rows.index(r)
        items = [(T('Als Nächstes laden'), lambda: self.cue(r), T('Eingabe')),
                 (T('Auswahl gemeinsam bearbeiten / ins Sendungs-Studio …') if len(ids) > 1 else T('Sendungs-Studio …'), self.open_production, T('Strg+Umschalt+F2')),
                 (T('Cue-Punkte und Titel bearbeiten …'), lambda: dialogs.CueEditor.show(self, it), T('F2 (ein Titel)')),
                 (T('In O-Töne aufteilen …'), lambda: otone.SoundBites.show(self, it), T('Strg+Umschalt+O')),
                 (T('Stopp-Markierung entfernen') if it.get('stopAfter') else T('Automation danach anhalten'), lambda: self.send(type='playlist.stopAfter', id=r.id)),
                 (T('Stream beim Start nicht mehr trennen') if it.get('endStream') else T('Beim Start dieses Titels den Stream trennen'), lambda: self.send(type='playlist.itemAction', id=r.id, action='stream')),
                 (T('Aufnahme beim Start nicht mehr beenden') if it.get('endRecording') else T('Beim Start dieses Titels die Aufnahme beenden'), lambda: self.send(type='playlist.itemAction', id=r.id, action='record'))]
        if it['state'] in ('played', 'skipped', 'error'):
            items.append((T('Erneut einplanen'), lambda: self.send(type='playlist.reset', id=r.id)))
        items += [None, (T('Nach oben schieben'), lambda: self.move_row(r, idx - 1), T('Strg+Pfeil hoch')),
                  (T('Nach unten schieben'), lambda: self.move_row(r, idx + 1), T('Strg+Pfeil runter')),
                  (T('Auf eine Cart-Taste legen …'), lambda: dialogs.AskCart.show(self, None, lambda page, index: self.send(type='cart.assign', page=page, index=index, paths=[it['t']['path']], cues=[[it['t'].get('cueIn') or 0, it['t'].get('cueOut') or -1]]))), None,
                  (str(len(ids)) + T(' Einträge entfernen') if len(ids) > 1 else T('Entfernen'), self.remove_selected, T('Entf'))]
        popup(items, widget, event)
        return True

    def next_insert_index(self):
        for i, x in enumerate((self.full or {}).get('playlist', [])):
            # „Als Nächstes“: auch vor einen bereits geladenen Titel – der wird dann zurückgestellt
            if x['state'] in ('pending', 'loaded'):
                return i
        return -1

    # ── Dateien ──
    def add_files_dialog(self):
        files = kit.choose(self, T('Titel hinzufügen'), multiple=True, filters=kit.AUDIO_FILTER)
        if files:
            self.send(type='playlist.add', paths=kit.expand_files(files), index=-1)

    def package_dialog(self):
        """Soundpaket: für jeden Sender nacheinander eine Datei wählen (alle gleich lang)."""
        senders = (self.tick or {}).get('streams') or []
        if len(senders) < 2:
            self.say(T('Für ein Soundpaket müssen mindestens zwei Sender (Streams) eingerichtet sein.'), urgent=True)
            return
        files = {}
        for s in senders:
            f = kit.choose(self, T('Soundpaket: Datei für ') + s['name'], filters=kit.AUDIO_FILTER)
            if not f:
                return
            files[s['id']] = f[0]
        self.send(type='package.new', map=files, index=-1)

    def playlist_open(self, append):
        f = kit.choose(self, T('Playlist öffnen'), filters=[(T('Playlisten'), ['*.m3u', '*.m3u8']), (T('Alle Dateien'), ['*'])])
        if f:
            self.send(type='playlist.open', path=f[0], mode='append' if append else None)

    def playlist_save(self):
        import datetime
        f = kit.choose(self, T('Playlist speichern'), save=True, filters=[('Playlist (*.m3u8)', ['*.m3u8'])], name='Playlist ' + datetime.datetime.now().strftime('%Y-%m-%d %H%M') + '.m3u8')
        if f:
            self.send(type='playlist.save', path=f[0] if f[0].lower().endswith(('.m3u8', '.m3u')) else f[0] + '.m3u8')

    # ══════════════ Ziehen und Ablegen ══════════════
    def drag_source(self, widget, kind, get_data):
        targets = [ENTRIES[TARGETS[kind] - 1]]
        if kind == 'lib':
            targets.append(ENTRIES[3])
        widget.drag_source_set(Gdk.ModifierType.BUTTON1_MASK, targets, Gdk.DragAction.COPY | Gdk.DragAction.MOVE)

        def get(w, ctx, sel, info, t):
            data = get_data()
            if data is None:
                return
            if info == 4:
                paths = data if isinstance(data, list) else []
                sel.set_uris(['file://' + urllib.parse.quote(p) for p in paths])
            else:
                sel.set(sel.get_target(), 8, json.dumps(data).encode())
        widget.connect('drag-data-get', get)

    def drop_target(self, widget, callback, allow=('pl', 'lib', 'cart', 'files'), mark=False):
        entries = [ENTRIES[TARGETS[k] - 1] for k in allow]
        widget.drag_dest_set(Gtk.DestDefaults.ALL, entries, Gdk.DragAction.COPY | Gdk.DragAction.MOVE)

        def received(w, ctx, x, y, sel, info, t):
            kind = KIND.get(info)
            try:
                if kind == 'files':
                    data = [urllib.parse.unquote(urllib.parse.urlparse(u).path) for u in sel.get_uris() if u.startswith('file://')]
                else:
                    data = json.loads(sel.get_data().decode())
            except (ValueError, AttributeError):
                return
            self.clear_drop_mark()
            callback(kind, data, y)
        widget.connect('drag-data-received', received)
        if mark:
            widget.connect('drag-motion', self.mark_drop)
            widget.connect('drag-leave', lambda *_: self.clear_drop_mark())

    def mark_drop(self, w, ctx, x, y, t):
        row = self.pl_list.get_row_at_y(y)
        if row is not getattr(self, '_drop_row', None):
            self.clear_drop_mark()
            self._drop_row = row
            if row:
                cls(row, 'drop')
        # am Rand scrollen
        adj = self.pl_scroll.get_vadjustment()
        vy = y - adj.get_value()
        if vy < 30:
            adj.set_value(adj.get_value() - 12)
        elif vy > self.pl_scroll.get_allocated_height() - 30:
            adj.set_value(adj.get_value() + 12)
        return False

    def clear_drop_mark(self):
        r = getattr(self, '_drop_row', None)
        if r is not None:
            cls(r, 'drop', False)
        self._drop_row = None

    def pl_drop(self, kind, data, y):
        row = self.pl_list.get_row_at_y(y)
        index = self.pl_rows.index(row) if isinstance(row, PlRow) else -1
        self.drop_on_playlist(kind, data, index)

    def drop_on_playlist(self, kind, data, index):
        if kind == 'pl':
            to = len(self.pl_rows) if index < 0 else index
            fr = next((i for i, r in enumerate(self.pl_rows) if r.id == data), -1)
            if fr < 0:
                return
            if fr < to:
                to -= 1
            if fr != to:
                self.send(type='playlist.move', id=data, index=to)
        elif kind == 'lib':
            self.send(type='playlist.add', paths=data, index=index)
        elif kind == 'cart':
            pages = (self.full or {}).get('cartPages', [])
            try:
                s = pages[data[0]]['slots'][data[1]]
            except (IndexError, KeyError, TypeError):
                s = None
            if s:
                self.send(type='playlist.add', paths=[s['path']], index=index)
        elif kind == 'files':
            files = kit.expand_files(data)
            if files:
                self.send(type='playlist.add', paths=files, index=index)
