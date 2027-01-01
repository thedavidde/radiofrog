"""Mischpult: Fader für Player, Carts, Mikrofone, Gäste, Vorhören und Summe, mit Pegeln und Talkover-Anzeige."""
from gi.repository import Gtk, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, Toggle, fader_db, num


class MixerMixin:

    def build_mixer(self):
        self.mixer_pane = kit.frame(T('Mischpult'))
        self.mixer_pane.set_margin_start(10)
        self.mixer_pane.set_margin_end(10)
        self.mixer_pane.set_margin_bottom(10)
        row = Gtk.Box(spacing=6)
        self.strips_box = Gtk.Box(spacing=6)
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.NEVER)
        sc.add(self.strips_box)
        sc.set_hexpand(True)
        sc.set_propagate_natural_height(True)
        row.pack_start(sc, True, True, 0)
        info = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        info.set_valign(Gtk.Align.END)
        info.set_size_request(230, -1)
        self.mix_level = lbl('', None, wrap=True)
        self.mix_status = lbl('', 'rf-dim', wrap=True)
        acc(self.mix_level, T('Sendepegel'), T('Alt+L liest den aktuellen Sendepegel und den Status vor.'))
        acc(self.mix_status, T('Status'))
        self.duck = lbl('', 'rf-dim', wrap=True)
        info.pack_start(self.mix_level, False, False, 0)
        info.pack_start(self.mix_status, False, False, 0)
        info.pack_start(self.duck, False, False, 0)
        self.mix_hide = btn(T('Mischpult ausblenden'), None, T('Mischpult ausblenden (Ansicht › Mischpult anzeigen blendet es wieder ein)'), lambda: self.send(type='app.toggleMixer'))
        info.pack_start(self.mix_hide, False, False, 0)
        row.pack_end(info, False, False, 0)
        self.mixer_pane.pack_start(row, True, True, 0)
        self.strip_list = []
        self.strip_sig = None
        return self.mixer_pane

    def apply_mixer_parts(self):
        """Welche Anzeigen rechts im Mischpult sichtbar sind (jede einzeln ausblendbar)."""
        s = (self.full or {}).get('settings', {})
        if not hasattr(self, 'mix_level'):
            return
        vis(self.mix_level, s.get('showMixLevel', True))
        vis(self.mix_status, s.get('showMixStatus', True))
        vis(self.duck, s.get('showMixDuck', True))
        vis(self.mix_hide, s.get('showMixHide', True))

    def mix_level_text(self, t):
        a = t.get('agc') or {}
        lufs = a.get('lufs', -70)
        l = T('still') if lufs < -60 else num(lufs) + ' LUFS'
        g = F('Angleich {0} dB', ('+' if a.get('gain', 0) > 0 else '') + num(a.get('gain', 0))) if a.get('on') else T('Angleich aus')
        return T('Sendepegel: ') + l + ' · ' + g

    def mix_status_text(self, t):
        sts = t.get('streams') or []
        on = sum(1 for x in sts if x.get('running'))
        st = F('Stream: {0} von {1} senden', on, len(sts)) if sts else T('Kein Stream eingerichtet')
        rec = t.get('rec') or {}
        if rec.get('on'):
            sec = int(rec.get('secs', 0))
            r = F('Aufnahme läuft {0}', '%d:%02d:%02d' % (sec // 3600, sec % 3600 // 60, sec % 60))
        else:
            r = T('Aufnahme aus')
        return st + ' · ' + r

    def build_strips(self):
        if not hasattr(self, 'strips_box'):
            return
        ins = (self.tick or {}).get('inputs') or []
        cfg = ((self.set or {}).get('settings') or {}).get('Inputs') or []
        sig = (tuple(i.get('name') for i in ins), tuple(bool(c.get('Enabled')) for c in cfg))
        if sig == self.strip_sig:
            return
        self.strip_sig = sig
        focused = next((s['key'] for s in self.strip_list if s['fader'].has_focus()), None)
        for w in self.strips_box.get_children():
            self.strips_box.remove(w)
        self.strip_list = []

        def add(s, sep=False):
            if sep:
                self.strips_box.pack_start(Gtk.Separator(orientation=Gtk.Orientation.VERTICAL), False, False, 4)
            self.strips_box.pack_start(s['root'], False, False, 0)
            self.strip_list.append(s)
        add(self.make_strip('A', 'Player A', 'PLAYER 1-1 VOLUME', 1))
        add(self.make_strip('B', 'Player B', 'PLAYER 1-2 VOLUME', 1))
        if getattr(self, 'three_players', False):
            add(self.make_strip('C', 'Player C', 'PLAYER 1-3 VOLUME', 1))
        add(self.make_strip('carts', 'Carts', 'CARTWALL VOLUME', 1))
        for i, inp in enumerate(ins):
            s = self.make_strip('in' + str(i + 1), inp.get('name') or '', f'MIC {i + 1} VOLUME' if i < 4 else 'AUX VOLUME', 0.85, i, f'MIC {i + 1} ON/OFF' if i < 4 else 'AUX ON/OFF')
            if i < len(cfg) and not cfg[i].get('Enabled', True):
                s['root'].set_opacity(0.55)
            add(s, i == 0)
        add(self.make_strip('pfl', T('Vorhören'), 'PFL VOLUME', 0.9), True)
        add(self.make_strip('master', T('Summe'), 'MASTER VOLUME', 1))
        self.strips_box.show_all()
        for s in self.strip_list:
            if s.get('dev') is not None:
                vis(s['dev'], True)
        if focused:
            s = next((x for x in self.strip_list if x['key'] == focused), None)
            if s:
                s['fader'].grab_focus()

    def make_strip(self, key, name, cmd, default, input_=-1, toggle=None):
        s = {'key': key, 'name': name, 'input': input_, 'on_btn': None, 'dev': None, 'lim': None}
        b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        cls(b, 'rf-strip')
        b.set_size_request(84, -1)
        acc(b, name, role=Atk.Role.PANEL)
        if input_ >= 0:
            # Mikrofon-Symbol für die eigenen Mikros, Headset für den Gast-Eingang (Discord, Teams, Zoom …)
            icon = Gtk.Image.new_from_icon_name('audio-input-microphone-symbolic' if input_ < 4 else 'audio-headset-symbolic', Gtk.IconSize.LARGE_TOOLBAR)
            kit.quiet(icon)
            b.pack_start(icon, False, False, 0)
        title = kit.quiet(lbl(name, 'rf-small', xalign=0.5, ellipsize=True))
        title.set_tooltip_text(name)
        b.pack_start(title, False, False, 0)
        body, s['fader'], s['meter'], s['db'] = self.strip_body(T('Lautstärke ') + name, cmd, default, 96)
        b.pack_start(body, False, False, 0)
        if toggle:
            mic = input_ + 1 if input_ < 4 else 0
            s['on_btn'] = Toggle(T('AUS'), name + (T(' Mikrofon') if mic else '') + ' an', F('Mikrofon an/aus (F{0})', 8 + mic) if mic else T('Aux an/aus'), lambda: self.cmd(toggle))
            b.pack_start(s['on_btn'], False, False, 2)
            s['dev'] = lbl('', 'rf-dim rf-small', xalign=0.5, wrap=True)
            s['dev'].set_max_width_chars(10)
            b.pack_start(s['dev'], False, False, 0)
        elif key == 'pfl':
            b.pack_start(btn(T('AUS'), T('Alles Vorhören beenden'), T('Alles Vorhören beenden'), lambda: self.cmd('PFL OFF')), False, False, 2)
        elif key == 'master':
            s['lim'] = lbl('Limit 0 dB', 'rf-dim rf-small', xalign=0.5)
            s['lim'].set_tooltip_text(T('Begrenzer (Limiter)'))
            kit.quiet(s['lim'])
            b.pack_start(s['lim'], False, False, 4)
        s['root'] = b
        return s

    def tick_mixer(self, t):
        if not self.mixer_pane.get_visible():
            return
        players = t.get('players') or []
        meters = t.get('meters') or {}
        ins = t.get('inputs') or []
        for s in self.strip_list:
            k = s['key']
            if k == 'A':
                v, m = (players[0].get('fader', 1) if players else 1), meters.get('A')
            elif k == 'B':
                v, m = (players[1].get('fader', 1) if len(players) > 1 else 1), meters.get('B')
            elif k == 'C':
                v, m = (players[2].get('fader', 1) if len(players) > 2 else 1), meters.get('C')
            elif k == 'carts':
                v, m = t['carts'].get('fader', 1), meters.get('carts')
            elif k == 'pfl':
                v, m = t.get('pflLevel', 0.9), meters.get('pfl')
            elif k == 'master':
                v, m = t.get('master', 1), meters.get('master')
            else:
                i = s['input']
                if i < 0 or i >= len(ins):
                    continue
                v = ins[i].get('fader', 0.85)
                mi = meters.get('inputs') or []
                m = mi[i] if i < len(mi) else None
            s['fader'].sync(v)
            text(s['db'], fader_db(s['fader'].position))
            s['meter'].set(m)
            if s['on_btn'] is not None and s['input'] < len(ins):
                inp = ins[s['input']]
                s['on_btn'].show_state(inp.get('on'))
                label = T('AN') if inp.get('on') else T('AUS')
                if s['on_btn'].get_label() != label:
                    s['on_btn'].set_label(label)
                cls(s['on_btn'], 'rf-onair', bool(inp.get('on')))
                cls(s['root'], 'on', bool(inp.get('on')))
                dev = (inp.get('status') or '') if inp.get('connected') else (inp.get('status') or T('kein Gerät'))
                if inp.get('ducks'):
                    dev += ' · ' + T('senkt Musik ab')
                if inp.get('denoise'):
                    dev += ' · ' + T('Rauschfilter') + ' ' + str(inp.get('denoise'))
                osec = inp.get('openSecs') or 0
                if osec >= 15:
                    dev += ' · ' + F('an seit {0} s bei Musik', osec)
                text(s['dev'], dev)
                s['dev'].set_tooltip_text(dev or None)
            if s['lim'] is not None:
                lim = meters.get('limiter', 0)
                text(s['lim'], 'Limit ' + (num(lim) if lim < -0.1 else '0') + ' dB')
        text(self.mix_level, self.mix_level_text(t))
        text(self.mix_status, self.mix_status_text(t))
        d = t.get('duck', 0)
        text(self.duck, (F('Talkover aktiv: Musik {0} dB, abgesenkt durch „{1}“', num(d, 0), t.get('duckBy')) if t.get('duckBy') else F('Talkover aktiv: Musik {0} dB', num(d, 0))) if d < -0.5 else T('Talkover automatisch, sobald ein Mikro an ist.') if t.get('autoTalkover') else T('Automatisches Talkover ist aus.'))
