"""Systemsteuerung: links Bereiche, rechts Einstellungen. „OK“ speichert und schließt, „Übernehmen“ speichert und
lässt offen, „Abbrechen“ verwirft. Jedes Feld hat eine Beschriftung (Orca liest sie) und den Hinweis als Beschreibung."""
import copy, json, pathlib, re
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, num, parse_num

BASE = pathlib.Path(__file__).resolve().parent.parent

current = None

# (Kennung, Name, Symbol, Gruppe) – Gruppen stehen als Überschrift in der Liste, wie in den Windows-11-Einstellungen
SECTIONS_FULL = [
    ('audio', T('Audio-Ausgänge'), 'audio-speakers-symbolic', 'Sendung'), ('inputs', T('Mikrofone und Gäste'), 'audio-input-microphone-symbolic', 'Sendung'),
    ('talkover', 'Talkover', 'audio-volume-medium-symbolic', 'Sendung'), ('stream', 'Stream (Encoder)', 'network-wireless-symbolic', 'Sendung'),
    ('record', T('Aufnahme'), 'media-record-symbolic', 'Sendung'),
    ('automation', T('Playlist und Automation'), 'view-list-symbolic', 'Programm'), ('cartwall', 'Cartwall', 'view-grid-symbolic', 'Programm'),
    ('library', T('Bibliothek'), 'folder-music-symbolic', 'Programm'), 
    ('lautfm', T('laut.fm: Werbung und Nachrichten'), 'weather-overcast-symbolic', 'Dienste'), ('listeners', T('Hörerstatistik'), 'system-users-symbolic', 'Dienste'),
    ('remote', T('Tablet-Fernbedienung'), 'computer-symbolic', 'Dienste'),
    ('midi', T('Fernsteuerung (MIDI)'), 'audio-card-symbolic', 'Bedienung'), ('keys', T('Tastatur'), 'input-keyboard-symbolic', 'Bedienung'),
    ('look', T('Darstellung und Barrierefreiheit'), 'preferences-desktop-accessibility-symbolic', 'Bedienung'), ('language', 'Sprache / Language', 'preferences-desktop-locale-symbolic', 'Bedienung'),
    ('about', T('Über und Updates'), 'help-about-symbolic', 'Radiofrog'),
]
SECTIONS = [(k, n) for k, n, _i, _g in SECTIONS_FULL]
GROUPS = {'Sendung': T('Sendung'), 'Programm': T('Programm'), 'Dienste': T('Dienste'), 'Bedienung': T('Bedienung'), 'Radiofrog': 'Radiofrog'}


def open(app, section):
    global current
    if current is not None:
        if section:
            current.select(section)
        current.present()
        return
    current = Settings(app, section or 'audio')
    if app.set:
        current.init(app.set)
    else:
        app.send(type='settings.get')
    current.show_all()


def lautfm_active(w):
    if not w.get('LautfmFeaturesEnabled', True):
        return False
    return has_encoder(w)


def has_encoder(w):
    for s in w.get('Streams') or []:
        p = s.get('Provider') or 'auto'
        if p == 'lautfm' or (p == 'auto' and re.search(r'\.stream\.laut\.fm$', (s.get('Host') or '').strip(), re.I)):
            return True
    return False


def normalize_key(value):
    raw = re.sub(r'\s+', '', value or '')
    if not raw:
        return None
    parts = raw.split('+')
    key = parts[-1] if parts[-1] else '+'
    if raw.endswith('++'):
        parts = parts[:-2] + ['+']
        key = '+'
    mods = set()
    for p in parts[:-1]:
        m = {'strg': 'Ctrl', 'control': 'Ctrl', 'ctrl': 'Ctrl', 'alt': 'Alt', 'shift': 'Shift', 'umschalt': 'Shift', 'win': 'Win', 'windows': 'Win', 'super': 'Win', 'meta': 'Win'}.get(p.lower())
        if m is None:
            return None
        mods.add(m)
    aliases = {'space': 'Space', 'leertaste': 'Space', 'return': 'Enter', 'enter': 'Enter', 'eingabe': 'Enter', 'escape': 'Escape', 'esc': 'Escape', 'left': 'ArrowLeft',
               'right': 'ArrowRight', 'up': 'ArrowUp', 'down': 'ArrowDown', 'arrowleft': 'ArrowLeft', 'arrowright': 'ArrowRight', 'arrowup': 'ArrowUp', 'arrowdown': 'ArrowDown',
               'pageup': 'PageUp', 'pagedown': 'PageDown', 'bildauf': 'PageUp', 'bildab': 'PageDown', 'home': 'Home', 'pos1': 'Home', 'end': 'End', 'ende': 'End',
               'delete': 'Delete', 'entf': 'Delete', 'insert': 'Insert', 'einfg': 'Insert', 'tab': 'Tab', 'pause': 'Pause'}
    k = aliases.get(key.lower())
    if k is None:
        if len(key) == 1:
            k = key.upper()
        elif re.match(r'^f([1-9]|1\d|2[0-4])$', key, re.I):
            k = key.upper()
        else:
            return None
    return ''.join(m + '+' for m in ('Ctrl', 'Alt', 'Shift', 'Win') if m in mods) + k


class Settings(Gtk.Window):
    def __init__(self, app, section):
        super().__init__(title=T('Systemsteuerung'))
        cls(self, 'rf')
        self.app = app
        self.section = section
        self.p = None
        self.W = None
        self.key_error = None
        self.learn_cb = None
        self.last_midi = '–'
        self.map_sel = -1
        self.set_transient_for(app)
        self.set_default_size(1080, min(860, app.get_screen().get_height() - 60))
        self.set_position(Gtk.WindowPosition.CENTER_ON_PARENT)
        self.set_skip_taskbar_hint(True)
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.add(root)
        main = Gtk.Box()
        root.pack_start(main, True, True, 0)
        self.nav = Gtk.ListBox()
        self.nav.set_selection_mode(Gtk.SelectionMode.SINGLE)
        acc(self.nav, T('Bereiche'), T('Pfeiltasten wählen den Bereich, Tab springt zu den Einstellungen.'))
        self.nav_rows = {}
        last_group = None
        for key, name, icon, group in SECTIONS_FULL:
            if group != last_group:
                last_group = group
                # Gruppenüberschrift: nicht wählbar, die Pfeiltasten springen darüber
                h = Gtk.ListBoxRow()
                h.set_selectable(False)
                h.set_activatable(False)
                h.set_can_focus(False)
                hl = lbl(GROUPS[group], 'rf-dim')
                hl.set_margin_start(10)
                hl.set_margin_top(12)
                hl.set_margin_bottom(2)
                h.add(hl)
                acc(h, GROUPS[group], None, Atk.Role.HEADING)
                self.nav.add(h)
            r = Gtk.ListBoxRow()
            box = Gtk.Box(spacing=12)
            img = Gtk.Image.new_from_icon_name(icon, Gtk.IconSize.MENU)
            acc(img, '')
            box.pack_start(img, False, False, 0)
            l = lbl(name)
            box.pack_start(l, False, False, 0)
            box.set_margin_start(10)
            box.set_margin_end(10)
            box.set_margin_top(7)
            box.set_margin_bottom(7)
            r.add(box)
            r.key = key
            acc(r, name, GROUPS[group])
            self.nav.add(r)
            self.nav_rows[key] = r
        self.nav.connect('row-selected', self.nav_selected)
        nav_sc = kit.scrolled(self.nav)
        nav_sc.set_size_request(260, -1)
        nav_sc.set_hexpand(False)
        nav_sc.set_margin_start(12)
        main.pack_start(nav_sc, False, False, 0)
        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.heading = lbl('', 'rf-title')
        self.heading.set_margin_start(20)
        self.heading.set_margin_top(8)
        self.heading.set_margin_bottom(4)
        right.pack_start(self.heading, False, False, 0)
        self.body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        self.body.set_margin_start(20)
        self.body.set_margin_end(24)
        self.body.set_margin_bottom(20)
        self.scroll = kit.scrolled(self.body)
        right.pack_start(self.scroll, True, True, 0)
        main.pack_start(right, True, True, 0)
        foot = Gtk.Box(spacing=8)
        foot.set_margin_start(20)
        foot.set_margin_end(20)
        foot.set_margin_top(8)
        foot.set_margin_bottom(16)
        foot.pack_start(kit.btn(T('Geräte neu suchen'), None, None, lambda: (app.send(type='devices.refresh'), app.toast(T('Geräte werden neu gesucht …')))), False, False, 0)
        ok = kit.btn('OK', None, T('Speichert alle Bereiche und schließt die Systemsteuerung.'), lambda: self.save(True))
        cls(ok, 'suggested-action')
        ok.set_size_request(90, -1)
        apply = kit.btn(T('Übernehmen'), None, T('Speichert alle Bereiche, die Systemsteuerung bleibt offen.'), lambda: self.save(False))
        foot.pack_end(apply, False, False, 0)
        foot.pack_end(kit.btn(T('Abbrechen'), None, None, self.destroy), False, False, 0)
        foot.pack_end(ok, False, False, 0)
        root.pack_start(foot, False, False, 0)
        self.connect('key-press-event', lambda w, e: (self.destroy(), True)[-1] if e.keyval == Gdk.KEY_Escape else False)
        self.connect('destroy', self.closed)

    def closed(self, *_):
        global current
        self.app.send(type='midi.learnCancel')
        if current is self:
            current = None

    def init(self, p):
        self.p = p
        self.W = copy.deepcopy(p['settings'])
        self.update_lautfm_nav()
        self.select(self.section)
        GLib.idle_add(lambda: (self.nav_rows[self.section].grab_focus(), False)[-1])

    def select(self, section):
        self.section = section
        r = self.nav_rows.get(section)
        if r and self.nav.get_selected_row() is not r:
            self.nav.select_row(r)
        elif self.W is not None:
            self.render()

    def nav_selected(self, lb, r):
        if r is None:
            return
        self.section = r.key
        if self.W is not None:
            self.render()

    def on_payload(self, p):
        if self.W is None:
            self.init(p)
            return
        self.p = p
        self.W['LibraryFolders'] = p['settings'].get('LibraryFolders', [])
        self.render()

    def save(self, close):
        if self.W is None:
            return
        if self.key_error:
            self.app.say(self.key_error, True)
            kit.message(self, self.key_error, T('Tastenbelegung prüfen'))
            return
        self.app.send(type='settings.save', settings=self.W)
        if close:
            self.destroy()

    # ══════════════ Bausteine ══════════════
    def clear(self, title):
        for c in self.body.get_children():
            self.body.remove(c)
        text(self.heading, title)
        self.scroll.get_vadjustment().set_value(0)

    def hint(self, s, warn=False, into=None):
        l = lbl(s, 'rf-warn' if warn else 'rf-dim', wrap=True)
        l.set_max_width_chars(90)
        l.set_margin_bottom(8)
        (into or self.body).pack_start(l, False, False, 0)
        return l

    def H(self, s):
        l = lbl(s, 'rf-head')
        l.set_margin_top(16)
        l.set_margin_bottom(4)
        self.body.pack_start(l, False, False, 0)

    def labeled(self, label, widget, hint, into=None):
        into = into or self.body
        l = Gtk.Label(label=label, xalign=0)
        l.set_margin_top(6)
        l.set_mnemonic_widget(widget)
        into.pack_start(l, False, False, 0)
        acc(widget, label, hint)
        widget.set_halign(Gtk.Align.START)
        if isinstance(widget, (Gtk.Entry, Gtk.ComboBox)):
            widget.set_size_request(380, -1)
        into.pack_start(widget, False, False, 2)
        if hint:
            h = lbl(hint, 'rf-dim rf-small', wrap=True)
            h.set_max_width_chars(90)
            h.set_margin_bottom(6)
            kit.quiet(h)
            into.pack_start(h, False, False, 0)
        return widget

    def chk(self, label, value, setter, hint=None, into=None):
        c = Gtk.CheckButton(label=label)
        c.set_active(bool(value))
        c.connect('toggled', lambda w: setter(w.get_active()))
        if hint:
            acc(c, None, hint)
        into = into or self.body
        into.pack_start(c, False, False, 4)
        if hint:
            h = lbl(hint, 'rf-dim rf-small', wrap=True)
            h.set_margin_start(28)
            h.set_max_width_chars(90)
            kit.quiet(h)
            into.pack_start(h, False, False, 0)
        return c

    def txt(self, label, value, setter, hint=None, into=None, secret=False):
        e = Gtk.Entry()
        e.set_text(str(value if value is not None else ''))
        if secret:
            e.set_visibility(False)
            e.set_input_purpose(Gtk.InputPurpose.PASSWORD)
        e.connect('changed', lambda w: setter(w.get_text()))
        return self.labeled(label, e, hint, into)

    def numf(self, label, value, setter, lo, hi, hint=None, into=None, integer=False):
        e = Gtk.Entry()
        e.set_text(num(value, 3) if not integer else str(int(value)))
        e.set_width_chars(10)
        rng = f'Erlaubt: {num(lo, 3)} bis {num(hi, 3)}.'
        full_hint = ((hint + ' ') if hint else '') + rng

        def changed(w):
            x = parse_num(w.get_text())
            if x is not None and lo <= x <= hi:
                setter(int(round(x)) if integer else x)
                cls(w, 'rf-invalid', False)
                acc(w, None, full_hint)
            else:
                cls(w, 'rf-invalid')
                acc(w, None, T('ungültig. ') + rng)
        e.connect('changed', changed)
        self.labeled(label, e, full_hint, into)
        e.set_size_request(140, -1)
        return e

    def sel(self, label, opts, value, setter, hint=None, into=None):
        c = Gtk.ComboBoxText()
        ids = []
        for v, t in opts:
            c.append(str(v), t)
            ids.append(str(v))
        if not c.set_active_id(str(value if value is not None else '')):
            c.set_active(0)
        c.connect('changed', lambda w: setter(w.get_active_id()) if w.get_active_id() is not None else None)
        if getattr(self, '_refocus_label', None) == label:
            self._refocus_label = None
            GLib.idle_add(lambda: (c.grab_focus(), False)[-1])
        return self.labeled(label, c, hint, into)

    def folder(self, label, value, setter, title, placeholder=None):
        row = Gtk.Box(spacing=6)
        e = Gtk.Entry()
        e.set_text(value or '')
        e.set_size_request(380, -1)
        if placeholder:
            e.set_placeholder_text(placeholder)
        e.connect('changed', lambda w: setter(w.get_text()))
        b = Gtk.Button(label=T('Wählen …'))
        acc(b, label + T(' wählen'))

        def pick(*_):
            f = kit.choose(self, title, folder=True)
            if f:
                e.set_text(f[0])
        b.connect('clicked', pick)
        row.pack_start(e, False, False, 0)
        row.pack_start(b, False, False, 0)
        l = Gtk.Label(label=label, xalign=0)
        l.set_margin_top(6)
        l.set_mnemonic_widget(e)
        acc(e, label, (T('Leer: ') + placeholder) if placeholder else None)
        self.body.pack_start(l, False, False, 0)
        self.body.pack_start(row, False, False, 2)
        return e

    def button(self, label, action, into=None, name=None):
        b = kit.btn(label, name, None, action)
        b.set_halign(Gtk.Align.START)
        (into or self.body).pack_start(b, False, False, 4)
        return b

    def card(self, title, remove=None):
        b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        cls(b, 'rf-strip')
        b.set_margin_top(6)
        b.set_margin_bottom(8)
        acc(b, title, role=Atk.Role.PANEL)
        head = Gtk.Box()
        head.pack_start(lbl(title, 'rf-head'), False, False, 6)
        if remove:
            rb = kit.btn(T('Entfernen'), title + ' entfernen', None, remove)
            head.pack_end(rb, False, False, 0)
        b.pack_start(head, False, False, 4)
        inner = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        inner.set_margin_start(10)
        inner.set_margin_end(10)
        inner.set_margin_bottom(6)
        b.pack_start(inner, False, False, 0)
        b.set_halign(Gtk.Align.START)
        b.set_size_request(720, -1)
        self.body.pack_start(b, False, False, 0)
        return inner

    def devs(self, lst, *first):
        return list(first) + [(d.get('Id'), (d.get('Name') or d.get('Id')) + (' (Standard)' if d.get('IsDefault') else '')) for d in lst or []]

    # ══════════════ Bereiche ══════════════
    def render(self):
        if self.W is None:
            return
        title = dict(SECTIONS)[self.section]
        self.clear(title)
        getattr(self, 's_' + self.section)()
        self.body.show_all()
        for w in getattr(self, '_hidden', []):
            w.hide()
        self._hidden = []

    def hide_later(self, w):
        self._hidden = getattr(self, '_hidden', []) + [w]

    def s_audio(self):
        W, p = self.W, self.p
        self.hint(T('Radiofrog braucht kein Mischpult: Musik, Carts und Mikrofone werden in der Software gemischt. Der Sendeausgang ist das, was auf Sendung geht (und was du hörst). Fällt das Gerät aus, läuft der Stream trotzdem weiter. Unter Linux laufen alle Geräte über PipeWire oder PulseAudio.'))
        self.sel(T('Sendeausgang'), self.devs(p.get('outputs'), ('', T('Standardgerät des Systems')), ('none', T('Keiner – nur Stream/Aufnahme'))), W.get('OutputDevice'), lambda v: (W.__setitem__('OutputDevice', v), self.check_devices()))
        self.sel(T('Vorhören (PFL)'), self.devs(p.get('outputs'), ('', T('Aus'))), W.get('CueDevice'), lambda v: (W.__setitem__('CueDevice', v), self.check_devices()), T('Z. B. Kopfhörer am zweiten Ausgang. Ohne eigenes Gerät gibt es kein Vorhören.'))
        self.sel(T('Zweiter Abhörausgang'), self.devs(p.get('outputs'), ('', T('Aus'))), W.get('MonitorDevice'), lambda v: (W.__setitem__('MonitorDevice', v), self.check_devices()), T('Gibt das Sendesignal zusätzlich auf einem weiteren Gerät aus – praktisch für Kopfhörer von Gästen.'))
        self.dev_warn = self.hint('', True)
        acc(self.dev_warn, None, None, Atk.Role.ALERT)
        self.check_devices()
        self.numf(T('Puffer (Millisekunden)'), W.get('LatencyMs', 60), lambda v: W.__setitem__('LatencyMs', v), 20, 500, T('Kleiner = schneller, größer = stabiler. 60 ms passen meistens.'), integer=True)
        self.numf(T('Lautstärke Vorhören (0 bis 1)'), W.get('PflLevel', 0.9), lambda v: W.__setitem__('PflLevel', v), 0, 1)
        self.chk(T('Begrenzer im Summenausgang (kein Übersteuern bei −1 dBFS)'), W.get('Limiter', True), lambda v: W.__setitem__('Limiter', v))
        self.H(T('Sendepegel'))
        self.hint(T('Wie ein Sendeprozessor beim Radio: Radiofrog misst laufend die Lautheit der ganzen Sendung (Musik und Stimmen) und regelt sie weich auf den Zielwert – für Stream, Aufnahme und Abhören gleich. Pausen und Raumrauschen werden nicht hochgezogen.'))
        self.chk(T('Sendepegel automatisch angleichen'), W.get('Agc'), lambda v: W.__setitem__('Agc', v))
        self.numf(T('Ziel (LUFS)'), W.get('AgcTargetLufs', -14), lambda v: W.__setitem__('AgcTargetLufs', v), -24, -9, T('−14 ist üblich für Webradio und Streaming. Leiser: −16 bis −18.'))
        self.numf(T('Höchstens regeln um (± dB)'), W.get('AgcMaxDb', 4), lambda v: W.__setitem__('AgcMaxDb', v), 1, 12, T('Wie stark der Sendepegel nach oben und unten korrigiert werden darf. Klein (3 bis 4) lässt die Dynamik der Musik fast unberührt, groß gleicht stärker an, kann aber Stellen zu leise oder zu laut machen.'))

    def check_devices(self):
        if not getattr(self, 'dev_warn', None) or not self.p:
            return
        W = self.W
        default = next((d.get('Id') for d in self.p.get('outputs') or [] if d.get('IsDefault')), None)

        def eff(v):
            return default if not v or v == 'default' else v
        msgs = []
        if W.get('MonitorDevice') and W.get('OutputDevice') != 'none' and eff(W.get('MonitorDevice')) == eff(W.get('OutputDevice')):
            msgs.append(T('Der zweite Abhörausgang ist dasselbe Gerät wie der Sendeausgang. Die Sendung käme dort doppelt und versetzt heraus (Hall, übersteuert) – Radiofrog lässt ihn deshalb aus. Bitte „Aus“ oder ein anderes Gerät wählen.'))
        if W.get('CueDevice') and W.get('OutputDevice') != 'none' and eff(W.get('CueDevice')) == eff(W.get('OutputDevice')):
            msgs.append(T('Hinweis: Vorhören läuft über dieselben Lautsprecher wie die Sendung. Das geht nicht auf Sendung, ist aber im Studio zu hören. Besser: Kopfhörer an einem eigenen Ausgang.'))
        warn = ' '.join(msgs)
        if warn and warn != self.dev_warn.get_text():
            self.app.say(warn, True)
        text(self.dev_warn, warn)
        if warn:
            self.dev_warn.show()
        else:
            self.hide_later(self.dev_warn) if not self.dev_warn.get_mapped() else self.dev_warn.hide()

    def s_inputs(self):
        W, p = self.W, self.p
        self.hint(T('Jede Person bekommt ein eigenes Mikrofon (z. B. USB-Mikrofon oder Headset) – Radiofrog mischt sie wie ein Pult. Gäste aus der Ferne: Discord, Teams oder Zoom auf ein eigenes Wiedergabegerät stellen und hier als „Wiedergabe mitschneiden“ eintragen (unter Linux: den Monitor des Geräts). Damit die Gäste die Sendung hören, das Sendesignal über den zweiten Abhörausgang als Mikrofon in das Konferenzprogramm geben.'))
        self.H(T('Discord, Teams, Zoom'))
        self.hint(T('Ein Klick legt ein virtuelles Kabel an: ein Ausgabegerät „Radiofrog-Discord“. Stelle in Discord unter Sprache und Video dieses Gerät als Ausgabe ein – dann sind die Stimmen im Eingang Aux / Gäste zu hören und gehen auf Sendung. Es ist kein Zusatzprogramm nötig; das Kabel bleibt bis zum Abmelden bestehen.'))
        self.body.pack_start(kit.btn(T('Discord-Kabel einrichten'), T('Discord-Kabel einrichten'), T('Legt das Ausgabegerät Radiofrog-Discord an und schaltet den Aux-Eingang darauf'), lambda: self.app.send(type='audio.cable')), False, False, 4)
        for i, c in enumerate(W.get('Inputs') or []):
            inner = self.card((T('Kanal ') + str(i + 1) + ((': ' + c['Name']) if (c.get('Name') or '').strip() else '')) if i < 4 else 'Aux: ' + (c.get('Name') or ''))
            self.chk(T('Kanal benutzen'), c.get('Enabled'), lambda v, c=c: c.__setitem__('Enabled', v), None, inner)
            self.txt('Name', c.get('Name'), lambda v, c=c: c.__setitem__('Name', v), 'Z. B. Moderation, Gast 1', inner)

            def loop(v, c=c):
                self._refocus_label = T('Quelle')
                c['Loopback'] = v == 'true'
                c['Device'] = ''
                if c['Loopback']:
                    c['Ducks'] = False
                    if not c.get('Denoise'):
                        c['Denoise'] = 2
                GLib.idle_add(lambda: (self.render(), False)[-1])
            self.sel(T('Quelle'), [('false', T('Mikrofon / Line-Eingang')), ('true', T('Wiedergabe mitschneiden (Gäste per Discord, Teams, Zoom …)'))], 'true' if c.get('Loopback') else 'false', loop, None, inner)
            if c.get('Loopback'):
                devices = [d for d in p.get('captures') or [] if (d.get('Id') or '').endswith('.monitor')]
                opts = self.devs(devices, ('', T('Monitor des Standardausgangs')))
            else:
                devices = [d for d in p.get('captures') or [] if not (d.get('Id') or '').endswith('.monitor')]
                opts = self.devs(devices, ('', T('Standardmikrofon des Systems')))
            self.sel(T('Gerät'), opts, c.get('Device'), lambda v, c=c: c.__setitem__('Device', v), None, inner)
            self.numf(T('Vorverstärkung (dB)'), c.get('GainDb', 0), lambda v, c=c: c.__setitem__('GainDb', v), -20, 30, None, inner)
            self.chk(T('Talkover: Musik absenken, wenn dieser Kanal an ist'), c.get('Ducks'), lambda v, c=c: c.__setitem__('Ducks', v), T('Ist das an, wird die Musik immer leiser, sobald dieser Kanal AN ist – auch wenn gerade niemand spricht. Für Gäste-Leitungen (Discord, Teams, Zoom) besser aus. Welcher Kanal gerade absenkt, steht im Mischpult unter den Reglern.'), inner)
            self.sel(T('Rauschfilter'), [('0', T('Aus')), ('1', T('Leicht')), ('2', T('Mittel (empfohlen für Discord)')), ('3', T('Stark'))], str(int(c.get('Denoise') or 0)), lambda v, c=c: c.__setitem__('Denoise', int(v)), T('Nimmt gleichbleibendes Rauschen heraus und dämpft Atmen und Tastaturklappern in den Sprechpausen. Was gleichzeitig mit der Stimme klingt, bleibt hörbar. Stärker = mehr Wirkung, aber die Stimme klingt etwas dünner.'), inner)
            self.chk(T('Beim Start gleich einschalten'), c.get('StartOn'), lambda v, c=c: c.__setitem__('StartOn', v), None, inner)
        self.H(T('Eigene Stimme im Kopfhörer'))
        self.hint(T('Radiofrog mischt im Computer – deine Stimme käme dadurch etwa eine Zehntelsekunde verspätet im Kopfhörer an und klingt wie ein Echo. Besser: dich selbst verzögerungsfrei über das Audio-Interface hören (z. B. „Direct Monitor“ am Focusrite oder den Kopfhörerausgang am USB-Mikrofon). Stream und Aufnahme enthalten die Mikrofone immer; Gäste (Aux) hörst du weiterhin.'))
        self.chk(T('Eigene Mikrofone trotzdem im Sendeausgang (Kopfhörer) mithören'), W.get('MonitorMics'), lambda v: W.__setitem__('MonitorMics', v), T('Nur sinnvoll ohne Direct Monitor – dann hörst du dich mit Verzögerung.'))
        self.chk(T('Zweiter Abhörausgang: Musik nur auf Tastendruck (für Discord/Gast über virtuelles Audiokabel)'), W.get('GuestFeedByKey'), lambda v: W.__setitem__('GuestFeedByKey', v), T('Der zweite Ausgang überträgt dann nur deine Mikrofone (nie die Gäste-Leitung Aux – so hört der Gast sich nicht selbst). Die Musik und die Carts kommen erst dazu, wenn du den Befehl „Musik für den Gast an/aus“ (GUESTMUSIC ON/OFF) auslöst – am besten auf eine Taste legen (Einstellungen › Tasten). Aus = der zweite Ausgang bekommt wie bisher alles.'))
        self.H(T('Mikrofon-Automatik'))
        self.hint(T('Hebt leise Stimmen weich auf Sprechlautstärke an und bremst laute ab – jedes Mikrofon für sich. Sprechpausen bleiben leise.'))
        self.chk(T('Mikrofone automatisch angleichen'), W.get('MicAgc'), lambda v: W.__setitem__('MicAgc', v))
        self.numf(T('Ziel für Stimmen (LUFS)'), W.get('MicAgcTargetLufs', -18), lambda v: W.__setitem__('MicAgcTargetLufs', v), -26, -12, T('−18 passt meist; die Summen-Automatik bringt danach alles auf den Sendepegel.'))
        self.numf(T('Eingangspuffer (Millisekunden)'), W.get('InputLatencyMs', 30), lambda v: W.__setitem__('InputLatencyMs', v), 10, 200, T('Bei Aussetzern erhöhen.'))

    def s_talkover(self):
        W = self.W
        self.hint(T('Sobald ein Mikrofon an ist, wird die Musik (Player und Carts) weich abgesenkt – wie ein Moderationspult mit Ducking.'))
        self.chk(T('Automatisch absenken, wenn ein Mikrofon an ist'), W.get('AutoTalkover'), lambda v: W.__setitem__('AutoTalkover', v))
        self.numf(T('Absenkung (dB)'), W.get('TalkoverDb', -12), lambda v: W.__setitem__('TalkoverDb', v), -40, 0)
        self.numf(T('Absenken in (Sekunden)'), W.get('TalkoverAttack', 0.3), lambda v: W.__setitem__('TalkoverAttack', v), 0.01, 3)
        self.numf(T('Zurück in (Sekunden)'), W.get('TalkoverRelease', 0.8), lambda v: W.__setitem__('TalkoverRelease', v), 0.05, 5)
        self.H(T('Mikrofon vergessen?'))
        self.hint(T('Radiofrog warnt, wenn ein Mikrofon (Kanal 1 bis 4) länger an ist, während Musik läuft – als Meldung, die der Screenreader sofort vorliest, und rot im Mischpult. Danach erinnert es jede Minute neu. Gäste-Leitungen zählen nicht.'))
        self.numf(T('Warnen nach (Sekunden, 0 = nie)'), W.get('MicOpenWarnSeconds', 60), lambda v: W.__setitem__('MicOpenWarnSeconds', int(v)), 0, 600)

    def update_lautfm_nav(self):
        if self.W is None:
            return
        r = self.nav_rows['lautfm']
        on = lautfm_active(self.W)
        r.set_visible(on)
        if self.section == 'lautfm' and not on:
            self.section = 'stream'

    def s_stream(self):
        W = self.W
        integ = self.chk(T('laut.fm-Funktionen aktivieren'), W.get('LautfmFeaturesEnabled', True), lambda v: (W.__setitem__('LautfmFeaturesEnabled', v), self.update_lautfm_nav()), T('Schaltet automatische Titelwarnungen, Werbung und Nachrichten gemeinsam ein oder aus. Der Encoder bleibt nutzbar. Mit Übernehmen wirksam.'))
        if not has_encoder(W):
            self.hide_later(integ)
        self.hint(T('Radiofrog sendet direkt an Icecast- oder Shoutcast-Server – kein zusätzliches Programm nötig. Für laut.fm: Zugangsdaten aus der laut.fm-Verwaltung (Live-Sendung) eintragen, Mountpoint = Stationsname.'))
        self.H(T('Stille-Alarm'))
        self.chk(T('Warnen, wenn auf Sendung nichts zu hören ist'), W.get('SilenceAlarm', True), lambda v: W.__setitem__('SilenceAlarm', v), T('Gilt, solange ein Stream oder die Aufnahme läuft. Radiofrog sagt die Warnung sofort an (Sprache und Braille) und wiederholt sie alle 30 Sekunden. Abgerissene Streams werden ebenfalls gemeldet.'))
        self.numf(T('Warnen nach (Sekunden Stille)'), W.get('SilenceSeconds', 15), lambda v: W.__setitem__('SilenceSeconds', v), 3, 120, integer=True)
        self.numf(T('Als Stille gilt leiser als (dB)'), W.get('SilenceDb', -50), lambda v: W.__setitem__('SilenceDb', v), -80, -20, T('Standard −50 dB. Bei leisem Hintergrundrauschen ggf. höher stellen.'))
        self.chk(T('Stille-Retter: bei Stille selbst den nächsten Titel starten'), W.get('SilenceRescue', False), lambda v: W.__setitem__('SilenceRescue', v), T('Nur wenn ein Encoder (Stream) verbunden ist und kein Mikrofon offen ist. Radiofrog startet den nächsten Titel der Playlist; ist keiner da, kommt ein zufälliger Titel aus dem Musikautomatik-Ordner oder der Bibliothek dazu. Radiofrog sagt an, was gestartet wurde.'))
        self.numf(T('Stille-Retter greift nach (Sekunden Stille)'), W.get('SilenceRescueSeconds', 20), lambda v: W.__setitem__('SilenceRescueSeconds', v), 5, 300, integer=True)
        self.H('Streams')
        streams = W.setdefault('Streams', [])
        if not streams:
            self.hint(T('Noch kein Stream eingerichtet.'))
        for s in list(streams):
            inner = self.card(s.get('Name') or 'Stream', lambda s=s: (streams.remove(s), self.render()))
            self.txt('Name', s.get('Name'), lambda v, s=s: s.__setitem__('Name', v), None, inner)
            self.chk(T('Mit „Stream an“ (Kopfleiste / MIDI) starten'), s.get('Enabled', True), lambda v, s=s: s.__setitem__('Enabled', v), None, inner)
            self.sel('Server', [('icecast', 'Icecast 2 (auch laut.fm)'), ('shoutcast', 'Shoutcast 1/2 (Legacy)')], s.get('Server', 'icecast'), lambda v, s=s: s.__setitem__('Server', v), None, inner)
            refs = {}

            def check_mount(fix, s=s, refs=refs):
                m = re.match(r'^([a-z0-9_-]+)\.stream\.laut\.fm$', (s.get('Host') or '').strip(), re.I)
                want = '/' + m.group(1).lower() if m else None
                if want and fix and (not (s.get('Mount') or '').strip() or re.match(r'^/?live$', s['Mount'].strip(), re.I)):
                    s['Mount'] = want
                    if refs.get('mount') and refs['mount'].get_text() != want:
                        refs['mount'].set_text(want)
                bad = want is not None and ('/' + (s.get('Mount') or '').strip().lstrip('/')).lower() != want
                w = refs.get('warn')
                if w:
                    msg = F('Bei laut.fm muss der Mountpoint „{0}“ heißen (Stationsname) – sonst lehnt der Server ab.', want) if bad else ''
                    if msg and msg != w.get_text():
                        self.app.say(msg, True)
                    text(w, msg)
                    w.set_visible(bad)

            def host(v, s=s, f=check_mount):
                s['Host'] = v
                f(True)
                self.update_lautfm_nav()
                integ.set_visible(has_encoder(W))
            self.sel(T('Anbieter'), [('auto', T('Automatisch erkennen')), ('lautfm', 'laut.fm'), ('generic', T('Anderer Anbieter'))], s.get('Provider', 'auto'),
                     lambda v, s=s: (s.__setitem__('Provider', v), self.update_lautfm_nav(), integ.set_visible(has_encoder(W))), None, inner)
            self.txt(T('Server-Adresse'), s.get('Host'), host, 'Z. B. meinsender.stream.laut.fm', inner)
            self.numf('Port', s.get('Port', 8080), lambda v, s=s: s.__setitem__('Port', v), 1, 65535, None, inner, integer=True)
            refs['mount'] = self.txt('Mountpoint', s.get('Mount'), lambda v, s=s, f=check_mount: (s.__setitem__('Mount', v), f(False)), T('Nur Icecast. Bei laut.fm der Stationsname, z. B. /meinsender.'), inner)
            refs['warn'] = lbl('', 'rf-warn', wrap=True)
            acc(refs['warn'], None, None, Atk.Role.ALERT)
            inner.pack_start(refs['warn'], False, False, 0)
            check_mount(False)
            if not refs['warn'].get_text():
                self.hide_later(refs['warn'])
            self.txt(T('Benutzer'), s.get('User'), lambda v, s=s: s.__setitem__('User', v), 'Meist „source“.', inner)
            self.txt(T('Passwort'), s.get('Password'), lambda v, s=s: s.__setitem__('Password', v), T('Wird verschlüsselt gespeichert.'), inner, secret=True)
            self.sel('Format', [('mp3', 'MP3'), ('aac', 'AAC (ADTS)')], s.get('Format', 'mp3'), lambda v, s=s: s.__setitem__('Format', v), None, inner)
            self.sel('Bitrate', [('96', '96 kbit/s'), ('128', '128 kbit/s'), ('160', '160 kbit/s'), ('192', '192 kbit/s'), ('256', T('256 kbit/s (nur MP3)')), ('320', T('320 kbit/s (nur MP3)'))],
                     str(s.get('Bitrate', 128)), lambda v, s=s: s.__setitem__('Bitrate', int(v)), None, inner)
            self.txt(T('Sendername'), s.get('StationName'), lambda v, s=s: s.__setitem__('StationName', v), None, inner)
            self.txt('Genre', s.get('Genre'), lambda v, s=s: s.__setitem__('Genre', v), None, inner)
            self.txt(T('Webseite'), s.get('Url'), lambda v, s=s: s.__setitem__('Url', v), None, inner)
            self.chk(T('In Verzeichnissen anzeigen (öffentlich)'), s.get('Public'), lambda v, s=s: s.__setitem__('Public', v), None, inner)
            self.chk(T('Titel an den Server senden'), s.get('SendMetadata', True), lambda v, s=s: s.__setitem__('SendMetadata', v), None, inner)
            self.txt(T('Titelanzeige'), s.get('MetaTemplate'), lambda v, s=s: s.__setitem__('MetaTemplate', v), T('%a = Interpret, %t = Titel'), inner)
            inner.pack_start(lbl(T('Nicht als Titel senden:')), False, False, 4)
            skip = kit.Flow(8)
            acc(skip, T('Nicht als Titel senden'))
            types = s.setdefault('MetaSkipTypes', [])
            for typ, name in (('jingle', 'Jingles'), ('ad', T('Werbung')), ('news', T('Nachrichten')), ('voice', T('Wort')), ('other', T('Sonstiges')), ('music', T('Musik'))):
                cb = Gtk.CheckButton(label=name)
                cb.set_active(typ in types)
                acc(cb, name + T(' nicht als Titel senden'))
                cb.connect('toggled', lambda w, typ=typ, types=types: (types.append(typ) if w.get_active() and typ not in types else types.remove(typ) if not w.get_active() and typ in types else None))
                skip.add(cb)
            inner.pack_start(skip, False, False, 0)
            self.sel(T('Stattdessen anzeigen'), [('keep', T('Letzten Titel stehen lassen')), ('station', T('Sendername')), ('text', T('Eigenen Text'))], s.get('MetaOnSkip', 'keep'), lambda v, s=s: s.__setitem__('MetaOnSkip', v), T('Gilt für die oben ausgeschlossenen Arten. Carts senden nie Titel.'), inner)
            self.txt(T('Eigener Text'), s.get('MetaSkipText'), lambda v, s=s: s.__setitem__('MetaSkipText', v), T('Nur bei „Eigenen Text“, z. B. „Mein Sender – Die besten Hits“.'), inner)
            self.chk(T('Bei Abbruch automatisch neu verbinden'), s.get('AutoReconnect', True), lambda v, s=s: s.__setitem__('AutoReconnect', v), None, inner)
            self.numf(T('Live-Puffer (Sekunden, nur laut.fm)'), s.get('LiveBuffer', 0), lambda v, s=s: s.__setitem__('LiveBuffer', int(v)), 0, 90, T('0 = Standard (15 s). Sonst 15 bis 90: größer übersteht wackelige Leitungen besser, Hörer hören dich aber später.'), inner, integer=True)
            self.chk(T('Laufenden AutoDJ-Titel nicht abschneiden (nur laut.fm)'), s.get('WaitForSongEnd', False), lambda v, s=s: s.__setitem__('WaitForSongEnd', v), T('Du gehst erst nach Ende des Titels auf Sendung – unter Umständen einen ganzen Song später.'), inner)

            def clone(s=s):
                # Kopie mit allen Einstellungen, aber eigener Kennung – danach nur noch Name und Mountpoint anpassen
                import copy, uuid
                c = copy.deepcopy(s)
                c['Id'] = uuid.uuid4().hex[:8]
                c['Name'] = (s.get('Name') or 'Stream') + T(' (Kopie)')
                streams.insert(streams.index(s) + 1, c)
                self.render()
                self.app.say(F('Stream geklont: {0}. Passe Name und Mountpoint an.', c['Name']))
            self.button(T('Diesen Stream klonen'), clone, inner, F('Stream {0} klonen', s.get('Name') or ''))

        def add():
            streams.append({'Name': 'Stream ' + str(len(streams) + 1), 'StationName': (W.get('StationName') or '').strip() or 'Radiofrog', 'Enabled': True, 'Server': 'icecast',
                            'Provider': 'auto', 'Port': 8080, 'Mount': '/live', 'User': 'source', 'Format': 'mp3', 'Bitrate': 128, 'SendMetadata': True, 'AutoReconnect': True,
                            'MetaTemplate': '%a - %t', 'MetaSkipTypes': ['jingle', 'ad', 'news', 'voice', 'other'], 'MetaOnSkip': 'keep'})
            self.render()
            self.app.say(T('Stream hinzugefügt'))
        self.button(T('+ Stream hinzufügen'), add)

    def s_lautfm(self):
        W = self.W
        self.H(T('Werbung bei Live-Sendungen'))
        self.hint(T('laut.fm verlangt bei Live-Sendungen einen Werbe-Trigger pro halber Stunde, mit mindestens 15 Minuten Abstand. Danach spielt laut.fm jedem Hörer bis zu drei Werbungen (max. 100 Sekunden) ein. Radiofrog zeigt oben, wann die Werbung fällig ist, und löst sie per Knopf „Werbung“ aus (oder Befehl ADBREAK für MIDI/Tastatur). Schaltet sich laut.fm selbst ein: 50 Minuten nach dem letzten Trigger wird für den nächsten Titelwechsel vorgemerkt, nach 60 Minuten hart eingefügt.'))
        self.hint(T('Werbe-Trigger im Titel: Enthält Titel oder Interpret einer Datei AD_BREAK, AD_BREAK_BEFORE, AD_BREAK_AFTER oder START_AD_BREAK (z. B. „AD_BREAK Superradio Jingle“), ist der Titel selbst der Trigger. Radiofrog schickt seine Titelanzeige dann immer an laut.fm – auch bei Jingles – und zählt die halbe Stunde als erledigt. Bei AD_BREAK_AFTER kommt die Werbung nach dem Titel, sonst davor. laut.fm entfernt das Trigger-Wort aus der Anzeige.'))
        self.chk(T('Werbe-Erinnerung und Knopf anzeigen'), W.get('AdEnabled'), lambda v: W.__setitem__('AdEnabled', v))
        self.chk(T('Nur erinnern, wenn ein Stream verbunden ist'), W.get('AdOnlyWhenLive'), lambda v: W.__setitem__('AdOnlyWhenLive', v))
        self.numf(T('Erinnern ab (Minuten vor Ende der halben Stunde)'), W.get('AdWarnMinutes', 10), lambda v: W.__setitem__('AdWarnMinutes', v), 1, 25, integer=True)
        self.chk(T('Automatisch: fällige Werbung beim nächsten Titelwechsel auslösen'), W.get('AdAuto'), lambda v: W.__setitem__('AdAuto', v), T('In der letzten Minute einer halben Stunde löst Radiofrog sofort aus, falls noch nichts gelaufen ist.'))
        self.sel(T('Auslösen über'), [('auto', T('laut.fm-Werbeschnittstelle, sonst Titel „START_AD_BREAK“ (empfohlen)')), ('api', T('Nur laut.fm-Werbeschnittstelle')), ('meta', T('Nur Titel „START_AD_BREAK“'))], W.get('AdMethod', 'auto'), lambda v: W.__setitem__('AdMethod', v), T('Die Schnittstelle nutzt die Live-Zugangsdaten aus „Stream (Encoder)“.'))
        row = Gtk.Box(spacing=6)
        e = Gtk.Entry()
        e.set_text(W.get('AdTriggerFile') or '')
        e.set_size_request(380, -1)
        e.connect('changed', lambda w: W.__setitem__('AdTriggerFile', w.get_text()))
        b = Gtk.Button(label=T('Wählen …'))
        acc(b, T('Audio beim Auslösen wählen'))
        b.connect('clicked', lambda *_: (lambda f: e.set_text(f[0]) if f else None)(kit.choose(self, T('Audio zum Werbe-Trigger'), filters=kit.AUDIO_FILTER)))
        row.pack_start(e, False, False, 0)
        row.pack_start(b, False, False, 0)
        l = Gtk.Label(label=T('Audio beim Auslösen (optional)'), xalign=0)
        l.set_mnemonic_widget(e)
        acc(e, T('Audio beim Auslösen (optional)'), T('Z. B. Jingle „Gleich geht’s weiter“'))
        self.body.pack_start(l, False, False, 4)
        self.body.pack_start(row, False, False, 0)
        self.H(T('laut.fm-Nachrichten'))
        self.hint(T('Der Knopf „Nachrichten“ lädt die aktuelle Ausgabe von laut.fm und plant sie als Nächstes ein (oder spielt sie sofort). Dafür brauchst du den Stationsnamen und den API-Schlüssel – du kannst auch die ganze Adresse von laut.fm in das Feld „Station“ einfügen, Radiofrog trennt sie.'))
        refs = {}

        def station(v):
            m = re.match(r'^https?://([^:@/]+):([^@/]+)@api\.radioadmin\.laut\.fm(?:/news/([123]))?', v.strip(), re.I)
            if m:
                import urllib.parse
                W['LautfmStation'] = urllib.parse.unquote(m.group(1))
                W['LautfmKey'] = urllib.parse.unquote(m.group(2))
                if m.group(3):
                    W['NewsKind'] = int(m.group(3))

                def fill():
                    refs['st'].set_text(W['LautfmStation'])
                    refs['key'].set_text(W['LautfmKey'])
                    refs['kind'].set_active_id(str(W.get('NewsKind', 1)))
                    self.app.toast(T('Station und API-Schlüssel übernommen.'))
                GLib.idle_add(lambda: (fill(), False)[-1])
                return
            W['LautfmStation'] = v
        refs['st'] = self.txt('Station', W.get('LautfmStation'), station, 'Z. B. hitradiod1')
        refs['key'] = self.txt(T('API-Schlüssel'), W.get('LautfmKey'), lambda v: W.__setitem__('LautfmKey', v), T('Wird verschlüsselt gespeichert.'), secret=True)
        refs['kind'] = self.sel(T('Standard'), [('1', T('Nachrichten + Wetter (etwa 3 Minuten)')), ('2', T('Nur Nachrichten (etwa 2,5 Minuten)')), ('3', T('Nur Wetter (etwa 30 Sekunden)'))], str(W.get('NewsKind', 1)), lambda v: W.__setitem__('NewsKind', int(v)))

    def s_listeners(self):
        W = self.W
        c = W.setdefault('Listeners', {})
        self.hint(T('Zeigt, wie viele Hörer gerade zuhören. Entweder fragt Radiofrog deinen eigenen Icecast-Server ab (mit dem Admin-Zugang) oder die öffentliche Schnittstelle von laut.fm. Das Fenster öffnest du unter Live → Hörerstatistik, die Zahl vorlesen lässt du dir mit Strg+Umschalt+H.'))

        def source(v):
            c['Source'] = v
            GLib.idle_add(lambda: (self.render(), False)[-1])
        self.sel(T('Quelle'), [('icecast', T('Eigener Icecast-Server')), ('lautfm', 'laut.fm')], c.get('Source', 'icecast'), source)
        if c.get('Source') == 'lautfm':
            self.txt(T('laut.fm-Stationsname'), c.get('Station'), lambda v: c.__setitem__('Station', v.strip()), T('Der Name aus der Adresse, z. B. meinradio bei laut.fm/meinradio. Leer = der Name aus den laut.fm-Einstellungen.'))
        else:
            self.txt(T('Server (Adresse)'), c.get('Host'), lambda v: c.__setitem__('Host', v.strip()), T('Zum Beispiel radio.example.org – ohne http://'))
            self.numf(T('Port'), c.get('Port', 8000), lambda v: c.__setitem__('Port', int(v)), 1, 65535, None, None, True)
            self.chk(T('Verschlüsselte Verbindung (https) verwenden'), c.get('Https'), lambda v: c.__setitem__('Https', v))
            self.txt(T('Admin-Benutzer'), c.get('AdminUser', 'admin'), lambda v: c.__setitem__('AdminUser', v.strip()), T('Meist admin'))
            self.txt(T('Admin-Kennwort'), c.get('AdminPassword'), lambda v: c.__setitem__('AdminPassword', v), T('Wird gespeichert und nicht angezeigt.'), None, True)
            self.txt(T('Mountpoint'), c.get('Mount', '/live'), lambda v: c.__setitem__('Mount', v.strip()), T('Zum Beispiel /live. Leer = alle Mountpoints zusammen zählen.'))
        self.H(T('Überwachung'))
        self.chk(T('Hörer regelmäßig prüfen und Änderungen ansagen'), c.get('Watch'), lambda v: c.__setitem__('Watch', v))
        self.numf(T('Prüfung alle … Sekunden'), c.get('IntervalSec', 30), lambda v: c.__setitem__('IntervalSec', int(v)), 10, 600, None, None, True)
        self.chk(T('Neue und gegangene Hörer ansagen'), c.get('AnnounceChanges', True), lambda v: c.__setitem__('AnnounceChanges', v))
        import listeners
        self.button(T('Hörerstatistik-Fenster öffnen'), lambda: listeners.Listeners.show(self.app))
        self.hint(T('Nach dem Eintragen mit Übernehmen speichern und dann das Fenster öffnen: Es fragt sofort ab und zeigt, ob der Zugang stimmt.'))

    def s_remote(self):
        W = self.W
        self.hint(T('Mit der Fernbedienung bedienst du Radiofrog von einem Tablet im selben WLAN aus: Playlist, Player, Cartwall, Mikrofone, Notizen, Musikdatenbank und Hörerzahl. Der Ton bleibt auf diesem Rechner. Auf dem Tablet gibst du die Adresse dieses Rechners ein und koppelst es einmal mit der PIN. Einstellungen und Dateidialoge sind auf dem Tablet gesperrt.'))
        self.chk(T('Tablet-Fernbedienung einschalten'), W.get('RemoteEnabled', False), lambda v: W.__setitem__('RemoteEnabled', v), T('Erst nach Übernehmen aktiv. Die Verbindung ist nicht verschlüsselt; benutze sie nur in deinem eigenen, vertrauenswürdigen Netzwerk. Windows fragt beim ersten Einschalten, ob die Firewall den Zugriff im privaten Netzwerk zulassen soll.'))
        self.numf(T('Port'), W.get('RemotePort', 8787), lambda v: W.__setitem__('RemotePort', int(v)), 1024, 65535, T('Standard 8787.'), None, True)
        self.H(T('Verbindung'))
        self.remote_addr = lbl(T('Noch nicht abgefragt.'), None, wrap=True, selectable=True)
        acc(self.remote_addr, T('Adresse für das Tablet'))
        self.body.pack_start(self.remote_addr, False, False, 2)
        self.remote_pin = lbl('', None, wrap=True, selectable=True)
        acc(self.remote_pin, T('PIN zum Koppeln'))
        self.body.pack_start(self.remote_pin, False, False, 2)
        self.remote_info = lbl('', 'rf-dim', wrap=True)
        acc(self.remote_info, T('Status der Fernbedienung'))
        self.body.pack_start(self.remote_info, False, False, 2)
        tools = Gtk.Box(spacing=8)
        self.body.pack_start(tools, False, False, 4)
        self.button(T('Neue PIN erzeugen'), lambda: self.app.send(type='remote.newPin'), tools)
        self.button(T('Alle Tablets abmelden'), lambda: (self.app.send(type='remote.revoke'), self.app.toast(T('Alle Tablets abgemeldet.'))), tools)
        self.button(T('Aktualisieren'), lambda: self.app.send(type='remote.state'), tools)
        self.app.send(type='remote.state')

    def on_remote(self, m):
        if not getattr(self, 'remote_addr', None) or not self.remote_addr.get_parent():
            return
        urls = m.get('urls') or []
        kit.text(self.remote_addr, (T('Adresse im Tablet-Browser oder in der Radiofrog-App: ') + '  '.join(urls)) if m.get('enabled') and urls else T('Ausgeschaltet. Einschalten und Übernehmen, dann erscheint hier die Adresse.') if not m.get('enabled') else T('Keine Netzwerkadresse gefunden. Ist der Rechner mit dem WLAN oder LAN verbunden?'))
        kit.text(self.remote_pin, (T('PIN: ') + ' '.join(m.get('pin') or '')) if m.get('enabled') and m.get('pin') else '')
        err = m.get('error')
        kit.text(self.remote_info, err or (F('Läuft auf Port {0}. {1} Tablet(s) verbunden, {2} gekoppelt.', m.get('port'), m.get('clients', 0), m.get('paired', 0)) if m.get('running') else ''))

    def s_record(self):
        W = self.W
        rec = W.setdefault('Recorder', {})
        self.hint(T('Schneidet das Sendesignal mit (Kopfleiste „REC“ oder Befehl RECORD ON/OFF).'))

        def r_key():
            keys = W.setdefault('Keys', {})
            prev = keys.get('R')
            if prev and prev not in ('RECORD ON/OFF', 'RECORD START/STOP'):
                self.app.say(T('R ist bereits belegt. Bitte unter Tastatur prüfen und dort ändern.'), True)
                return
            keys['R'] = 'RECORD ON/OFF'
            self.app.say(T('R schaltet nach dem Speichern die Aufnahme ein und aus. In Textfeldern bleibt R ein Buchstabe.'))
        self.button(T('R als Aufnahmetaste einrichten'), r_key)
        self.folder(T('Ordner'), rec.get('Folder'), lambda v: rec.__setitem__('Folder', v), T('Ordner für Aufnahmen'), T('Musik/Radiofrog Aufnahmen'))
        self.sel('Format', [('mp3', 'MP3'), ('aac', 'AAC'), ('wav', T('WAV (unkomprimiert)'))], rec.get('Format', 'mp3'), lambda v: rec.__setitem__('Format', v))
        self.sel('Bitrate', [('128', '128 kbit/s'), ('192', '192 kbit/s'), ('256', '256 kbit/s'), ('320', '320 kbit/s')], str(rec.get('Bitrate', 256)), lambda v: rec.__setitem__('Bitrate', int(v)))
        self.chk(T('Zur vollen Stunde neue Datei beginnen'), rec.get('SplitHourly'), lambda v: rec.__setitem__('SplitHourly', v))
        self.chk(T('Cue-Datei mit den Titelzeiten anlegen'), rec.get('Cue'), lambda v: rec.__setitem__('Cue', v), T('Legt neben jeder Aufnahme eine gleichnamige .cue-Datei an. Sie enthält zu jedem Titel Interpret, Titel und die genaue Startzeit, damit Player wie Winamp, foobar2000 oder VLC beim Abspielen den richtigen Titel anzeigen.'))

    def s_automation(self):
        W = self.W
        self.numf(T('„Weiter“ blendet aus in (Sekunden)'), W.get('NextFade', 1.5), lambda v: W.__setitem__('NextFade', v), 0, 10)
        self.numf(T('Stopp-Taste blendet aus in (Sekunden)'), W.get('StopFade', 0), lambda v: W.__setitem__('StopFade', v), 0, 10, T('0 = sofort stoppen'))
        self.numf(T('„Ausblenden“-Taste: Dauer (Sekunden)'), W.get('FadeOutSeconds', 3), lambda v: W.__setitem__('FadeOutSeconds', v), 0.5, 20, T('F7 / F8 oder der Knopf im Player'))
        self.hint(T('Radiofrog startet immer mit leerer Playlist. Gespeicherte M3U-Playlisten lassen sich über Öffnen laden. Automation wird ausdrücklich gestartet.'))
        self.chk(T('Gespielte Titel in der Playlist behalten'), W.get('KeepPlayedRows'), lambda v: W.__setitem__('KeepPlayedRows', v), T('Aus (Standard): Ein Titel verschwindet aus der Playlist, sobald er gespielt ist. Das Sendeprotokoll führt ihn weiter.'))
        self.numf(T('Dabei höchstens so viele gespielte behalten'), W.get('KeepPlayed', 30), lambda v: W.__setitem__('KeepPlayed', v), 0, 500, integer=True)
        self.H(T('Lautheit'))
        self.hint(T('Heutige Musik ist sehr unterschiedlich laut gemastert. Der Lautheitsausgleich misst jeden Titel (EBU R128) und bringt ihn auf denselben Wert – so springt die Lautstärke nicht zwischen den Titeln.'))
        self.chk(T('Lautheit aller Titel angleichen'), W.get('Normalize'), lambda v: W.__setitem__('Normalize', v))
        self.numf(T('Ziel-Lautheit (LUFS)'), W.get('TargetLufs', -18), lambda v: W.__setitem__('TargetLufs', v), -30, -9, T('−18 passt für Webradio mit Moderation. Leiser: −23 (Rundfunk-Norm), lauter: −14 (wie Spotify).'))
        self.numf(T('Leise Titel höchstens lauter um (dB)'), W.get('MaxBoostDb', 6), lambda v: W.__setitem__('MaxBoostDb', v), 0, 15)
        self.chk('Auch Carts (Jingles, Effekte) angleichen', W.get('NormalizeCarts'), lambda v: W.__setitem__('NormalizeCarts', v))
        self.H(T('Automatische Cue-Punkte'))
        self.hint(T('Beim Hinzufügen wird jeder Titel einmal analysiert: Stille am Anfang und Ende wird übersprungen, und „Start Next“ liegt dort, wo die Musik ausklingt. Von Hand gesetzte Punkte merkt sich Radiofrog pro Datei.'))
        self.chk(T('Titel automatisch analysieren'), W.get('AutoAnalyze', True), lambda v: W.__setitem__('AutoAnalyze', v))
        self.numf(T('Cue-In ab Pegel (dB)'), W.get('CueInDb', -50), lambda v: W.__setitem__('CueInDb', v), -80, -10)
        self.numf(T('Cue-Out unter Pegel (dB)'), W.get('CueOutDb', -50), lambda v: W.__setitem__('CueOutDb', v), -80, -10)
        self.numf(T('Start Next unter Pegel (dB)'), W.get('StartNextDb', -12), lambda v: W.__setitem__('StartNextDb', v), -40, -3, T('Höher = der nächste Titel startet früher.'))
        self.numf(T('Höchstens so früh vor dem Ende (Sekunden)'), W.get('MaxOverlap', 10), lambda v: W.__setitem__('MaxOverlap', v), 0, 30)
        self.H(T('Musikautomatik'))
        self.hint(T('Wird die Playlist in der Automation leer, legt Radiofrog zufällig Titel aus diesem Ordner nach – so gibt es nie Stille.'))
        self.chk(T('Leere Playlist automatisch auffüllen'), W.get('AutoFill'), lambda v: W.__setitem__('AutoFill', v))
        self.folder(T('Ordner für die Musikautomatik'), W.get('AutoFillFolder'), lambda v: W.__setitem__('AutoFillFolder', v), T('Musikordner für die Automatik'))

    def s_cartwall(self):
        W = self.W
        self.hint(T('Jede Seite hat 64 Tasten (8 × 8) – genau wie das Grid des APC mini. Auf dem APC wird immer die gerade gewählte Seite gesteuert.'))
        self.numf(T('Anzahl Seiten'), W.get('CartPages', 4), lambda v: W.__setitem__('CartPages', v), 1, 12, integer=True)
        self.chk(T('Immer nur ein Cart gleichzeitig (startet ein neues, stoppt das alte)'), W.get('CartExclusive'), lambda v: W.__setitem__('CartExclusive', v))
        self.chk(T('Lautstärkeregler an den Cart-Tasten zeigen'), W.get('CartFaders', True), lambda v: W.__setitem__('CartFaders', v))

    # ── MIDI ──
    def on_midi_activity(self, desc):
        self.last_midi = desc
        if getattr(self, 'midi_last', None) is not None:
            try:
                self.midi_last.set_text(T('Zuletzt: ') + desc)
            except Exception:
                pass

    def s_midi(self):
        from keys import describe
        W = self.W
        m = W.setdefault('Midi', {})
        self.hint(T('Der AKAI APC mini wird automatisch erkannt (mk1 und mk2): Grid = Cartwall 1–64, Tasten unten = Player/Weiter/Automation, Tasten rechts = Mikrofone, Fader 1–2 = Player A/B, Fader 3–9 = Lautstärke von Cart 1–7. Die Tasten leuchten passend zum Zustand. Vorhandene MIDI-Belegungen lassen sich importieren. Unter Linux kommt der Controller über ALSA-MIDI.'))
        t = (self.app.tick or {}).get('midi') or {}
        st = lbl((T('Verbunden: ') if t.get('connected') else T('Nicht verbunden: ')) + (t.get('status') or ''), 'rf-go' if t.get('connected') else 'rf-onair')
        self.body.pack_start(st, False, False, 2)
        self.midi_last = lbl(T('Zuletzt: ') + self.last_midi, 'rf-dim')
        self.body.pack_start(self.midi_last, False, False, 4)
        self.sel(T('Gerät'), [('auto', T('Automatisch (APC mini suchen)')), ('apcmini', 'AKAI APC mini (mk1)'), ('apcmini2', 'AKAI APC mini mk2'), ('other', T('Anderer MIDI-Controller')), ('none', T('Aus'))], m.get('Profile', 'auto'), lambda v: m.__setitem__('Profile', v))
        self.sel(T('MIDI-Eingang'), [('', T('automatisch'))] + [(n, n) for n in self.p.get('midiIn') or []], m.get('InputDevice', ''), lambda v: m.__setitem__('InputDevice', v))
        self.sel(T('MIDI-Ausgang (LEDs)'), [('', T('wie Eingang'))] + [(n, n) for n in self.p.get('midiOut') or []], m.get('OutputDevice', ''), lambda v: m.__setitem__('OutputDevice', v))
        self.chk(T('LED-Rückmeldung senden'), m.get('Leds', True), lambda v: m.__setitem__('Leds', v))
        self.H(T('APC-Farbmodus'))
        self.hint(T("Cart-Farben direkt am APC mini vergeben: Farbmodus starten (oder am Gerät Shift + Taste rechts 8 drücken). Mit den rechten Tasten 1–8 wählst du einen Pinsel (Rot, Orange, Gelb, Grün, Türkis, Blau, Lila, Pink), mit der unteren Taste 1 die ganze Palette. Jeder Druck auf ein Cart-Pad färbt es. Radiofrog sagt Pinsel und Cart jedes Mal an. Beim mk1 zeigen die Pads nur Rot, Grün und Gelb, die gewählte Farbe wird aber gespeichert."))
        row = Gtk.Box(spacing=8)
        row.pack_start(kit.btn(T('Farbmodus starten oder beenden'), None, None, lambda: self.app.send(type='cmd', command='APC COLORMODE ON/OFF')), False, False, 0)
        row.pack_start(kit.btn(T('LED-Test'), None, None, lambda: self.app.send(type='cmd', command='APC TEST')), False, False, 0)
        self.body.pack_start(row, False, False, 4)
        self.H(T('Farbschemata'))
        self.hint(T('Ein Klick setzt alle vier LED-Farben auf einmal. Mit Übernehmen aktivieren, mit dem LED-Test ansehen.'))
        prow = Gtk.Box(spacing=8)

        def preset(name, loaded, playing, ending, pfl):
            def apply():
                m.update(LedLoaded=loaded, LedPlaying=playing, LedEnding=ending, LedPfl=pfl, LedBlinkEnding=True)
                self.app.say(F("Farbschema gewählt: {0}. Mit Übernehmen aktivieren.", name))
                self.render()
            prow.pack_start(kit.btn(name, None, None, apply), False, False, 0)
        preset(T('Standard'), 'cart', '#e81123', '#e81123', '#ffb900')
        preset(T('Ampel'), '#107c10', '#e81123', '#ffb900', '#0078d4')
        preset(T('Dezent'), 'cart', '#107c10', '#ffb900', '#0078d4')
        preset(T('Alles in Cart-Farben'), 'cart', 'cart', 'cart', 'cart')
        self.body.pack_start(prow, False, False, 4)
        self.H('LED-Farben – einfacher Modus')
        self.hint(T('Farben nach Zustand auswählen und mit Übernehmen aktivieren. Beim mk1 stehen hardwarebedingt nur Rot, Grün und Gelb zur Verfügung; mk2 nutzt RGB. Die Funktions- und Mikrofontasten behalten ihre Zustandsanzeige.'))
        colors = [('cart', T('Farbe der Cart-Taste')), ('#e81123', T('Rot')), ('#107c10', T('Grün')), ('#ffb900', T('Gelb')), ('#0078d4', T('Blau (mk2)')), ('#5c2d91', T('Lila (mk2)')), ('#00b7c3', T('Türkis (mk2)'))]
        for key, label in (('LedLoaded', T('Belegt / bereit')), ('LedPlaying', T('Spielt')), ('LedEnding', T('Endet bald')), ('LedPfl', T('Vorhören'))):
            self.sel(label, colors, m.get(key), lambda v, key=key: m.__setitem__(key, v))
        self.chk(T('Bei nahendem Ende blinken'), m.get('LedBlinkEnding'), lambda v: m.__setitem__('LedBlinkEnding', v))
        self.H(T('Belegung'))
        tools = kit.Flow(4)
        self.body.pack_start(tools, False, False, 0)

        def tb(label, action, name=None):
            b = kit.btn(label, name, None, action)
            tools.add(b)
            return b
        tb('APC mini mk1 – Standard', lambda: self.app.send(type='midi.default', mk2=False))
        tb('APC mini mk2 – Standard', lambda: self.app.send(type='midi.default', mk2=True))
        tb(T('Fader 3–9 steuern Cart 1–7'), lambda: self.set_faders(True))
        tb(T('Fader 3–9 steuern Mikros und Summe'), lambda: self.set_faders(False))

        def imp():
            f = kit.choose(self, 'MIDI-Belegung-Fernsteuerung importieren', filters=[('MIDI-Belegung-Export (*.ini)', ['*.ini']), (T('Alle Dateien'), ['*'])])
            if f:
                self.app.send(type='midi.import', path=f[0])

        def exp():
            f = kit.choose(self, 'Belegung exportieren (MIDI-Belegung-Format)', save=True, filters=[(T('INI-Datei (*.ini)'), ['*.ini'])], name='Radiofrog-MIDI.ini')
            if f:
                self.app.send(type='settings.save', settings=self.W)
                self.app.send(type='midi.export', path=f[0])
        tb(T('MIDI-Belegung importieren …'), imp)
        tb(T('Exportieren …'), exp)
        mp = m.setdefault('Map', [])

        def add_row():
            mp.append({'Status': 144, 'Data1': 0, 'Condition': 'Greater', 'Command': '', 'Enabled': True, 'Label': ''})
            self.map_sel = len(mp) - 1
            self.map_refocus = True
            self.render()
        tb('+ Zeile', add_row)
        learn_new = [None]

        def learned_new(j):
            stt, d1 = j['status'], j['data1']
            cc = (stt & 0xF0) == 0xB0
            mp.append({'Status': stt if cc else (stt & 0x0F) | 0x90, 'Data1': d1, 'Condition': 'Any' if cc else 'Greater', 'Command': 'PLAYER 1-1 VOLUME $DATA2/127' if cc else '', 'Enabled': True, 'Label': j.get('desc') or ''})
            self.map_sel = len(mp) - 1
            self.map_refocus = True
            self.render()
        learn_new[0] = tb(T('+ Taste lernen'), lambda: self.learn(learn_new[0], learned_new))
        self.hint(T('Status: 144 = Taste (Note On), 176 = Regler/Fader (CC). Bedingung „größer 0“ reagiert nur aufs Drücken. In Befehlen steht $DATA2 für den Reglerwert (0–127), z. B. „PLAYER 1-1 VOLUME $DATA2/127“.'))
        self.map_list = Gtk.ListBox()
        self.map_list.set_selection_mode(Gtk.SelectionMode.BROWSE)
        acc(self.map_list, 'Belegung, ' + str(len(mp)) + ' Zeilen', T('Pfeiltasten wählen eine Zeile, darunter lässt sie sich bearbeiten. Entf löscht die Zeile.'))

        def row_text(r):
            kind = T('Regler') if (r.get('Status', 144) & 0xF0) == 0xB0 else T('Taste')
            return ((r.get('Label') or '').strip() or kind + ' ' + str(r.get('Data1'))) + ': ' + (describe(r['Command']) if (r.get('Command') or '').strip() else T('kein Befehl')) + ('' if r.get('Enabled', True) else T(' (aus)'))
        self.map_row_text = row_text
        for r in mp:
            row = Gtk.ListBoxRow()
            l = lbl(row_text(r))
            l.set_margin_start(6)
            row.add(l)
            row.label = l
            row.map = r
            acc(row, row_text(r))
            self.map_list.add(row)
        sc = kit.scrolled(self.map_list)
        sc.set_size_request(720, 260)
        sc.set_hexpand(False)
        sc.set_halign(Gtk.Align.START)
        self.body.pack_start(sc, False, False, 4)
        self.map_edit = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.body.pack_start(self.map_edit, False, False, 0)
        self.map_list.connect('row-selected', lambda lb, row: self.edit_map(row))
        self.map_list.connect('key-press-event', lambda w, e: (self.delete_map(self.map_list.get_selected_row()), True)[-1] if e.keyval == Gdk.KEY_Delete and self.map_list.get_selected_row() else False)
        if mp:
            refocus = 0 <= self.map_sel < len(mp) and getattr(self, 'map_refocus', False)
            i = self.map_sel if 0 <= self.map_sel < len(mp) else 0
            self.map_list.select_row(self.map_list.get_row_at_index(i))
            self.map_refocus = False
            if refocus:
                GLib.idle_add(lambda: (self.map_list.get_row_at_index(i).grab_focus(), False)[-1])

    def refresh_map_row(self, row):
        if row is not None:
            t = self.map_row_text(row.map)
            row.label.set_text(t)
            acc(row, t)

    def delete_map(self, row):
        mp = self.W['Midi']['Map']
        i = row.get_index()
        mp.remove(row.map)
        self.map_list.remove(row)
        self.app.say(T('Zeile gelöscht'))
        nxt = self.map_list.get_row_at_index(min(i, len(mp) - 1))
        if nxt:
            self.map_list.select_row(nxt)
            nxt.grab_focus()

    def edit_map(self, row):
        for c in self.map_edit.get_children():
            self.map_edit.remove(c)
        if row is None:
            return
        self.map_sel = row.get_index()
        r = row.map
        upd = lambda: self.refresh_map_row(row)
        self.map_edit.pack_start(lbl(T('Gewählte Zeile bearbeiten'), 'rf-head'), False, False, 4)
        self.txt(T('Bezeichnung'), r.get('Label'), lambda v: (r.__setitem__('Label', v), upd()), None, self.map_edit)
        h = Gtk.Box(spacing=12)
        a, b = Gtk.Box(orientation=Gtk.Orientation.VERTICAL), Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        h.pack_start(a, False, False, 0)
        h.pack_start(b, False, False, 0)
        self.map_edit.pack_start(h, False, False, 0)
        self.numf('Status', r.get('Status', 144), lambda v: (r.__setitem__('Status', v), upd()), 128, 255, T('144 = Taste, 176 = Regler.'), a, integer=True)
        self.numf('Data1', r.get('Data1', 0), lambda v: (r.__setitem__('Data1', v), upd()), 0, 127, None, b, integer=True)
        self.sel(T('Bedingung'), [('Greater', T('größer 0 (nur Drücken)')), ('Any', T('immer (Regler)')), ('Equal', T('gleich')), ('Less', T('kleiner'))], r.get('Condition', 'Greater'), lambda v: (r.__setitem__('Condition', v), upd()), None, self.map_edit)
        cmd = Gtk.ComboBoxText.new_with_entry()
        for c in self.p.get('commands') or []:
            cmd.append_text(c)
        cmd.get_child().set_text(r.get('Command') or '')
        cmd.get_child().connect('changed', lambda w: (r.__setitem__('Command', w.get_text()), upd()))
        self.labeled(T('Befehl'), cmd, T('Aus der Liste wählen oder eintippen, z. B. CARTWALL 5 START/STOP'), self.map_edit)
        self.chk(T('Zeile aktiv'), r.get('Enabled', True), lambda v: (r.__setitem__('Enabled', v), upd()), None, self.map_edit)
        tools = Gtk.Box(spacing=8)
        self.map_edit.pack_start(tools, False, False, 4)
        learn = [None]

        def learned(j):
            s2 = j['status']
            cc = (s2 & 0xF0) == 0xB0
            r.update({'Status': s2 if cc else (s2 & 0x0F) | 0x90, 'Data1': j['data1'], 'Condition': 'Any' if cc else 'Greater', 'Label': j.get('desc') or ''})
            upd()
            self.edit_map(row)
        learn[0] = self.button(T('Taste lernen'), lambda: self.learn(learn[0], learned), tools, T('Taste am Controller lernen für diese Zeile'))
        self.button(T('Zeile löschen'), lambda: self.delete_map(row), tools)
        self.map_edit.show_all()

    def learn(self, b, cb):
        b.set_label(T('Drück eine Taste …'))
        self.app.say(T('Jetzt eine Taste oder einen Regler am Controller bewegen'))
        self.learn_cb = cb
        self.app.send(type='midi.learn')

    def set_faders(self, carts):
        mp = self.W['Midi'].setdefault('Map', [])
        chan = ['', '', 'CARTWALL VOLUME $DATA2/127', 'MIC 1 VOLUME $DATA2/127', 'MIC 2 VOLUME $DATA2/127', 'MIC 3 VOLUME $DATA2/127', 'MIC 4 VOLUME $DATA2/127', 'AUX VOLUME $DATA2/127', 'MASTER VOLUME $DATA2/127']
        for i in range(2, 9):
            c = f'CARTWALL {i - 1} VOLUME $DATA2/127' if carts else chan[i]
            row = next((x for x in mp if (x.get('Status', 0) & 0xF0) == 0xB0 and x.get('Data1') == 48 + i), None)
            if row:
                row['Command'] = c
                row['Label'] = 'Fader ' + str(i + 1)
            else:
                mp.append({'Status': 176, 'Data1': 48 + i, 'Condition': 'Any', 'Command': c, 'Enabled': True, 'Label': 'Fader ' + str(i + 1)})
        self.app.toast(T('Fader 3–9 steuern jetzt Cart 1–7. Mit „OK“ speichern.') if carts else T('Fader 3–9 steuern jetzt Carts gesamt, Mikros, Aux und Summe. Mit „OK“ speichern.'))
        self.render()

    def on_message(self, m):
        k = m.get('type')
        if k == 'midi.learned':
            if self.learn_cb:
                cb, self.learn_cb = self.learn_cb, None
                self.app.say(T('Gelernt: ') + (m.get('desc') or ''))
                cb(m)
        elif k == 'update.info':
            self.on_update_info(m)
        elif k == 'update.progress':
            self.upd_say(F('Lade herunter … {0} von {1} MB', (m.get('loaded') or 0) // 1048576, (m.get('total') or 0) // 1048576), False, False)
        elif k == 'update.result':
            self.upd_say(m.get('message') if m.get('ok') else T('Update fehlgeschlagen: ') + str(m.get('error')), not m.get('ok'))
        elif k == 'midi.map':
            if self.W is None:
                return
            self.W.setdefault('Midi', {})['Map'] = m.get('map') or []
            n = m.get('imported') or 0
            self.app.toast(F('{0} MIDI-Befehle übernommen. Mit „OK“ speichern.', n) if n > 0 else T('Standardbelegung geladen. Mit „OK“ speichern.'))
            if self.section == 'midi':
                self.render()

    # ── Tastatur ──
    def s_keys(self):
        W = self.W
        keys = W.setdefault('Keys', {})
        self.hint(T('Mit Erfassen die Kombination drücken oder den Namen eintippen (z. B. Strg+T, Alt+F1, Umschalt+F3). Die Desktopumgebung kann einzelne Kombinationen (vor allem mit Super) selbst belegen; dann kommen sie bei Radiofrog nicht an. Eigene Belegungen gehen der Tastaturhilfe vor; Hilfe bleibt im Menü erreichbar. Buchstaben wie R lösen in Texteingaben nichts aus. Aufnahme: RECORD ON/OFF oder RECORD START/STOP.'))
        f6_free = 'F6' not in keys

        def f6(on):
            if on:
                c = keys.get('F6')
                if c and c.strip() and 'Ctrl+T' not in keys:
                    keys['Ctrl+T'] = c
                keys.pop('F6', None)
                self.app.say(T('F6 wechselt jetzt die Bereiche, Talkover liegt auf Steuerung T. Mit OK speichern.'))
            else:
                if keys.get('Ctrl+T') == 'TALKOVER ON/OFF':
                    keys.pop('Ctrl+T')
                keys['F6'] = 'TALKOVER ON/OFF'
                self.app.say(T('F6 schaltet wieder Talkover. Mit OK speichern.'))
            GLib.idle_add(lambda: (self.render(), self.first_check(), False)[-1])
        self.chk(T('F6 wechselt zwischen den Bereichen (üblich unter Windows und GNOME), Talkover liegt dann auf Strg+T'), f6_free, f6, T('Strg+F6 wechselt immer die Bereiche, egal wie F6 belegt ist.'))
        rows = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        acc(rows, T('Tastenbelegung'), role=Atk.Role.PANEL)
        self.body.pack_start(rows, False, False, 4)
        self.key_rows = []

        def rebuild():
            res = {}
            self.key_error = None
            for kt, cmd, _ in self.key_rows:
                raw = kt.get_text().strip()
                if not raw:
                    continue
                name = normalize_key(raw)
                if name is None:
                    self.key_error = T('Ungültige Tastenkombination: ') + raw
                    return
                if name in res:
                    self.key_error = T('Tastenkombination doppelt belegt: ') + name
                    return
                res[name] = cmd.get_child().get_text().strip()
            W['Keys'] = res

        def add_row(k, v):
            row = Gtk.Box(spacing=6)
            kt = Gtk.Entry()
            kt.set_text(k)
            kt.set_width_chars(16)
            acc(kt, T('Taste'))
            cmd = Gtk.ComboBoxText.new_with_entry()
            for c in self.p.get('commands') or []:
                cmd.append_text(c)
            cmd.get_child().set_text(v)
            cmd.set_size_request(340, -1)
            acc(cmd.get_child(), T('Befehl für ') + (k or T('neue Taste')))
            kt.connect('changed', lambda w: (acc(cmd.get_child(), T('Befehl für ') + w.get_text()), rebuild()))
            cmd.get_child().connect('changed', lambda *_: rebuild())
            dele = Gtk.Button(label='✕')
            acc(dele, T('Taste ') + k + T(' löschen'))
            cap = Gtk.Button(label=T('Erfassen'))
            acc(cap, T('Tastenkombination erfassen für ') + (k or T('neue Taste')))
            entry = (kt, cmd, row)
            self.key_rows.append(entry)

            def delete(*_):
                rows.remove(row)
                self.key_rows.remove(entry)
                rebuild()
                self.app.say(T('Taste gelöscht'))
            dele.connect('clicked', delete)
            capturing = [False]

            def start(*_):
                capturing[0] = True
                cap.set_label(T('Taste drücken …'))
                kt.grab_focus()
                self.app.say(T('Jetzt Tastenkombination drücken. Escape bricht ab; Tab verlässt die Erfassung.'))

            def press(w, e):
                if not capturing[0]:
                    return False
                from keys import key_name
                n = key_name(e)
                if e.keyval in (Gdk.KEY_Tab, Gdk.KEY_ISO_Left_Tab):
                    capturing[0] = False
                    cap.set_label(T('Erfassen'))
                    return False
                if e.keyval == Gdk.KEY_Escape and not (e.state & Gdk.ModifierType.MODIFIER_MASK & ~Gdk.ModifierType.MOD2_MASK):
                    capturing[0] = False
                    cap.set_label(T('Erfassen'))
                    cap.grab_focus()
                    return True
                if n in ('Control_L', 'Control_R', 'Shift_L', 'Shift_R', 'Alt_L', 'Alt_R', 'Super_L', 'Super_R', 'ISO_Level3_Shift', 'Meta_L', 'Meta_R'):
                    return True
                st = e.state
                combo = normalize_key(('Ctrl+' if st & Gdk.ModifierType.CONTROL_MASK else '') + ('Alt+' if st & Gdk.ModifierType.MOD1_MASK else '') + ('Shift+' if st & Gdk.ModifierType.SHIFT_MASK else '') + ('Win+' if st & (Gdk.ModifierType.SUPER_MASK | Gdk.ModifierType.MOD4_MASK) else '') + n)
                if combo is None:
                    self.app.say(T('Diese Taste konnte nicht erfasst werden.'))
                    return True
                kt.set_text(combo)
                capturing[0] = False
                cap.set_label(T('Erfassen'))
                cmd.get_child().grab_focus()
                self.app.say(combo + T(' erfasst. Jetzt den Befehl wählen.'))
                return True
            cap.connect('clicked', start)
            kt.connect('key-press-event', press)
            kt.connect('focus-out-event', lambda *_: (capturing.__setitem__(0, False), cap.set_label(T('Erfassen')), False)[-1])
            for w in (kt, cmd, dele, cap):
                row.pack_start(w, False, False, 0)
            rows.pack_start(row, False, False, 0)
            row.show_all()
            return kt
        for k, v in list(keys.items()):
            add_row(k, v)
        rebuild()
        self.button(T('+ Taste'), lambda: add_row('', '').grab_focus())
        self.H(T('Cartwall direkt per Tastatur'))
        self.hint(T('Cart 1 bis 64 bezieht sich immer auf die gerade aktive Cart-Seite. Die Playlist behält dabei den Fokus. Nach einem Seitenwechsel lösen dieselben Kürzel die Carts der neuen Seite aus. Alle Änderungen werden mit OK gespeichert.'))
        target = Gtk.ComboBoxText()
        for n in range(1, 65):
            target.append('CARTWALL ' + str(n) + ' START/STOP', F('Cart {0} der aktiven Seite starten/stoppen', n))
        for p in range(1, int(W.get('CartPages', 4)) + 1):
            target.append('CARTWALL PAGE ' + str(p), F('Cart-Seite {0} wählen', p))
        target.append('CARTWALL PAGE NEXT', T('Nächste Cart-Seite'))
        target.append('CARTWALL PAGE PREV', T('Vorige Cart-Seite'))
        target.set_active(0)
        self.labeled(T('Cart oder Seitenaktion'), target, None)

        def add_target():
            kt = add_row('', target.get_active_id())
            kt.grab_focus()
            self.app.say(T('Jetzt die gewünschte Kombination eintippen oder mit Erfassen aufnehmen.'))
        self.button(T('Taste für diese Cartwall-Aktion hinzufügen'), add_target)

        def preset(sugg):
            rebuild()
            if self.key_error:
                self.app.say(self.key_error, True)
                return
            conflicts, added = [], 0
            for k, v in sugg:
                if k in W['Keys']:
                    if W['Keys'][k] != v:
                        conflicts.append(k)
                    continue
                add_row(k, v)
                added += 1
            rebuild()
            self.app.say(F('{0} Kürzel ergänzt. Vorhandene Belegungen bleiben erhalten. Mit OK speichern.', added))
            if conflicts:
                self.app.say(F('Bereits anders belegt und übersprungen: {0}', ', '.join(conflicts)), True)
        self.button(T('Alt+F1 bis Alt+F12 für Carts 1–12 ergänzen'), lambda: preset([('Alt+F' + str(i), f'CARTWALL {i} START/STOP') for i in range(1, 13)]))
        self.button(T('Alt+Umschalt+F1 bis F12 für Carts 13–24 ergänzen'), lambda: preset([('Alt+Shift+F' + str(i), f'CARTWALL {i + 12} START/STOP') for i in range(1, 13)]))
        self.button(T('Alt+Bild auf/ab für Seitenwechsel ergänzen'), lambda: preset([('Alt+PageUp', 'CARTWALL PAGE PREV'), ('Alt+PageDown', 'CARTWALL PAGE NEXT')]))

    def first_check(self):
        for c in self.body.get_children():
            if isinstance(c, Gtk.CheckButton):
                c.grab_focus()
                return

    def s_library(self):
        W = self.W
        self.hint(T('Ordner mit deiner Musik, deinen Jingles und Werbung. Unterordner werden mitgelesen; Jingles/Werbung/Nachrichten erkennt Radiofrog am Ordnernamen.'))
        folders = W.setdefault('LibraryFolders', [])
        if not folders:
            self.hint(T('Noch keine Ordner.'))
        for f in list(folders):
            row = Gtk.Box(spacing=8)
            e = Gtk.Entry()
            e.set_text(f)
            e.set_editable(False)
            e.set_size_request(560, -1)
            acc(e, T('Ordner'))
            rm = Gtk.Button(label=T('Entfernen'))
            acc(rm, T('Ordner ') + f + ' entfernen')
            rm.connect('clicked', lambda *_, f=f: (self.app.send(type='library.removeFolder', folder=f), folders.remove(f), self.render(), self.app.say(T('Ordner entfernt'))))
            row.pack_start(e, False, False, 0)
            row.pack_start(rm, False, False, 0)
            self.body.pack_start(row, False, False, 2)
        tools = Gtk.Box(spacing=8)
        self.body.pack_start(tools, False, False, 4)
        self.button(T('Ordner hinzufügen …'), lambda: self.app.add_library_folder(self), tools)
        self.button(T('Neu einlesen'), lambda: (self.app.send(type='library.rescan'), self.app.toast(T('Bibliothek wird neu eingelesen …'))), tools)
        self.H(T('Musikdatenbank'))
        self.txt(T('Eigene Felder'), W.get('MusicFields', ''), lambda v: W.__setitem__('MusicFields', v), T('Zusätzliche Felder für jeden Titel, durch Komma getrennt, zum Beispiel „Tempo, Anlass“. Sie erscheinen im Bearbeiten-Fenster der Musikdatenbank und sind durchsuchbar.'))
        self.H(T('Sendung füllen'))
        self.txt(T('Nur diese Genres'), W.get('FillGenres', ''), lambda v: W.__setitem__('FillGenres', v), T('Durch Komma getrennt, zum Beispiel „Pop, Rock“. Leer = alle Genres.'))
        self.txt(T('Nur diese Stimmungen'), W.get('FillMoods', ''), lambda v: W.__setitem__('FillMoods', v), T('Durch Komma getrennt, zum Beispiel „ruhig, fröhlich“. Leer = alle. Die Stimmung trägst du in der Musikdatenbank ein.'))
        self.numf(T('Titel ruhen lassen (Stunden)'), W.get('FillRestHours', 0), lambda v: W.__setitem__('FillRestHours', v), 0, 720, T('Titel, die in den letzten Stunden liefen, nimmt „Sendung füllen“ nicht. 0 = aus.'), integer=True)
        self.chk(T('Lange nicht gespielte Titel bevorzugen'), W.get('FillPreferRested', True), lambda v: W.__setitem__('FillPreferRested', v), T('Nie gespielte und am längsten nicht gespielte Titel kommen zuerst an die Reihe.'))

    def s_language(self):
        W = self.W
        import i18n
        self.hint(T('Deutsch und Englisch sind enthalten. Eigene Übersetzungen lassen sich als JSON-Sprachdatei importieren.'))
        lang = self.sel(T('Programmsprache'), [('de', 'Deutsch'), ('en', 'English'), ('custom', T('Eigene Übersetzung'))], W.get('Language', 'de'), lambda v: W.__setitem__('Language', v), T('Die Sprachänderung gilt nach dem Speichern und dem nächsten Programmstart. Eine laufende Sendung wird nicht unterbrochen.'))

        def imp():
            f = kit.choose(self, T('Sprachdatei importieren'), filters=[(T('JSON-Sprachdatei'), ['*.json'])])
            if not f:
                return
            try:
                i18n.import_pack(f[0])
                W['Language'] = 'custom'
                lang.set_active_id('custom')
                self.app.say(T('Sprachdatei geprüft und importiert. Mit OK speichern und Radiofrog neu starten.'))
            except (OSError, ValueError, RecursionError) as ex:
                kit.message(self, str(ex), T('Sprachdatei nicht importiert'))

        def exp():
            f = kit.choose(self, T('Übersetzungsvorlage speichern'), save=True, filters=[(T('JSON-Sprachdatei'), ['*.json'])], name='Radiofrog-language-template.json')
            if not f:
                return
            try:
                i18n.export_template(f[0])
                self.app.say(T('Übersetzungsvorlage gespeichert. Nur die Werte in strings ändern; Platzhalter und Schlüssel erhalten.'))
            except OSError as ex:
                kit.message(self, str(ex), T('Speichern fehlgeschlagen'))
        self.button(T('Sprachdatei importieren …'), imp)
        self.button(T('Übersetzungsvorlage exportieren …'), exp)
        self.hint(T('Nur die Übersetzungstexte ändern, nicht die deutschen Schlüssel. Platzhalter wie {0} und {1} müssen erhalten bleiben. Fehlende Einträge verwenden die gewählte Basissprache. Maximal 2 MiB; die Datei enthält keinen ausführbaren Code.'))

    def s_look(self):
        W = self.W
        self.H(T('Ansicht'))
        self.chk(T('Mischpult: Sendepegel anzeigen'), W.get('ShowMixLevel', True), lambda v: W.__setitem__('ShowMixLevel', v), T('Zeigt rechts im Mischpult die aktuelle Lautheit der Sendung und wie stark der Sendepegel-Angleich gerade regelt. Alt+L liest es vor.'))
        self.chk(T('Mischpult: Status (Stream und Aufnahme) anzeigen'), W.get('ShowMixStatus', True), lambda v: W.__setitem__('ShowMixStatus', v))
        self.chk(T('Mischpult: Talkover-Hinweis anzeigen'), W.get('ShowMixDuck', True), lambda v: W.__setitem__('ShowMixDuck', v))
        self.chk(T('Mischpult: Knopf „Mischpult ausblenden“ anzeigen'), W.get('ShowMixHide', True), lambda v: W.__setitem__('ShowMixHide', v))
        self.chk(T('Dritten Player (C) verwenden'), W.get('ThirdPlayer', False), lambda v: W.__setitem__('ThirdPlayer', v), T('Zeigt neben Player A und B einen dritten Player C, dann sind es drei in einer Reihe. Auch im Mischpult gibt es dann einen Regler dafür, und Alt+3 liest ihn vor. Wirkt nach Übernehmen sofort. Schneller geht es mit dem Plus am rechten Rand der Player: Maus dorthin bewegen oder mit Tab hinspringen.'))
        self.chk(T('Einfache Ansicht'), W.get('SimpleView', False), lambda v: W.__setitem__('SimpleView', v), T('Zeigt nur den laufenden Titel und die Playlist. Cartwall, Player, Bibliothek, Mischpult, Talkover, Mithören, REC und MIDI sind ausgeblendet, und Tab bleibt in der Playlist. Auch mit Strg+Umschalt+E oder im Menü Ansicht umschaltbar. Mit Übernehmen wirksam.'))
        self.H('Screenreader')
        self.hint(T('Radiofrog nutzt unter Linux echte GTK-Bedienelemente: alle Knöpfe, Listen und Regler sind für Orca beschriftet. Zusätzlich sagt Radiofrog wichtige Ereignisse selbst an – als Barrierefreiheits-Meldung an Orca (Sprache und Braillezeile nach den Orca-Einstellungen) oder direkt über speech-dispatcher.'))
        self.chk(T('Ereignismeldungen aktivieren: Titelstart, Restzeit, Mikrofone, Stream, Aufnahme, Automation, Werbung'), W.get('Announce', True), lambda v: W.__setitem__('Announce', v))
        self.sel(T('Statusausgabe'), [('both', T('Sprache und Braille')), ('speech', T('Nur Sprache')), ('braille', T('Nur Braille (über Orca), ohne direkte Sprachausgabe'))], W.get('StatusOutputMode', 'both'), lambda v: W.__setitem__('StatusOutputMode', v),
                 T('Orca zeigt Radiofrogs Meldungen auf der Braillezeile als Blitzmeldung. Wie lange sie stehen bleiben, stellst du in Orca ein (Braille › Blitzmeldungen).'))
        self.sel(T('Ansagen über'), [('auto', T('Automatisch: Orca, sonst speech-dispatcher')), ('orca', T('Nur Orca (Barrierefreiheits-Meldung)')), ('speechd', T('speech-dispatcher direkt (spd-say)'))],
                 W.get('SpeechVia') if W.get('SpeechVia') in ('auto', 'orca', 'speechd') else 'auto', lambda v: W.__setitem__('SpeechVia', v),
                 T('Zuletzt benutzt: ') + (self.app.speech.last_channel or T('noch keine Ansage')) + '.')
        self.numf(T('Restzeit ansagen bei (Sekunden)'), W.get('AnnounceRemain1', 30), lambda v: W.__setitem__('AnnounceRemain1', v), 0, 300, T('Sekunden vor Titelende, 0 = aus'), integer=True)
        self.numf(T('Zweite Restzeit-Ansage (Sekunden)'), W.get('AnnounceRemain2', 10), lambda v: W.__setitem__('AnnounceRemain2', v), 0, 300, integer=True)
        self.button(T('Ansage testen'), lambda: self.app.say(T('Radiofrog spricht. Diese Ansage kam über ') + (self.app.speech.last_channel or T('die Sprachausgabe')) + '.'))
        self.H(T('Darstellung'))
        self.txt(T('Sendername'), W.get('StationName'), lambda v: W.__setitem__('StationName', v), T('Steht im Fenstertitel und ist Vorgabe für neue Streams.'))
        self.sel(T('Farbschema'), [('system', T('Wie das System')), ('dark', T('Dunkel')), ('light', T('Hell')), ('darkHc', T('Dunkel, hoher Kontrast')), ('lightHc', T('Hell, hoher Kontrast'))], W.get('Theme', 'system'), lambda v: W.__setitem__('Theme', v), T('Ein Kontrast-Thema der Desktopumgebung wird automatisch übernommen. „Hoher Kontrast“ gilt nur für Radiofrog: reines Schwarz oder Weiß, kräftige Linien, sehr gut lesbare Farben.'))
        self.sel(T('Größe der Oberfläche'), [('0.8', '80 %'), ('0.9', '90 %'), ('1', '100 %'), ('1.1', '110 %'), ('1.25', '125 %'), ('1.5', '150 %'), ('1.75', '175 %'), ('2', '200 %')],
                 f"{W.get('UiScale', 1):g}", lambda v: W.__setitem__('UiScale', float(v)), T('Auch mit Strg+Plus und Strg+Minus im Hauptfenster.'))
        self.chk(T('Kompakte Darstellung (mehr Playlist-Zeilen)'), W.get('Compact'), lambda v: W.__setitem__('Compact', v))
        self.chk(T('Mischpult unten anzeigen'), W.get('ShowMixer', True), lambda v: W.__setitem__('ShowMixer', v))
        self.chk(T('Intro-Countdown groß über der Playlist anzeigen'), W.get('ShowRamp', True), lambda v: W.__setitem__('ShowRamp', v), T('Erscheint, solange das Intro des laufenden Titels läuft (Punkt „Intro-Ende“ im Cue-Editor setzen – wird pro Datei gemerkt).'))

    # ── Über & Updates ──
    def s_about(self):
        p = self.p
        self.hint(F('Radiofrog {0} (Linux, {1}) – Sendesoftware für Webradio: zwei Player mit Automation, Cartwall, bis zu vier Mikrofone plus Gäste-Leitung, Talkover, Stream an Icecast/Shoutcast, Aufnahme und AKAI-APC-mini-Steuerung – ohne Mischpult.', p.get('version'), 'amd64'))
        paths = Gtk.Entry()
        paths.set_text(T('Einstellungen: ') + str(p.get('paths', {}).get('data')) + ' · Sendeprotokoll: ' + str(p.get('paths', {}).get('log')))
        paths.set_editable(False)
        paths.set_size_request(700, -1)
        acc(paths, T('Speicherorte'))
        self.body.pack_start(paths, False, False, 4)
        # Update-Karte im Stil der Webseite: Frosch, Überschrift, grüner Hauptknopf (Kontrastthema: Systemfarben)
        self.upd_card = Gtk.Box(spacing=18)
        cls(self.upd_card, 'rf-updcard')
        acc(self.upd_card, 'Updates', role=Atk.Role.PANEL)
        self.upd_card.set_margin_top(18)
        self.upd_card.set_size_request(740, -1)
        self.upd_card.set_halign(Gtk.Align.START)
        icon = next((i for i in (BASE / 'icon.png', BASE.parent / 'src' / 'Assets' / 'icon-256.png') if i.exists()), None)
        if icon:
            from gi.repository import GdkPixbuf
            frog = Gtk.Image.new_from_pixbuf(GdkPixbuf.Pixbuf.new_from_file_at_scale(str(icon), 64, 64, True))
            frog.set_valign(Gtk.Align.START)
            acc(frog, 'Radiofrog')
            self.upd_card.pack_start(frog, False, False, 0)
        col = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        self.upd_card.pack_start(col, True, True, 0)
        col.pack_start(lbl('UPDATES', 'rf-mono rf-small rf-frog'), False, False, 0)
        self.upd_head = lbl(T('Suche nach Updates …'), 'rf-updhead', wrap=True)
        col.pack_start(self.upd_head, False, False, 0)
        col.pack_start(lbl(F('Installiert: Radiofrog {0} · Linux {1}', p.get('version'), 'amd64'), 'rf-mono rf-small rf-dim'), False, False, 2)
        self.body.pack_start(self.upd_card, False, False, 4)
        # schreibgeschütztes Feld statt Beschriftung: Name „Update-Status“, Inhalt = Stand (Orca liest beides, per Tab erreichbar)
        self.upd = Gtk.Entry()
        self.upd.set_text(T('Prüfe …'))
        self.upd.set_editable(False)
        self.upd.set_has_frame(False)
        acc(self.upd, T('Update-Status'))
        col.pack_start(self.upd, False, False, 4)
        tools = Gtk.Box(spacing=8)
        col.pack_start(tools, False, False, 8)
        self.install = self.button(T('Update installieren'), lambda: (self.upd_say(T('Lade herunter …'), False), self.app.send(type='update.install')), tools)
        self.install.set_image(Gtk.Image.new_from_icon_name('folder-download-symbolic', Gtk.IconSize.BUTTON))
        self.install.set_always_show_image(True)
        cls(self.install, 'rf-frogbtn')
        self.check_b = self.button(T('Nach Updates suchen'), lambda: (self.set_head(T('Suche nach Updates …'), False), self.upd_say(T('Prüfe …'), False, False), self.app.send(type='update.check')), tools)
        self.check_b.set_image(Gtk.Image.new_from_icon_name('view-refresh-symbolic', Gtk.IconSize.BUTTON))
        self.check_b.set_always_show_image(True)
        cls(self.check_b, 'rf-frogbtn')
        web = self.button(T('Webseite'), lambda: self.app.send(type='openUrl', url='https://github.com/thedavidde/radiofrog'), tools, T('Webseite öffnen'))
        web.set_image(Gtk.Image.new_from_icon_name('web-browser-symbolic', Gtk.IconSize.BUTTON))
        web.set_always_show_image(True)
        self.hide_later(self.install)
        self.app.send(type='update.check')

    def set_head(self, s, available, check_green=None):
        """Überschrift der Update-Karte; bei neuer Version grüner Rahmen und grüner Installieren-Knopf."""
        if getattr(self, 'upd_head', None) is None or self.section != 'about':
            return
        text(self.upd_head, s)
        cls(self.upd_card, 'available', available)
        cls(self.check_b, 'rf-frogbtn', (not available) if check_green is None else check_green)

    def upd_say(self, s, urgent, speak=True):
        if getattr(self, 'upd', None) is not None and self.section == 'about':
            self.upd.set_text(s or '')
        if speak:
            self.app.say(s, urgent)

    @staticmethod
    def cmp_ver(a, b):
        def parts(v):
            return [int(x) if x.isdigit() else 0 for x in (v or '0').split('.')] + [0, 0, 0]
        x, y = parts(a), parts(b)
        for i in range(3):
            if x[i] != y[i]:
                return x[i] - y[i]
        return 0

    def on_update_info(self, m):
        if getattr(self, 'upd', None) is None or self.section != 'about':
            return
        if not m.get('ok'):
            self.set_head(T('Update-Prüfung nicht möglich'), False)
            self.upd_say(T('Update-Server nicht erreichbar: ') + str(m.get('error')), False)
            return
        ver = (m.get('latest') or {}).get('version')
        newer = self.cmp_ver(ver, self.p.get('version')) > 0
        self.upd_say(F('Neue Version {0} verfügbar', ver) if newer else F('Radiofrog ist aktuell ({0}).', self.p.get('version')), False)
        can = newer and bool(m.get('file'))
        self.install.set_visible(can)
        self.set_head(F('Neue Version {0} verfügbar', ver) if newer else T('Radiofrog ist aktuell'), can)

