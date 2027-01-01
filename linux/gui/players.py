"""Player A und B: Zustand, Titel, Restzeit, Intro, Wellenform, Knöpfe und Fader mit Pegel."""
from gi.repository import Gtk, Gdk, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, Toggle, frame, ftime, flong, fsay, fader_db, who, type_name, STATES
from widgets import Meter, WaveView, Fader


class PlayersMixin:

    def build_players(self):
        g = Gtk.Box(spacing=10, homogeneous=True)
        acc(g, 'Player', role=Atk.Role.PANEL)
        self.players = {}
        for n, name in enumerate(('A', 'B', 'C'), start=1):
            p = self.build_player(name, n)
            g.pack_start(p['root'], True, True, 0)
            self.players[name] = p
        self.three_players = False
        # Am rechten Rand erscheint beim Hinfahren (oder beim Tab-Fokus) ein Plus: dritten Player hinzufügen / mit Minus entfernen
        outer = Gtk.Overlay()
        self.add_player_btn = Gtk.Button(label='+')
        self.add_player_btn.set_size_request(22, 22)
        self.add_player_btn.set_valign(Gtk.Align.CENTER)
        kit.acc(self.add_player_btn, T('Dritten Player hinzufügen'), T('Dritten Player hinzufügen'))
        self.add_player_btn.set_tooltip_text(T('Dritten Player hinzufügen'))
        self.add_player_btn.connect('clicked', lambda *_: self.send(type='ui.prefs', thirdPlayer=not self.three_players))
        strip = Gtk.EventBox()
        strip.set_size_request(26, -1)
        strip.set_halign(Gtk.Align.END)
        strip.add(self.add_player_btn)
        strip.add_events(Gdk.EventMask.ENTER_NOTIFY_MASK | Gdk.EventMask.LEAVE_NOTIFY_MASK)
        self.add_player_strip = strip
        strip.set_opacity(0)
        strip.connect('enter-notify-event', lambda *_: strip.set_opacity(1))
        strip.connect('leave-notify-event', lambda w, e: (None if self.add_player_btn.has_focus() or e.detail == Gdk.NotifyType.INFERIOR else strip.set_opacity(0)))
        self.add_player_btn.connect('focus-in-event', lambda *_: strip.set_opacity(1) or False)
        self.add_player_btn.connect('focus-out-event', lambda *_: strip.set_opacity(0) or False)
        outer.add(g)
        outer.add_overlay(strip)
        self.players_panel = outer
        outer.show_all()
        self.players['C']['root'].set_no_show_all(True)
        self.players['C']['root'].hide()
        return outer

    def apply_player_count(self, three):
        """Dritten Player zeigen oder verbergen, je nachdem, ob die Engine ihn hat."""
        if three == self.three_players:
            return
        first = not getattr(self, '_count_seen', False)
        self._count_seen = True
        self.three_players = three
        vis(self.players['C']['root'], three)
        self.add_player_btn.set_label('\u2212' if three else '+')
        name = T('Dritten Player entfernen') if three else T('Dritten Player hinzufügen')
        kit.acc(self.add_player_btn, name, name)
        self.add_player_btn.set_tooltip_text(name)
        if not first:
            self.say(T('Player C hinzugefügt.') if three else T('Player C entfernt.'), True)
        self.build_strips()

    def build_player(self, name, n):
        p = {'name': name}
        root = kit.frame('Player ' + name)
        p['root'] = root
        row = Gtk.Box(spacing=10)
        root.pack_start(row, True, True, 0)
        main = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        row.pack_start(main, True, True, 0)
        head = Gtk.Box(spacing=8)
        p['badge'] = lbl(name, 'rf-badge')
        kit.quiet(p['badge'])
        p['state'] = lbl(T('LEER'), 'rf-dim rf-small')
        p['next'] = lbl(T('als Nächstes'), 'rf-accent rf-small')
        p['type'] = lbl('', 'rf-small')
        for w in (p['badge'], p['state'], p['next'], p['type']):
            head.pack_start(w, False, False, 0)
            kit.quiet(w)
        main.pack_start(head, False, False, 2)
        p['title'] = lbl('–', 'rf-title', ellipsize=True)
        p['artist'] = lbl('', 'rf-dim', ellipsize=True)
        kit.quiet(p['title'])
        kit.quiet(p['artist'])
        main.pack_start(p['title'], False, False, 0)
        main.pack_start(p['artist'], False, False, 0)
        times = Gtk.Box(spacing=10)
        p['remain'] = kit.quiet(lbl('0:00.0', 'rf-big rf-mono'))
        sub = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        sub.set_valign(Gtk.Align.CENTER)
        p['elapsed'] = kit.quiet(lbl('', 'rf-dim rf-mono rf-small'))
        p['intro'] = kit.quiet(lbl('', 'rf-pfl rf-mono rf-small'))
        sub.pack_start(p['elapsed'], False, False, 0)
        sub.pack_start(p['intro'], False, False, 0)
        times.pack_start(p['remain'], False, False, 0)
        times.pack_start(sub, False, False, 0)
        main.pack_start(times, False, False, 2)
        wave = WaveView(self.peaks, 42)
        wave.set_tooltip_text(T('Klicken: Position setzen (nur wenn der Player nicht läuft; mit Umschalt auch auf Sendung)'))

        def clicked(frac, shift):
            pd = self.player_tick(name)
            t = self.player_track(name)
            if not pd or not t:
                return
            if pd['state'] in ('playing', 'stopping') and not shift:
                self.toast(T('Player läuft – zum Springen Umschalt gedrückt halten.'), 'warn')
                return
            self.send(type='player.seek', player=name, pos=frac * t['dur'])
        wave.clicked = clicked
        p['wave'] = wave
        main.pack_start(wave, False, False, 4)
        p['error'] = lbl('', 'rf-onair', wrap=True)
        main.pack_start(p['error'], False, False, 0)
        c = 'PLAYER 1-' + str(n)
        # zwei feste Reihen: Transport (Start, Stopp, Pause, Auswerfen) und Ausblenden/Vorhören – passt auch in schmale Fenster
        r1, r2 = Gtk.Box(spacing=4), Gtk.Box(spacing=4)
        r1.pack_start(btn('▶ Start', F('Player {0} starten', name), 'Start (F' + str(n) + ')', lambda: self.cmd(c + ' START')), True, True, 0)
        r1.pack_start(btn('■ ' + T('Stopp'), F('Player {0} stoppen', name), F('Stopp (F{0})', n), lambda: self.cmd(c + ' STOP')), True, True, 0)
        r1.pack_start(btn('⏸', F('Player {0} Pause oder weiter', name), 'Pause', lambda: self.cmd(c + ' PAUSE/RESUME')), False, False, 0)
        r1.pack_start(btn('⏏', 'Player ' + name + ' auswerfen', T('Auswerfen'), lambda: self.cmd(c + ' EJECT')), False, False, 0)
        r2.pack_start(btn('↘ ' + T('Ausblenden'), 'Player ' + name + ' ausblenden', 'Ausblenden (F' + str(n + 6) + ')', lambda: self.cmd(c + ' FADEOUT')), True, True, 0)
        p['pfl'] = Toggle('PFL', F('Player {0} vorhören', name), F('Vorhören (F{0})', n + 2), lambda: self.cmd(c + ' PFL ON/OFF'))
        r2.pack_start(p['pfl'], True, True, 0)
        main.pack_start(r1, False, False, 2)
        main.pack_start(r2, False, False, 0)
        side, p['fader'], p['meter'], p['db'] = self.strip_body(F('Lautstärke Player {0}', name), c + ' VOLUME', 1, 150)
        row.pack_start(side, False, False, 0)
        p['sr'] = ''
        # Titel aus Bibliothek/Dateimanager auf den Player ziehen → als Nächstes in die Playlist
        self.drop_target(root, lambda kind, data, y: self.drop_on_playlist(kind, data, self.next_insert_index()), allow=('lib', 'cart', 'files'))
        return p

    def player_tick(self, name):
        return next((x for x in (self.tick or {}).get('players', []) if x['name'] == name), None)

    def player_track(self, name):
        return next((x.get('t') for x in (self.full or {}).get('players', []) if x['name'] == name), None)

    def render_players(self, t):
        for pd in t.get('players', []):
            p = self.players.get(pd['name'])
            if not p:
                continue
            tr = self.player_track(pd['name'])
            playing = pd['state'] in ('playing', 'stopping')
            pos = pd.get('pos', 0)
            remain = max(0, tr['cueOut'] - pos) if tr else 0
            ending = playing and remain < 10
            cls(p['root'], 'ending', ending)
            cls(p['root'], 'playing', playing and not ending)
            cls(p['root'], 'next', pd.get('next') and not playing)
            cls(p['badge'], 'playing', playing and not ending)
            cls(p['badge'], 'ending', ending)
            st = T('Vorhören') if pd.get('pfl') and pd['state'] == 'loaded' else STATES.get(pd['state'], pd['state'])
            text(p['state'], st.upper())
            vis(p['next'], pd.get('next'))
            vis(p['type'], tr and tr.get('type') != 'music')
            if tr:
                text(p['type'], type_name(tr.get('type')))
            text(p['title'], (tr or {}).get('title') or '–')
            text(p['artist'], (tr or {}).get('artist') or '')
            text(p['remain'], '−' + flong(remain) if tr else '0:00.0')
            cls(p['remain'], 'rf-onair', ending)
            text(p['elapsed'], f"{ftime(max(0, pos - tr['cueIn']))} / {ftime(tr['len'])}" if tr else '')
            intro = ''
            if tr and (tr.get('intro') or 0) > 0 and pos < tr['intro']:
                intro = 'Intro ' + flong(tr['intro'] - pos)
            elif tr and t.get('automation') and playing and tr['startNext'] < tr['cueOut'] and pos < tr['startNext']:
                intro = T('Nächster in ') + ftime(tr['startNext'] - pos)
            text(p['intro'], intro)
            p['pfl'].show_state(pd.get('pfl'))
            sr = STATES.get(pd['state'], pd['state']) + ((': ' + who(tr) + ', ' + fsay(tr['len'])) if tr else '') + (T(', als Nächstes dran') if pd.get('next') else '') + (T(', im Vorhören') if pd.get('pfl') else '') + '.'
            if p['sr'] != sr:
                p['sr'] = sr
                acc(p['root'], 'Player ' + pd['name'] + ', ' + sr)
            vis(p['error'], bool(pd.get('error')))
            if pd.get('error'):
                text(p['error'], pd['error'])
            p['wave'].update(tr, pos if tr else None)
            p['fader'].sync(pd.get('fader', 1))
            text(p['db'], fader_db(p['fader'].position))
            p['meter'].set(t['meters'].get(pd['name']))

    def strip_body(self, name, cmd_prefix, default, height):
        """Fader + Pegel + dB-Wert (für Player und Mischpult)."""
        import time
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        body = Gtk.Box(spacing=4)
        body.set_halign(Gtk.Align.CENTER)
        db = kit.quiet(lbl(fader_db(default), 'rf-dim rf-mono rf-small', xalign=0.5))
        last = [0.0]

        def changed(v, final):
            text(db, fader_db(v))
            now = time.monotonic()
            if final or now - last[0] > 0.033:
                last[0] = now
                self.cmd(cmd_prefix + ' ' + f'{v:.4f}')
        f = Fader(name, default, height, changed)
        m = Meter(width=12, height=height)
        body.pack_start(f, False, False, 0)
        body.pack_start(m, False, False, 0)
        box.pack_start(body, True, True, 0)
        box.pack_start(db, False, False, 0)
        return box, f, m, db
