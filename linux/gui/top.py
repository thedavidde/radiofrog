"""Kopfleiste: Menü (Datei, Live, Ansicht, Hilfe), On Air, Automation/Assist, Weiter, Talkover, Werbung,
Nachrichten, Streams, Aufnahme, MIDI und Uhr."""
import datetime
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, Toggle, tip, menu_item, popup, ftime, fsay
import dialogs, settings as settings_ui, frogmix, listeners, musicdb


class TopMixin:

    def build_top(self):
        g = Gtk.Box(spacing=6)
        g.set_margin_start(10)
        g.set_margin_end(10)
        g.set_margin_top(4)
        g.set_margin_bottom(4)
        acc(g, T('Sendestatus'), role=Atk.Role.PANEL)
        self.menubar = self.build_menu()
        g.pack_start(self.menubar, False, False, 0)
        self.onair = lbl('ON AIR', 'rf-onairbox')
        self.onair.set_tooltip_text(T('Leuchtet, sobald ein Mikrofon offen ist'))
        acc(self.onair, T('On Air: aus'))
        g.pack_start(self.onair, False, False, 8)
        # Stille-Alarm: rot, solange auf Sendung nichts zu hören ist (Ansage kommt zusätzlich als Fehlermeldung)
        self.silence_lbl = lbl('', 'rf-onairbox on')
        self.silence_lbl.set_no_show_all(True)
        g.pack_start(self.silence_lbl, False, False, 0)
        seg = Gtk.Box()
        cls(seg, 'linked')
        acc(seg, T('Betriebsart'), role=Atk.Role.PANEL)
        self.auto_btn = Toggle('Automation', 'Automation', T('Automation (F5): Titel laufen von selbst nacheinander'), lambda: self.cmd('AUTOMATION 1 ON'), 'F5')
        self.assist_btn = Toggle('Assist', 'Assist', T('Assist: Du startest jeden Titel selbst'), lambda: self.cmd('AUTOMATION 1 OFF'))
        seg.pack_start(self.auto_btn, False, False, 0)
        seg.pack_start(self.assist_btn, False, False, 0)
        # Knöpfe brechen bei schmalen Bildschirmen in eine zweite Zeile um, statt rechts abgeschnitten zu werden
        flow = kit.Flow(per_line=12, spacing=6)
        flow.set_valign(Gtk.Align.CENTER)
        g.pack_start(flow, True, True, 0)
        flow.add(seg)
        self.next_btn = btn('⏭ ' + T('Weiter'), T('Weiter'), T('Nächsten Titel starten, laufenden ausblenden (Leertaste)'), lambda: self.cmd('PLAYLIST 1 NEXT'), T('Leertaste'))
        self.autonext_btn = Toggle(T('Auto-Weiter'), T('Auto-Weiter'), T('Nach dem laufenden Titel startet einmal der nächste – ohne Automation (Umschalt+F5)'), lambda: self.cmd('AUTONEXT ON/OFF'), T('Umschalt+F5'))
        self.talk_btn = Toggle('Talkover', 'Talkover', T('Musik absenken (F6)'), lambda: self.cmd('TALKOVER ON/OFF'), 'F6')
        self.ad_btn = btn(T('Werbung'), T('Werbung'), T('laut.fm-Werbung auslösen (Werbe-Trigger)'), self.ad_click)
        self.news_btn = btn(T('Nachrichten'), T('Nachrichten'), T('laut.fm-Nachrichten einplanen'), self.news_click)
        self.mon_btn = Toggle('🔊 ' + T('Mithören'), T('Mithören an'), T('Lautsprecher/Kopfhörer stumm schalten – Stream und Aufnahme laufen weiter'), lambda: self.cmd('MONITOR ON/OFF'))
        for b in (self.next_btn, self.autonext_btn, self.talk_btn, self.mon_btn, self.ad_btn, self.news_btn):
            flow.add(b)
        self.clock = kit.quiet(lbl('00:00:00', 'rf-clock rf-mono'))
        g.pack_end(self.clock, False, False, 8)
        self.midi_chip = btn('MIDI', T('MIDI-Controller'), T('MIDI-Controller'), lambda: settings_ui.open(self, 'midi'))
        g.pack_end(self.midi_chip, False, False, 0)
        self.rec_btn = Toggle('⏺ REC', T('Aufnahme starten'), T('Sendung mitschneiden'), lambda: self.cmd('RECORD ON/OFF'))
        g.pack_end(self.rec_btn, False, False, 0)
        self.stream_chips = Gtk.Box(spacing=4)
        acc(self.stream_chips, 'Streams', role=Atk.Role.PANEL)
        g.pack_end(self.stream_chips, False, False, 0)
        for w in (self.menubar, self.onair, self.silence_lbl, self.stream_chips, self.rec_btn, self.midi_chip, self.clock):
            w.set_valign(Gtk.Align.CENTER)
        self.chip_ids = None
        return g

    # ── Menüleiste (F10, Alt+D/L/A/H) ──
    def build_menu(self):
        bar = Gtk.MenuBar()
        acc(bar, T('Menüleiste'))
        self.lautfm_items = []

        def top(label, items):
            mi = Gtk.MenuItem.new_with_mnemonic(label)
            sub = Gtk.Menu()
            for it in items:
                sub.append(it if isinstance(it, Gtk.MenuItem) else Gtk.SeparatorMenuItem())
            mi.set_submenu(sub)
            return mi

        def I(label, action, accel=None):
            mi = menu_item(label, action, accel)
            if 'laut.fm' in label or 'Nachrichten' in label or 'Werbung' in label:
                self.lautfm_items.append(mi)
            return mi
        S = None
        # Zugriffstasten wie unter Windows: nicht Alt+1/2/R/N/E/M/S/V/W/U/P/C/B/X/G (Vorlesen und Springen)
        bar.append(top(T('_Datei'), [
            I(T('Sendung füllen …'), lambda: dialogs.FillDialog.show(self), T('Strg+L')),
            I(T('Musikdatenbank …'), lambda: musicdb.MusicDb.show(self), T('Strg+Umschalt+M')),
            I(T('Dateien zur Playlist …'), self.add_files_dialog),
            I(T('Playlist öffnen …'), lambda: self.playlist_open(False), T('Strg+O')),
            I(T('Playlist anhängen …'), lambda: self.playlist_open(True)),
            I(T('Playlist speichern …'), self.playlist_save, T('Strg+S')), S,
            I(T('Cartwall laden …'), self.cartset_open),
            I(T('Cartwall speichern …'), self.cartset_save), S,
            I(T('Aufnahmen-Ordner öffnen'), lambda: self.send(type='record.open')),
            I(T('Sendeprotokoll-Ordner öffnen'), lambda: self.send(type='log.open')), S,
            I(T('Systemsteuerung …'), lambda: settings_ui.open(self, None), T('Strg+,')),
            I(T('VST3-Plugins …'), lambda: kit.message(self, T('VST3-Plugins gibt es in dieser Beta nur unter Windows. Unter Linux bleibt die Sendesumme ohne Plugins; der eingebaute Begrenzer und die Pegelautomatik arbeiten wie gewohnt.')), T('Strg+Umschalt+F12')), S,
            I(T('Beenden'), lambda: self.send(type='app.exit'), T('Strg+Q')),
        ]))
        self.streams_menu = Gtk.Menu()
        streams = Gtk.MenuItem.new_with_mnemonic('S_treams')
        streams.set_submenu(self.streams_menu)
        streams.connect('activate', lambda *_: self.fill_stream_menu())
        news = top(T('Nachrichten'), [
            I(T('Nachrichten + Wetter als Nächstes'), lambda: self.cmd('NEWS 1 NEXT')),
            I(T('Nachrichten + Wetter sofort'), lambda: self.cmd('NEWS 1 NOW')),
            I(T('Nur Nachrichten als Nächstes'), lambda: self.cmd('NEWS 2 NEXT')),
            I(T('Nur Wetter als Nächstes'), lambda: self.cmd('NEWS 3 NEXT')), S,
            I(T('laut.fm-Einstellungen …'), lambda: settings_ui.open(self, 'lautfm'))])
        self.lautfm_items.append(news)
        bar.append(top('_Live', [
            I(T('Weiter (nächster Titel)'), lambda: self.cmd('PLAYLIST 1 NEXT'), T('Leertaste')),
            I(T('Automation an/aus'), lambda: self.cmd('AUTOMATION 1 ON/OFF'), 'F5'),
            I(T('Auto-Weiter (einmal den nächsten Titel automatisch)'), lambda: self.cmd('AUTONEXT ON/OFF'), T('Umschalt+F5')),
            I(T('Talkover an/aus'), lambda: self.cmd('TALKOVER ON/OFF'), 'F6'),
            I(T('Mithören an/aus (Stream läuft weiter)'), lambda: self.cmd('MONITOR ON/OFF')),
            I(T('Musik für den Gast an/aus (zweiter Abhörausgang, z. B. Discord)'), lambda: self.cmd('GUESTMUSIC ON/OFF')),
            I(T('Hörerstatistik …'), lambda: listeners.Listeners.show(self)),
            I(T('Hörerzahl vorlesen'), lambda: self.cmd('LISTENERS'), T('Strg+Umschalt+H')),
            I(T('Hörer-Überwachung an/aus'), lambda: self.cmd('LISTENERS WATCH ON/OFF')),
            I(T('APC-Farbmodus an/aus'), lambda: self.cmd('APC COLORMODE ON/OFF'), T('Shift + Taste rechts 8 am APC')),
            I(T('Alle Mikrofone aus'), lambda: self.cmd('MIC ALL OFF')),
            I(T('Alle Carts ausblenden'), lambda: self.cmd('CARTWALL FADEOUT ALL'), 'Esc'), S,
            I(T('Werbung auslösen'), self.ad_click), news, S,
            I(T('Aufnahme an/aus'), lambda: self.cmd('RECORD ON/OFF')), streams]))
        self.mi_simple = menu_item(T('Einfache Ansicht'), None, T('Strg+Umschalt+E'), check=True)
        self.mi_simple.connect('toggled', lambda w: None if self._menu_sync else self.set_view(not self.simple))
        self.mi_mixer = menu_item(T('Mischpult anzeigen'), None, check=True)
        self.mi_third = menu_item(T('Dritter Player (C)'), None, T('Strg+Umschalt+3'), check=True)
        self.mi_third.connect('toggled', lambda w: None if self._menu_sync else self.send(type='ui.prefs', thirdPlayer=not self.three_players))
        self.mi_parts = []
        for label, key in ((T('Sendepegel'), 'showMixLevel'), (T('Status (Stream und Aufnahme)'), 'showMixStatus'), (T('Talkover-Hinweis'), 'showMixDuck'), (T('Knopf „Mischpult ausblenden“'), 'showMixHide')):
            mi = menu_item(label, None, check=True)
            mi.connect('toggled', lambda w, k=key: None if self._menu_sync else self.send(type='ui.prefs', **{k: not (self.full or {}).get('settings', {}).get(k, True)}))
            self.mi_parts.append((mi, key))
        self.mi_faders = menu_item(T('Regler an den Cart-Tasten'), None, check=True)
        self.mi_ramp = menu_item(T('Intro-Countdown über der Playlist'), None, check=True)
        self.mi_notes = menu_item(T('Notizen anzeigen'), None, T('Strg+Umschalt+N'), check=True)
        self.mi_mixer.connect('toggled', lambda w: None if self._menu_sync else self.send(type='app.toggleMixer'))
        self.mi_faders.connect('toggled', lambda w: None if self._menu_sync else self.show_cart_faders(not self.cart_faders_on, True))
        self.mi_ramp.connect('toggled', lambda w: None if self._menu_sync else self.send(type='ui.prefs', showRamp=not ((self.full or {}).get('settings', {}).get('showRamp', True))))
        self.mi_notes.connect('toggled', lambda w: None if self._menu_sync else self.toggle_notes())
        self._menu_sync = False
        view = top(T('_Ansicht'), [self.mi_simple, self.mi_mixer, top(T('Mischpult-Anzeigen'), [m for m, _ in self.mi_parts]), self.mi_third, self.mi_faders, self.mi_ramp, self.mi_notes,
            I(T('Fenster anpassen …'), lambda: self.edit_layout(), T('Strg+Umschalt+L')),
            I(T('Encoder-Status'), lambda: (self.tabs.set_current_page(3), self.tabs.grab_focus())), S,
            I(T('Größer'), lambda: self.set_zoom(self.zoom + 0.1, True), T('Strg+Plus')),
            I(T('Kleiner'), lambda: self.set_zoom(self.zoom - 0.1, True), T('Strg+Minus')),
            I(T('Normale Größe'), lambda: self.set_zoom(1, True), T('Strg+0')), S,
            top(T('Farbschema'), [I(T('Wie das System'), lambda: self.send(type='app.theme', mode='system')),
                                  I(T('Dunkel'), lambda: self.send(type='app.theme', mode='dark')),
                                  I(T('Hell'), lambda: self.send(type='app.theme', mode='light')),
                                  I(T('Dunkel, hoher Kontrast'), lambda: self.send(type='app.theme', mode='darkHc')),
                                  I(T('Hell, hoher Kontrast'), lambda: self.send(type='app.theme', mode='lightHc'))])])
        view.connect('activate', lambda *_: self.sync_view_menu())
        bar.append(view)
        bar.append(top(T('_Hilfe'), [
            I(T('Tastaturbedienung und Vorlesen'), lambda: dialogs.KeyHelp.show(self), T('Strg+F1')),
            I(T('Einführung'), lambda: dialogs.Tour.show(self)),
            I(T('Automatische laut.fm-Warnungen …'), lambda: dialogs.Rotation.show(self)),
            I(T('Nach Updates suchen …'), lambda: settings_ui.open(self, 'about')),
            I(T('Über Radiofrog'), lambda: settings_ui.open(self, 'about'))]))
        return bar

    def toggle_notes(self, force_show=False):
        on = True if force_show else not ((self.full or {}).get('settings', {}).get('showNotes', True))
        self.send(type='ui.prefs', showNotes=on)
        if on:
            def focus():
                self.notes_page.set_visible(True)
                self.tabs.set_current_page(self.tabs.page_num(self.notes_page))
                self.notes_view.grab_focus()
                return False
            GLib.timeout_add(150, focus)

    def sync_view_menu(self):
        s = (self.full or {}).get('settings', {})
        self._menu_sync = True
        self.mi_simple.set_active(self.simple)
        self.mi_mixer.set_active(s.get('showMixer', True))
        self.mi_third.set_active(getattr(self, 'three_players', False))
        for mi, key in self.mi_parts:
            mi.set_active(s.get(key, True))
        self.mi_faders.set_active(self.cart_faders_on)
        self.mi_ramp.set_active(s.get('showRamp', True))
        self.mi_notes.set_active(s.get('showNotes', True))
        self._menu_sync = False

    def fill_stream_menu(self):
        for c in self.streams_menu.get_children():
            self.streams_menu.remove(c)
        lst = (self.tick or {}).get('streams') or []
        if not lst:
            self.streams_menu.append(menu_item(T('Stream einrichten …'), lambda: settings_ui.open(self, 'stream')))
        for s in lst:
            sid = s['id']
            label = s['name'] + (T(' trennen') if s.get('status') == 'online' else ' (' + s.get('status', '') + ')' + T(' trennen') if s.get('running') else T(' verbinden'))
            self.streams_menu.append(menu_item(label, lambda i=sid: self.stream_toggle(i)))
        self.streams_menu.show_all()

    def news_click(self):
        t = self.tick or {}
        if not t.get('news', {}).get('configured'):
            settings_ui.open(self, 'lautfm')
            return
        popup([(T('Nachrichten + Wetter als Nächstes'), lambda: self.cmd('NEWS 1 NEXT')),
               (T('Nachrichten + Wetter sofort'), lambda: self.cmd('NEWS 1 NOW')), None,
               (T('Nur Nachrichten als Nächstes'), lambda: self.cmd('NEWS 2 NEXT')),
               (T('Nur Wetter als Nächstes'), lambda: self.cmd('NEWS 3 NEXT')), None,
               (T('laut.fm-Einstellungen …'), lambda: settings_ui.open(self, 'lautfm'))], self.news_btn)

    def ad_click(self):
        a = (self.tick or {}).get('ad') or {}
        if a.get('state') == 'blocked':
            self.toast(F('Zu früh: zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter {0}).', a.get('last')), 'warn')
            return
        if a.get('state') == 'done' and not kit.ask(self, T('Werbung lief in dieser halben Stunde schon. Trotzdem noch einmal auslösen?')):
            return
        self.cmd('ADBREAK')

    def stream_toggle(self, sid):
        s = next((x for x in (self.tick or {}).get('streams', []) if x['id'] == sid), None)
        if s and s.get('running') and s.get('status') == 'online' and not kit.ask(self, F('Stream „{0}“ wirklich beenden?', s['name']), warn=True):
            return
        self.send(type='stream.toggle', id=sid)

    def render_top(self, t):
        text(self.clock, t.get('now', ''))
        on = t.get('onAir')
        cls(self.onair, 'on', on)
        acc(self.onair, T('On Air: Mikrofon offen') if on else T('On Air: aus'))
        self.auto_btn.show_state(t.get('automation'))
        self.assist_btn.show_state(not t.get('automation'))
        self.talk_btn.show_state(t.get('talkover'))
        self.autonext_btn.show_state(t.get('autoNext'))
        acc(self.autonext_btn, T('Auto-Weiter an: nach diesem Titel startet einmal der nächste') if t.get('autoNext') else T('Auto-Weiter'))
        sil = t.get('silence') or 0
        vis(self.silence_lbl, sil > 0)
        if sil > 0:
            text(self.silence_lbl, F('STILLE {0} s', sil))
            acc(self.silence_lbl, F('Stille auf Sendung seit {0} Sekunden', sil))
        mute = bool(t.get('monitorMute'))
        self.mon_btn.show_state(mute)
        label = '🔇 ' + T('Mithören aus') if mute else '🔊 ' + T('Mithören')
        if self.mon_btn.get_label() != label:
            self.mon_btn.set_label(label)
        acc(self.mon_btn, T('Mithören aus, Stream läuft weiter. Einschalten') if mute else T('Mithören an'))
        rec = t.get('rec') or {}
        self.rec_btn.show_state(rec.get('on'))
        label = '⏺ REC ' + ftime(rec.get('secs', 0), False) if rec.get('on') else '⏺ REC'
        if self.rec_btn.get_label() != label:
            self.rec_btn.set_label(label)
        acc(self.rec_btn, T('Aufnahme läuft, beenden') if rec.get('on') else T('Aufnahme starten'))
        tip(self.rec_btn, T('Aufnahme läuft: ') + str(rec.get('file')) if rec.get('on') else T('Aufnahme-Fehler: ') + rec['error'] if rec.get('error') else T('Sendung mitschneiden'))
        cls(self.rec_btn, 'rf-onair', bool(rec.get('on')))

        streams = t.get('streams') or []
        ids = '|'.join(s['id'] + s['name'] for s in streams)
        if ids != self.chip_ids:
            self.chip_ids = ids
            for c in self.stream_chips.get_children():
                self.stream_chips.remove(c)
            if not streams:
                self.stream_chips.pack_start(btn(T('Kein Stream'), T('Kein Stream eingerichtet. Einrichten'), T('Stream einrichten'), lambda: settings_ui.open(self, 'stream')), False, False, 0)
            for s in streams:
                b = btn(s['name'], s['name'], '', lambda i=s['id']: self.stream_toggle(i))
                b.sid = s['id']
                self.stream_chips.pack_start(b, False, False, 0)
            self.stream_chips.show_all()
        for b in self.stream_chips.get_children():
            s = next((x for x in streams if x['id'] == getattr(b, 'sid', None)), None)
            if not s:
                continue
            online = s.get('status') == 'online'
            label = ('● ' + s['name'] + ' · ' + str(s.get('kbps')) + 'k') if online else (s['name'] + ' · ' + s.get('status', '')) if s.get('running') else s['name']
            if b.get_label() != label:
                b.set_label(label)
            cls(b, 'rf-go', online)
            cls(b, 'rf-onair', bool(s.get('running') and s.get('error') and not online))
            cls(b, 'rf-pfl', bool(s.get('running') and not s.get('error') and not online))
            acc(b, 'Stream ' + s['name'] + ': ' + (T('verbunden, klicken zum Beenden') if online else (s.get('status', '') + (T(', Fehler ') + s['error'] if s.get('error') else '') + T(', klicken zum Beenden')) if s.get('running') else T('aus, klicken zum Verbinden')))
            tip(b, F('Sendet seit {0} ({1} {2} kbit/s, {3} MB). Klicken zum Beenden.', s.get('since'), (s.get('format') or '').upper(), s.get('kbps'), (s.get('kb') or 0) // 1024) if online else (T('Fehler: ') + s['error'] + '. ' if s.get('error') else '') + (T('Klicken zum Beenden.') if s.get('running') else T('Klicken zum Verbinden.')))

        midi = t.get('midi') or {}
        color = midi.get('colorMode')
        label = F('Farbmodus: {0}', color) if color else 'MIDI' if midi.get('connected') else T('MIDI aus')
        if self.midi_chip.get_label() != label:
            self.midi_chip.set_label(label)
        cls(self.midi_chip, 'rf-go', bool(midi.get('connected')) and not color)
        cls(self.midi_chip, 'rf-pfl', bool(color))
        tip(self.midi_chip, midi.get('status'))
        acc(self.midi_chip, F('APC-Farbmodus an, Pinsel {0}. Einstellungen öffnen', color) if color else T('MIDI-Controller: ') + (midi.get('status') if midi.get('connected') else T('nicht verbunden')) + T('. Einstellungen öffnen'))

        active = t.get('lautfmActive')
        for mi in self.lautfm_items:
            vis(mi, active)
        self.render_ad(t)
        vis(self.ad_btn, active and (t.get('ad') or {}).get('enabled') and not self.simple)
        vis(self.news_btn, active and not self.simple)
        news = t.get('news') or {}
        kinds = ['', 'Nachrichten + Wetter', 'Nachrichten', 'Wetter']
        tip(self.news_btn, ('laut.fm-' + kinds[max(0, min(3, news.get('kind', 1)))] + ' einplanen' + (' · ' + news['status'] if news.get('status') else '')) if news.get('configured') else T('laut.fm-Nachrichten einrichten (Station + API-Schlüssel)'))
        label = T('Nachrichten …') if news.get('loading') else T('Nachrichten')
        if self.news_btn.get_label() != label:
            self.news_btn.set_label(label)
        vis(self.cart_mode, (t.get('carts') or {}).get('mode') == 'pfl')

    def render_ad(self, t):
        a = t.get('ad') or {}
        if not a.get('enabled'):
            return
        st = a.get('state')

        def until(s):
            return (datetime.datetime.now() + datetime.timedelta(seconds=s or 0)).strftime('%H:%M')
        mm = lambda s: ftime(max(0, s or 0))
        txt = {'allowed': T('Werbung · bis ') + until(a.get('remain')), 'due': T('Werbung fällig · ') + mm(a.get('remain')),
               'urgent': T('Werbung jetzt! ') + mm(a.get('remain')), 'armed': T('Werbung vorgemerkt'),
               'done': T('Werbung erledigt · ') + str(a.get('last')), 'blocked': T('Werbung ab ') + until(a.get('allowedIn'))}.get(st, T('Werbung'))
        if self.ad_btn.get_label() != txt:
            self.ad_btn.set_label(txt)
        tp = {'off': T('Nicht live – Werbung zählt nur, wenn ein Stream verbunden ist. Klick löst trotzdem aus.'),
              'allowed': T('Werbe-Trigger möglich. laut.fm verlangt einen pro halber Stunde (mindestens 15 Minuten Abstand). Klick löst jetzt aus.'),
              'due': T('Werbung in dieser halben Stunde noch offen.') + (T(' Radiofrog merkt sie für den nächsten Titelwechsel vor.') if a.get('auto') else '') + T(' Klick löst jetzt aus.'),
              'urgent': T('Nur noch wenige Minuten in dieser halben Stunde – jetzt Werbung auslösen!'),
              'armed': T('Bei laut.fm für den nächsten Titelwechsel vorgemerkt. Klick löst sofort aus.'),
              'done': F('Werbung in dieser halben Stunde gelaufen ({0}).', a.get('last')),
              'blocked': F('Zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter: {0}).', a.get('last'))}.get(st, '')
        if a.get('missed'):
            tp += ' Heute verpasst: ' + str(a['missed']) + '.'
        tip(self.ad_btn, tp)
        # Name nur mit Zustand, ohne Sekunden – sonst liest der Screenreader den Knopf dauernd neu vor
        name = {'due': T('Werbung fällig'), 'urgent': T('Werbung jetzt senden'), 'done': T('Werbung erledigt um ') + str(a.get('last')),
                'armed': T('Werbung vorgemerkt'), 'blocked': T('Werbung gesperrt bis ') + until(a.get('allowedIn'))}.get(st, T('Werbung auslösen'))
        acc(self.ad_btn, name, tp)
        cls(self.ad_btn, 'rf-onair', st == 'urgent')
        cls(self.ad_btn, 'rf-pfl', st in ('due', 'armed'))
        cls(self.ad_btn, 'rf-go', st == 'done')
