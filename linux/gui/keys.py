"""Tastatur wie unter Windows: Sendungstasten aus den Einstellungen, Alt+Taste liest vor oder springt, F6 wechselt
Bereiche, Strg-Kürzel. Dazu die Ansagen bei Zustandsänderungen (Restzeit, Mikrofone, Stream, Werbung …)."""
import datetime, re
from gi.repository import Gtk, Gdk, GLib
import kit
from kit import T, F, fsay, who, type_name, STATE_WORDS, parse_clock
import dialogs, otone, settings as settings_ui

NAMES = {Gdk.KEY_space: 'Space', Gdk.KEY_Escape: 'Escape', Gdk.KEY_Return: 'Enter', Gdk.KEY_KP_Enter: 'Enter', Gdk.KEY_Tab: 'Tab', Gdk.KEY_ISO_Left_Tab: 'Tab',
         Gdk.KEY_Delete: 'Delete', Gdk.KEY_Insert: 'Insert', Gdk.KEY_Home: 'Home', Gdk.KEY_End: 'End', Gdk.KEY_Page_Up: 'PageUp', Gdk.KEY_Page_Down: 'PageDown',
         Gdk.KEY_Up: 'ArrowUp', Gdk.KEY_Down: 'ArrowDown', Gdk.KEY_Left: 'ArrowLeft', Gdk.KEY_Right: 'ArrowRight', Gdk.KEY_comma: ',', Gdk.KEY_period: '.',
         Gdk.KEY_plus: '+', Gdk.KEY_KP_Add: '+', Gdk.KEY_minus: '-', Gdk.KEY_KP_Subtract: '-', Gdk.KEY_Pause: 'Pause', Gdk.KEY_BackSpace: 'Back'}
TEXT_WIDGETS = (Gtk.Entry, Gtk.TextView)
ACTIVATE_WIDGETS = (Gtk.Button, Gtk.Scale, Gtk.ComboBox, Gtk.Notebook, Gtk.ListBox, Gtk.ListBoxRow, Gtk.CheckButton)
AREAS = ['playlist', 'players', 'carts', 'library', 'mixer', 'top']
AREA_NAMES = {'playlist': 'Playlist', 'players': 'Player', 'carts': 'Cartwall', 'library': T('Bibliothek'), 'mixer': T('Mischpult'), 'top': T('Kopfleiste')}


def key_name(e):
    """Taste wie unter Windows benennen (F1, A, 1, Space, ArrowUp …) – unabhängig von Umschalt."""
    kv = e.keyval
    if Gdk.KEY_F1 <= kv <= Gdk.KEY_F24:
        return 'F' + str(kv - Gdk.KEY_F1 + 1)
    if kv in NAMES:
        return NAMES[kv]
    if Gdk.KEY_KP_0 <= kv <= Gdk.KEY_KP_9:
        return str(kv - Gdk.KEY_KP_0)
    # Buchstaben/Ziffern über die Grundbelegung der Taste (Umschalt+1 bleibt „1“, wie Windows-Key.D1)
    km = Gdk.Keymap.get_for_display(Gdk.Display.get_default())
    ok, base, *_ = km.translate_keyboard_state(e.hardware_keycode, Gdk.ModifierType(0), e.group)
    ch = Gdk.keyval_to_unicode(base if ok else kv)
    if ch:
        c = chr(ch)
        if c.isalnum():
            return c.upper()
        return {'+': '+', '-': '-', ',': ',', '.': '.'}.get(c, c)
    return Gdk.keyval_name(kv) or ''


def describe(cmd):
    """Befehl in Worten (für Tastenhilfe und Screenreader)."""
    c = (cmd or '').strip().upper()
    m = re.match(r'^PLAYER \d+-(\d+) (.+)$', c)
    if m:
        p = 'Player A' if m.group(1) == '1' else 'Player B' if m.group(1) == '2' else 'Player C' if m.group(1) == '3' else 'Player ' + m.group(1)
        d = {'START/STOP': T(' starten/stoppen'), 'START': T(' starten'), 'STOP': T(' stoppen'), 'FADEOUT': ' ausblenden', 'PAUSE/RESUME': T(' Pause/weiter'), 'PFL ON/OFF': T(' vorhören an/aus'), 'EJECT': ' auswerfen'}.get(m.group(2))
        if d:
            return p + d
    m = re.match(r'^MIC (\d+) ON/OFF$', c)
    if m:
        return T('Mikrofon ') + m.group(1) + T(' an/aus')
    m = re.match(r'^CARTWALL (\d+) START/STOP$', c)
    if m:
        return 'Cart ' + m.group(1) + T(' starten/stoppen')
    m = re.match(r'^CARTWALL PAGE (\d+)$', c)
    if m:
        return F('Cart-Seite {0} wählen', m.group(1))
    return {'PLAYLIST 1 NEXT': T('Weiter (nächster Titel)'), 'AUTOMATION 1 ON/OFF': T('Automation an/aus'), 'AUTONEXT ON/OFF': T('Auto-Weiter an/aus'), 'TALKOVER ON/OFF': T('Talkover an/aus'), 'MONITOR ON/OFF': T('Mithören an/aus (Stream läuft weiter)'), 'GUESTMUSIC ON/OFF': T('Musik für den Gast an/aus (zweiter Abhörausgang, z. B. Discord)'),
            'CARTWALL FADEOUT ALL': T('Alle Carts ausblenden'), 'CARTWALL STOP ALL': T('Alle Carts stoppen'), 'MIC ALL OFF': T('Alle Mikrofone aus'),
            'AUX ON/OFF': T('Gäste-Leitung an/aus'), 'RECORD ON/OFF': T('Aufnahme an/aus'), 'STREAM ON/OFF': T('Stream an/aus'), 'ADBREAK': T('Werbung auslösen'),
            'NEWS 1 NEXT': T('Nachrichten als Nächstes'), 'CARTWALL PAGE NEXT': T('Nächste Cart-Seite'), 'CARTWALL PAGE PREV': T('Vorige Cart-Seite')}.get(c, cmd)


STATUS_HELP = [
    ('Alt+1 / Alt+2', T('Zustand von Player A / B vorlesen')), ('Alt+R', T('Restzeit der laufenden Titel')), ('Alt+N', T('Welcher Titel als Nächstes kommt')),
    ('Alt+E', T('Offene Titel und Ende der Playlist')), ('Alt+M', T('Welche Mikrofone an sind')), ('Alt+S', T('Stream, Aufnahme und Automation')),
    ('Alt+V', 'Pegel (Summe, Player, Mikros)'), ('Alt+W', T('Werbung: fällig, vorgemerkt oder erledigt')),
    ('Alt+G', T('laut.fm-Prüfstatus und Warnung des gewählten Playlist-Titels')), (T('Umschalt+L'), T('Playlist leeren, mit Bestätigung')),
    (T('Strg+Umschalt+P'), T('Playlist-Aktionen öffnen')), (T('Strg+Umschalt+R'), T('laut.fm-Prüfdetails öffnen')), ('Alt+U', T('Uhrzeit')),
    ('Alt+P / Alt+C / Alt+B / Alt+X', T('Zur Playlist / Cartwall / Bibliothek-Suche / zum Mischpult springen')),
    (T('Strg+Umschalt+E'), T('Zwischen einfacher und erweiterter Ansicht wechseln (in der einfachen bleibt Tab in der Playlist)')),
    (T('Strg+F6 / Strg+Umschalt+F6'), T('Nächster / vorheriger Bereich (F6 allein, wenn nicht als Talkover belegt)')),
    ('F10', T('Menüleiste (Datei, Live, Ansicht, Hilfe); Alt+D, Alt+L, Alt+A, Alt+H öffnen ein Menü direkt')),
    (T('Strg+Plus / Strg+Minus / Strg+0'), T('Größer / kleiner / normale Größe')), (T('Strg+L'), T('Sendung füllen (Playlist mit Musik passend zur Sendelänge)')),
    (T('Strg+F1'), T('Diese Hilfe, sofern nicht selbst belegt; sonst Hilfe-Menü')), (T('Strg+Q'), T('Radiofrog beenden')),
    (T('Eigene Aufnahmetaste, zum Beispiel R'), T('RECORD ON/OFF oder RECORD START/STOP zuweisen; keine Auslösung in Textfeldern')),
]


class KeysMixin:

    def init_keys(self):
        self.connect('key-press-event', self.on_window_key)
        self.warned = {}

    def keys_map(self):
        return ((self.set or {}).get('settings') or {}).get('Keys') or ((self.full or {}).get('settings') or {}).get('keys') or {}

    def on_window_key(self, _, e):
        if self.full is None:
            return False
        if self.editing and self.edit_key(e):
            return True
        name = key_name(e)
        if name in ('Control_L', 'Control_R', 'Shift_L', 'Shift_R', 'Alt_L', 'Alt_R', 'Super_L', 'Super_R', 'ISO_Level3_Shift', 'Meta_L', 'Meta_R'):
            return False
        st = e.state
        ctrl = bool(st & Gdk.ModifierType.CONTROL_MASK)
        alt = bool(st & Gdk.ModifierType.MOD1_MASK)
        shift = bool(st & Gdk.ModifierType.SHIFT_MASK)
        win = bool(st & (Gdk.ModifierType.SUPER_MASK | Gdk.ModifierType.MOD4_MASK))
        focused = self.get_focus()
        text_focus = isinstance(focused, TEXT_WIDGETS)
        function = name.startswith('F') and name[1:].isdigit()
        editing = ctrl and not alt and name in ('A', 'C', 'V', 'X', 'Z', 'Y', 'Back', 'Delete', 'ArrowLeft', 'ArrowRight', 'Home', 'End')
        in_pl = focused is not None and (focused is self.pl_list or focused.is_ancestor(self.pl_list))
        from carts import CartTile
        local_f2 = name == 'F2' and not (ctrl or alt or shift or win) and (in_pl or isinstance(focused, CartTile))
        activate_control = name in ('Space', 'Enter') and isinstance(focused, ACTIVATE_WIDGETS)
        binding = ('Ctrl+' if ctrl else '') + ('Alt+' if alt else '') + ('Shift+' if shift else '') + ('Win+' if win else '') + name
        keys = self.keys_map()
        if not local_f2 and not activate_control and (not text_focus or function or ((ctrl or alt) and not editing)) and keys.get(binding):
            if not self._key_is_repeat(e):
                self.cmd(keys[binding])
            return True
        if not text_focus and not ctrl and not alt and shift and name == 'L':
            self.clear_playlist()
            return True
        # Vorlesen und Springen (Alt+Taste, nicht AltGr) – auch im Suchfeld
        if alt and not ctrl and not shift:
            status = self.status_text(name)
            if status is not None:
                self.say(status, True)
                return True
            area = {'P': 'playlist', 'C': 'carts', 'B': 'library', 'X': 'mixer'}.get(name)
            if area:
                self.focus_area(area)
                return True
        # Einfache Ansicht: in der Playlist bleibt Tab (und Umschalt+Tab) wirkungslos, damit man sich nicht verirrt
        if self.simple and name == 'Tab' and not ctrl and not alt and not text_focus and in_pl:
            return True
        if name == 'F5' and shift and not ctrl and not alt and not keys.get('Shift+F5'):
            self.cmd('AUTONEXT ON/OFF')
            return True
        if name == 'F6' and (ctrl or not keys.get('Shift+F6' if shift else 'F6')):
            self.cycle_area(shift)
            return True
        if name == 'F1' and ctrl:
            dialogs.KeyHelp.show(self)
            return True
        if ctrl and shift and not alt:
            if name in ('E', 'e'):
                if not self._key_is_repeat(e):
                    self.set_view(not self.simple)
                return True
            if name in ('L', 'l'):
                if not self._key_is_repeat(e):
                    self.edit_layout()
                return True
            if name == '3':
                if not self._key_is_repeat(e):
                    self.send(type='ui.prefs', thirdPlayer=not self.three_players)
                return True
            if name in ('N', 'n'):
                self.toggle_notes(force_show=True)
                return True
            if name in ('M', 'm'):
                if not self._key_is_repeat(e):
                    import musicdb
                    musicdb.MusicDb.show(self)
                return True
            if name in ('H', 'h'):
                if not self._key_is_repeat(e):
                    self.cmd('LISTENERS')
                return True
            if name == 'F9':
                if not self._key_is_repeat(e):
                    self.cmd('VOICETRACK RECORD')
                return True
            if name == 'P':
                self.pl_actions.grab_focus()
                self.pl_actions.set_active(True)
                return True
            if name == 'F12':
                kit.message(self, T('VST3-Plugins gibt es in dieser Beta nur unter Windows. Unter Linux bleibt die Sendesumme ohne Plugins; der eingebaute Begrenzer und die Pegelautomatik arbeiten wie gewohnt.'))
                return True
            if name == 'R':
                dialogs.Rotation.show(self)
                return True
            if name == 'F2':
                self.open_production()
                return True
            if name == 'O':
                r = self.current_row()
                if r is not None:
                    otone.SoundBites.show(self, r.item)
                    return True
        if ctrl and not alt and not shift:
            if name == ',':
                settings_ui.open(self, None)
                return True
            if name == 'L':
                dialogs.FillDialog.show(self)
                return True
            if name == 'O':
                self.playlist_open(False)
                return True
            if name == 'S':
                self.playlist_save()
                return True
            if name == 'Q':
                self.send(type='app.exit')
                return True
            if name == '+' or e.keyval == Gdk.KEY_equal:
                self.set_zoom(self.zoom + 0.1, True)
                return True
            if name == '-':
                self.set_zoom(self.zoom - 0.1, True)
                return True
            if name == '0':
                self.set_zoom(1, True)
                return True
            if name == 'Tab' and focused is not None and focused.is_ancestor(self.tabs) or (name == 'Tab' and focused is self.tabs):
                n = self.tabs.get_n_pages()
                self.tabs.set_current_page((self.tabs.get_current_page() + (n - 1 if shift else 1)) % n)
                self.say(self.tabs.get_tab_label_text(self.tabs.get_nth_page(self.tabs.get_current_page())))
                return True
        if local_f2:
            return False
        if text_focus and not function and (not (ctrl or alt) or editing):
            return False
        # Leertaste/Eingabe auf Knöpfen, Haken, Reglern: Knopf auslösen, nicht „Weiter“
        if name in ('Space', 'Enter') and isinstance(focused, (Gtk.Button, Gtk.Scale, Gtk.ComboBox, Gtk.Notebook, Gtk.CheckButton)):
            return False
        if name == 'Enter' and isinstance(focused, (Gtk.ListBox, Gtk.ListBoxRow)):
            return False
        cmd = keys.get(binding)
        if cmd and cmd.strip():
            if not self._key_is_repeat(e):
                self.cmd(cmd)
            return True
        return False

    def _key_is_repeat(self, e):
        # GTK meldet gehaltene Tasten als neue key-press; nur das erste Drücken zählt (wie e.IsRepeat)
        down = getattr(self, '_down', set())
        self._down = down
        if e.hardware_keycode in down:
            return True
        down.add(e.hardware_keycode)
        if not getattr(self, '_release_hooked', False):
            self._release_hooked = True
            self.connect('key-release-event', lambda _, ev: self._down.discard(ev.hardware_keycode))
            self.connect('focus-out-event', lambda *_: self._down.clear())
        return False

    # ── Bereiche (F6) ──
    def area_root(self, a):
        return {'playlist': self.pl_pane, 'players': self.players_panel, 'carts': self.cart_pane, 'library': self.tabs, 'mixer': self.mixer_pane}.get(a, self.menubar.get_parent())

    def focus_area(self, a):
        if a == 'playlist':
            rows = self.pl_rows
            if not rows:
                self.pl_list.grab_focus()
                return
            sel = self.selected_rows()
            r = sel[0] if sel else next((x for x in rows if (x.item or {}).get('state') in ('pending', 'loaded', 'playing')), rows[0])
            if not sel:
                self.pl_list.select_row(r)
            r.grab_focus()
        elif a == 'carts':
            self.tiles[0].grab_focus() if not any(t.has_focus() for t in self.tiles) else None
        elif a == 'library':
            self.tabs.set_current_page(0)
            self.lib_q.grab_focus()
        elif a == 'mixer':
            if not self.mixer_pane.get_visible():
                self.say(T('Mischpult ist ausgeblendet'))
                return
            if self.strip_list:
                self.strip_list[0]['fader'].grab_focus()
        elif a == 'players':
            self.players_panel.child_focus(Gtk.DirectionType.TAB_FORWARD)
        else:
            self.auto_btn.grab_focus()

    def cycle_area(self, back):
        focused = self.get_focus()
        cur = next((i for i, a in enumerate(AREAS) if focused is not None and (focused is self.area_root(a) or focused.is_ancestor(self.area_root(a)))), -1)
        n = len(AREAS)
        i = 0 if cur < 0 else (cur + (n - 1 if back else 1)) % n
        for _ in range(n):
            r = self.area_root(AREAS[i])
            if r is not None and r.is_visible():
                self.focus_area(AREAS[i])
                self.say(AREA_NAMES[AREAS[i]])
                return
            i = (i + (n - 1 if back else 1)) % n

    # ══════════════ Status vorlesen (Alt+…) ══════════════
    def player_info(self, name):
        pd = self.player_tick(name)
        t = self.player_track(name)
        if not pd:
            return ''
        s = f"Player {name} {STATE_WORDS.get(pd['state'], pd['state'])}"
        if pd.get('pfl'):
            s += T(', im Vorhören')
        if not t:
            return s + '.'
        s += ': ' + who(t)
        if t.get('type') != 'music':
            s += f" ({type_name(t.get('type'))})"
        if pd['state'] in ('playing', 'stopping', 'paused'):
            s += T('. Noch ') + fsay(t['cueOut'] - pd['pos'])
            if (t.get('intro') or 0) > 0 and t['intro'] - pd['pos'] >= 0.5:
                s += T(', Intro noch ') + fsay(t['intro'] - pd['pos'])
        else:
            s += T('. Länge ') + fsay(t['len'])
        if pd.get('next'):
            s += T('. Ist als Nächstes dran')
        return s + '.'

    def status_text(self, k):
        t = self.tick or {}
        if k == 'G':
            r = self.current_row() if hasattr(self, 'pl_rows') else None
            it = (r.item or {}) if r else None
            detail = T('Kein Playlist-Titel gewählt.') if not it else ((it.get('t') or {}).get('title') or '') + '. ' + ((T('Warnung: ') + it['rotationWarning']) if it.get('rotationWarning') else T('Keine Konflikte im bekannten Verlauf.')) + ((' ' + it['rotationNote']) if it.get('rotationNote') else '')
            return 'laut.fm: ' + str(t.get('rotationConflicts', 0)) + T(' Titel mit Warnungen. ') + (t.get('rotationStatus') or T('Verlauf wird geladen.')) + ' ' + detail
        if k == '1':
            return self.player_info('A')
        if k == '2':
            return self.player_info('B')
        if k == 'L':
            return self.mix_level_text(t) + '. ' + self.mix_status_text(t) + '.'
        if k == '3':
            return self.player_info('C') if self.three_players else None
        if k == 'R':
            on = [p for p in t.get('players', []) if p['state'] in ('playing', 'stopping')]
            if not on:
                return T('Kein Player läuft.')
            parts = []
            for pd in on:
                tr = self.player_track(pd['name'])
                if tr:
                    parts.append(F('Player {0}: noch {1}', pd['name'], fsay(tr['cueOut'] - pd['pos'])))
            return '. '.join(parts) + '.'
        if k == 'N':
            pd = next((p for p in t.get('players', []) if p.get('next')), None)
            if not pd:
                return T('Kein nächster Titel geladen.')
            tr = self.player_track(pd['name']) or {}
            return F('Als Nächstes auf Player {0}: {1}, {2}.', pd['name'], who(tr), fsay(tr.get('air') if (tr.get('air') or 0) > 0 else tr.get('len', 0)))
        if k == 'E':
            open_ = [i for i in (self.full or {}).get('playlist', []) if i['state'] in ('pending', 'loaded')]
            if not open_:
                return T('Keine offenen Titel in der Playlist.')
            total = sum((i.get('t') or {}).get('air', 0) for i in open_)
            last = open_[-1]
            end = ''
            start = parse_clock((t.get('schedule') or {}).get(last['id']))
            if start is not None:
                e = int(start + round((last.get('t') or {}).get('air', 0))) % 86400
                end = F(', Ende um {0} Uhr {1}', e // 3600, e % 3600 // 60)
            return F('{0} offene Titel, zusammen {1}{2}.', len(open_), fsay(total), end)
        if k == 'M':
            ins = t.get('inputs') or []
            on = [i['name'] for i in ins if i.get('on')]
            missing = [i['name'] for i in ins if i.get('on') and not i.get('connected')]
            s = T('An: ') + ', '.join(on) + '.' if on else T('Alle Mikrofone aus.')
            if missing:
                s += T(' Ohne Gerät: ') + ', '.join(missing) + '.'
            if t.get('duck', 0) < -0.5:
                s += F(' Musik abgesenkt um {0} dB.', round(-t['duck']))
            return s
        if k == 'S':
            if not t:
                return ''
            streams = t.get('streams') or []
            st = '. '.join(f"Stream {s['name']}: " + ((T('verbunden seit ') + str(s.get('since'))) if s.get('status') == 'online' else s.get('status') if s.get('running') else T('aus')) + ((T(', Fehler: ') + s['error']) if s.get('error') and s.get('status') != 'online' else '') for s in streams) if streams else T('Kein Stream eingerichtet')
            rec = t.get('rec') or {}
            r = T('Aufnahme läuft seit ') + fsay(rec.get('secs', 0)) if rec.get('on') else T('Keine Aufnahme')
            return f"{st}. {r}. Automation {T('an') if t.get('automation') else T('aus')}."
        if k == 'W':
            a = t.get('ad') or {}
            if not a.get('enabled'):
                return T('Werbe-Erinnerung ist aus.')
            s = {'off': T('Nicht live, Werbung zählt erst mit verbundenem Stream.'), 'allowed': F('Werbung möglich, noch {0} in dieser halben Stunde.', fsay(a.get('remain'))),
                 'due': F('Werbung fällig, noch {0}.', fsay(a.get('remain'))), 'urgent': F('Werbung jetzt senden, nur noch {0}.', fsay(a.get('remain'))),
                 'armed': T('Werbung für den nächsten Titelwechsel vorgemerkt.'), 'done': F('Werbung in dieser halben Stunde erledigt, um {0}.', a.get('last')),
                 'blocked': F('Nächste Werbung erst in {0} erlaubt.', fsay(a.get('allowedIn')))}.get(a.get('state'), '')
            return s + (f" Heute verpasst: {a['missed']}." if a.get('missed') else '')
        if k == 'U':
            d = datetime.datetime.now()
            return F('{0} Uhr {1}, {2} Sekunden.', d.hour, d.minute, d.second)
        if k == 'V':
            if not t:
                return ''
            m = t.get('meters') or {}

            def db(lr):
                return -90 if not lr else int(round(max(lr[0], lr[1])))

            def lvl(v):
                return 'still' if v < -59 else str(v) + ' dB'
            ins = t.get('inputs') or []
            mi = m.get('inputs') or []
            return f"Summe {lvl(db(m.get('master')))}. Player A {lvl(db(m.get('A')))}, Player B {lvl(db(m.get('B')))}, {'Player C ' + lvl(db(m.get('C'))) + ', ' if self.three_players else ''}Carts {lvl(db(m.get('carts')))}. " + \
                ', '.join(f"{inp['name']} {T('an') if inp.get('on') else T('aus')} {lvl(db(mi[i] if i < len(mi) else None))}" for i, inp in enumerate(ins)) + '.'
        return None

    # ══════════════ Ansagen bei Zustandsänderungen ══════════════
    def watch(self, prev, t):
        cfg = ((self.full or {}).get('settings') or {}).get('announce') or {'on': True, 'remain1': 30, 'remain2': 10}
        if prev is None or not cfg.get('on', True):
            return
        say = []
        urgent = False
        for pd in t.get('players', []):
            was = next((p for p in prev.get('players', []) if p['name'] == pd['name']), None)
            tr = self.player_track(pd['name'])
            if not was:
                continue
            if was['state'] != pd['state']:
                if pd['state'] == 'playing' and was['state'] == 'paused':
                    say.append(F('Player {0} weiter', pd['name']))
                elif pd['state'] == 'ended' and was['state'] in ('playing', 'stopping'):
                    say.append(F('Player {0}: Titel zu Ende', pd['name']))
                elif pd['state'] == 'paused':
                    say.append(F('Player {0} Pause', pd['name']))
                elif pd['state'] == 'error':
                    say.append(F('Player {0} Fehler: {1}', pd['name'], pd.get('error')))
                    urgent = True
            if pd.get('pfl') != was.get('pfl'):
                say.append(F('Vorhören {0} {1}', pd['name'], T('an') if pd.get('pfl') else T('aus')))
            if pd['state'] == 'playing' and tr and (tr.get('intro') or 0) > 0 and was['state'] == 'playing':
                l0, l1 = tr['intro'] - was['pos'], tr['intro'] - pd['pos']
                if l0 > 5 >= l1 > 4:
                    say.append(T('Intro noch 5 Sekunden'))
            if pd['state'] == 'playing' and tr:
                remain = tr['cueOut'] - pd['pos']
                key = pd['name'] + ':' + str(pd.get('item'))
                done = self.warned.setdefault(key, set())
                for th in (cfg.get('remain1', 30), cfg.get('remain2', 10)):
                    if th > 0 and th - 2 < remain <= th and th not in done:
                        done.add(th)
                        say.append(F('Noch {0} auf Player {1}', fsay(th), pd['name']))
        pi, ti = prev.get('inputs') or [], t.get('inputs') or []
        for k in range(min(len(pi), len(ti))):
            if pi[k].get('on') != ti[k].get('on'):
                say.append(f"{ti[k]['name']} {T('an') if ti[k].get('on') else T('aus')}")
        if prev.get('automation') != t.get('automation'):
            say.append(T('Automation an') if t.get('automation') else T('Assist-Betrieb, Automation aus'))
        if prev.get('talkover') != t.get('talkover'):
            say.append('Talkover ' + (T('an') if t.get('talkover') else T('aus')))
        if prev['carts'].get('mode') != t['carts'].get('mode'):
            say.append(T('Carts nur im Vorhören') if t['carts'].get('mode') == 'pfl' else T('Carts auf Sendung'))
        for s in t.get('streams') or []:
            w = next((x for x in prev.get('streams') or [] if x['id'] == s['id']), None)
            if not w:
                continue
            if w.get('status') != 'online' and s.get('status') == 'online':
                say.append(f"Stream {s['name']} verbunden")
            if w.get('status') == 'online' and s.get('status') != 'online':
                say.append(f"Achtung: Stream {s['name']} getrennt" + (': ' + s['error'] if s.get('error') else ''))
                urgent = True
        a, pa = t.get('ad') or {}, prev.get('ad') or {}
        if a.get('state') != pa.get('state'):
            if a.get('state') == 'due':
                say.append(F('Werbung fällig, noch {0} in dieser halben Stunde', fsay(a.get('remain'))))
            if a.get('state') == 'urgent':
                say.append(F('Achtung: Werbung jetzt senden, noch {0}', fsay(a.get('remain'))))
                urgent = True
            if a.get('state') == 'armed':
                say.append(T('Werbung für den nächsten Titelwechsel vorgemerkt'))
            if a.get('state') == 'done' and pa.get('state') != 'off':
                say.append(T('Werbung erledigt'))
        if (prev.get('rec') or {}).get('on') != (t.get('rec') or {}).get('on'):
            say.append(T('Aufnahme läuft') if t['rec'].get('on') else T('Aufnahme beendet'))
        if (prev.get('midi') or {}).get('connected') != (t.get('midi') or {}).get('connected'):
            say.append(T('MIDI-Controller verbunden') if t['midi'].get('connected') else T('MIDI-Controller getrennt'))
        if say:
            self.say('. '.join(say) + '.', urgent)
