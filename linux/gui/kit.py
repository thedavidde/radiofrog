"""Bausteine der GTK-Oberfläche: Übersetzung, Zeitformate, Farben, beschriftete Bedienelemente und Ansagen.

Jedes Bedienelement bekommt einen Namen für Screenreader (Orca liest ihn über ATK/AT-SPI). Hinweise stehen als
Beschreibung am Element, Statusmeldungen gehen als ATK-Benachrichtigung an Orca (wie die UIA-Meldungen unter Windows).
"""
import datetime, json, math, os, re, shutil, subprocess, sys
import gi
gi.require_version('Gtk', '3.0')
gi.require_version('Gdk', '3.0')
gi.require_version('Atk', '1.0')
from gi.repository import Gtk, Gdk, GLib, Atk, Pango
sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from i18n import T  # noqa: E402  (gemeinsame Sprachdateien mit Windows)


def F(source, *args):
    """Wie L.F unter Windows: übersetzen, dann {0}, {1} … einsetzen."""
    text = T(source)
    try:
        return re.sub(r'\{(\d+)(?:[^}]*)\}', lambda m: str(args[int(m.group(1))]) if int(m.group(1)) < len(args) else m.group(0), text)
    except Exception:
        return text


# ══════════════ Zeiten und Zahlen (wie Fmt unter Windows) ══════════════

TYPES = {'music': T('Musik'), 'jingle': 'Jingle', 'ad': T('Werbung'), 'news': T('Nachrichten'), 'voice': T('Wort'), 'other': T('Sonstiges')}


def type_name(t):
    return TYPES.get(t, t or '')


def ftime(sec, rnd=True):
    s = int(max(0, round(sec) if rnd else math.floor(sec or 0)))
    h, m, x = s // 3600, s % 3600 // 60, s % 60
    return f'{h}:{m:02}:{x:02}' if h > 0 else f'{m}:{x:02}'


def flong(sec):
    sec = max(0.0, sec or 0)
    m = int(sec // 60)
    s = int(sec % 60)
    z = int(sec * 10 % 10)
    return f'{m}:{s:02}.{z}'


def fsay(sec):
    t = int(max(0, round(sec or 0)))
    m, s = t // 60, t % 60
    parts = []
    if m > 0:
        parts.append(T('1 Minute') if m == 1 else str(m) + T(' Minuten'))
    if s > 0 or m == 0:
        parts.append(T('1 Sekunde') if s == 1 else str(s) + T(' Sekunden'))
    return ' '.join(parts)


def num(v, digits=1):
    text = f'{v:.{digits}f}'.replace('.', ',')
    if ',' in text:
        text = text.rstrip('0').rstrip(',') if digits and text.endswith('0') and digits > 1 else text
    return text.replace('-', '−')


def fader_db(v):
    if v <= 0.005:
        return '−∞'
    db = -60 * math.pow(1 - v, 1.5)
    return '0 dB' if db > -0.05 else num(db) + ' dB'


def fader_say(v):
    return T('stumm') if v <= 0.005 else fader_db(v).replace('−', 'minus ')


def pos_to_db(v):
    return -60.0 if v <= 0.005 else -60 * math.pow(1 - min(1, v), 1.5)


def db_to_pos(db):
    return 0.0 if db <= -59.9 else 1 - math.pow(min(60, -min(0, db)) / 60, 1 / 1.5)


def who(t):
    if not t:
        return T('kein Titel')
    return t.get('title') or '' if not t.get('artist') else F('{0} von {1}', t.get('title') or '', t['artist'])


STATES = {'empty': T('Leer'), 'loaded': T('Bereit'), 'playing': T('Läuft'), 'paused': 'Pause', 'stopping': T('Blendet aus'), 'ended': T('Ende'), 'error': T('Fehler')}
STATE_WORDS = {'empty': T('leer'), 'loaded': T('bereit'), 'playing': T('läuft'), 'paused': T('pausiert'), 'stopping': T('blendet aus'), 'ended': T('zu Ende'), 'error': T('Fehler')}


def parse_time(v):
    """„3:41.5“, „221,5“ oder „1:02:03“ → Sekunden. Leer → None, ungültig → nan."""
    v = (v or '').strip().replace(',', '.')
    if not v:
        return None
    total = 0.0
    for p in v.split(':'):
        try:
            x = float(p)
        except ValueError:
            return float('nan')
        if x < 0 or math.isnan(x):
            return float('nan')
        total = total * 60 + x
    return total


def parse_clock(hhmmss):
    try:
        h, m, s = (int(x) for x in (hhmmss or '').split(':'))
        return h * 3600 + m * 60 + s
    except ValueError:
        return None


def parse_num(text):
    try:
        return float((text or '').strip().replace('−', '-').replace(',', '.'))
    except ValueError:
        return None


# ══════════════ Farben ══════════════

DARK = dict(fg='#eceef2', fg2='#a9afbb', fg3='#9aa1ad', line='rgba(255,255,255,0.09)', linestrong='rgba(255,255,255,0.18)',
            layer='#1b1e24', layer2='#23272f', solid='#1e2128', bg='#14161a', onair='#ff8a8c', onairsoft='rgba(255,77,79,0.16)',
            go='#3ccb6c', gosoft='rgba(60,203,108,0.14)', pfl='#ffb627', pflsoft='rgba(255,182,39,0.16)', jingle='#7fa8ff', ad='#ff8a3d',
            news='#c6a0ff', voice='#2ec4b6', other='#8c93a0', meterlo='#3ccb6c', metermid='#ffd23f', meterhi='#ff4d4f',
            meterbg='rgba(255,255,255,0.15)', wave='#a9afbb', waveplayed='#5c6370', shade='rgba(0,0,0,0.35)', accent='#4cc2ff', accentfg='#000000')
LIGHT = dict(fg='#16181d', fg2='#4d5461', fg3='#5d6470', line='rgba(0,0,0,0.09)', linestrong='rgba(0,0,0,0.18)',
             layer='#ffffff', layer2='#f3f4f6', solid='#f9fafb', bg='#eceef1', onair='#b8221f', onairsoft='rgba(217,45,47,0.12)',
             go='#0f6e30', gosoft='rgba(19,132,58,0.12)', pfl='#8a5300', pflsoft='rgba(184,110,0,0.14)', jingle='#1c4fae', ad='#9a420a',
             news='#6a3fb5', voice='#0b6e66', other='#5d6470', meterlo='#1f9d4c', metermid='#d6a300', meterhi='#d92d2f',
             meterbg='rgba(0,0,0,0.12)', wave='#4d5461', waveplayed='#a3a9b3', shade='rgba(0,0,0,0.25)', accent='#005fb8', accentfg='#ffffff')
# Hoher Kontrast (eigene Wahl, unabhängig vom Desktop-Thema): reines Schwarz/Weiß, kräftige Linien, alle Textfarben über 7:1
DARK_HC = dict(DARK, fg='#ffffff', fg2='#f2f2f2', fg3='#e6e6e6', line='rgba(255,255,255,0.6)', linestrong='#ffffff', layer='#000000', layer2='#141414',
               solid='#000000', bg='#000000', onair='#ff9a9a', onairsoft='rgba(255,107,107,0.28)', go='#66ff94', gosoft='rgba(102,255,148,0.22)', pfl='#ffd84d',
               pflsoft='rgba(255,216,77,0.25)', jingle='#a9c4ff', ad='#ffae70', news='#dcc6ff', voice='#55f0e0', other='#e6e6e6', meterlo='#66ff94',
               metermid='#ffe14d', meterhi='#ff7a7a', meterbg='rgba(255,255,255,0.3)', wave='#ffffff', waveplayed='#8c8c8c', shade='rgba(0,0,0,0.6)',
               accent='#ffe14d', accentfg='#000000')
LIGHT_HC = dict(LIGHT, fg='#000000', fg2='#141414', fg3='#1f1f1f', line='rgba(0,0,0,0.6)', linestrong='#000000', layer='#ffffff', layer2='#ececec',
                solid='#ffffff', bg='#ffffff', onair='#8f0000', onairsoft='rgba(143,0,0,0.14)', go='#005a1e', gosoft='rgba(0,90,30,0.14)', pfl='#6b3d00',
                pflsoft='rgba(107,61,0,0.16)', jingle='#0a2f8f', ad='#7a3000', news='#4a1f8f', voice='#00574f', other='#1f1f1f', meterlo='#00701f',
                metermid='#8a6a00', meterhi='#b00000', meterbg='rgba(0,0,0,0.25)', wave='#000000', waveplayed='#6e6e6e', shade='rgba(0,0,0,0.35)',
                accent='#0033cc', accentfg='#ffffff')
P = dict(DARK)
CONTRAST = False
STRONG = False


def rgba(name_or_hex, alpha=None):
    c = Gdk.RGBA()
    c.parse(P.get(name_or_hex, name_or_hex))
    if alpha is not None:
        c.alpha = alpha
    return c


def set_source(cr, name_or_hex, alpha=None):
    c = rgba(name_or_hex, alpha)
    cr.set_source_rgba(c.red, c.green, c.blue, c.alpha)


def type_color(t):
    return {'jingle': 'jingle', 'ad': 'ad', 'news': 'news', 'voice': 'voice', 'music': 'fg3'}.get(t, 'other')


def system_dark():
    try:
        out = subprocess.run(['gsettings', 'get', 'org.gnome.desktop.interface', 'color-scheme'], capture_output=True, text=True, timeout=2).stdout
        if 'dark' in out:
            return True
        if 'light' in out:
            return False
    except (OSError, subprocess.SubprocessError):
        pass
    name = (Gtk.Settings.get_default().get_property('gtk-theme-name') or '').lower()
    return name.endswith('dark') or Gtk.Settings.get_default().get_property('gtk-application-prefer-dark-theme')


_css = None


def apply_theme(mode, scale=1.0, compact=False):
    """Farbschema und Schriftgröße (Zoom) für das ganze Programm setzen."""
    global _css, CONTRAST, STRONG
    theme = (Gtk.Settings.get_default().get_property('gtk-theme-name') or '')
    STRONG = mode in ('darkHc', 'lightHc')
    # eigener hoher Kontrast hat Vorrang vor dem Desktop-Thema (dessen Farben würden sonst unsere überdecken)
    CONTRAST = 'contrast' in theme.lower() and not STRONG
    dark = system_dark() if mode in (None, '', 'system') else mode in ('dark', 'darkHc')
    P.clear()
    P.update((DARK_HC if dark else LIGHT_HC) if STRONG else (DARK if dark else LIGHT))
    try:
        Gtk.Settings.get_default().set_property('gtk-application-prefer-dark-theme', dark)
    except TypeError:
        pass
    size = (12.5 if compact else 14) * max(0.7, min(2.0, scale or 1))
    colors = '' if CONTRAST else f'''
    window.rf, .rf-bg {{ background-color: {P['bg']}; color: {P['fg']}; }}
    .rf-pane {{ background-color: {P['layer']}; border: 1px solid {P['line']}; border-radius: 8px; padding: 8px 10px 10px 10px; }}
    .rf-pane.playing {{ border: 2px solid {P['go']}; }}
    .rf-pane.next {{ border: 2px solid {P['accent']}; }}
    .rf-pane.ending {{ border: 2px solid {P['onair']}; }}
    .rf-pane.highlight {{ border: 3px solid {P['accent']}; }}
    .rf-dim {{ color: {P['fg2']}; }}
    .rf-faint {{ color: {P['fg3']}; }}
    .rf-onair {{ color: {P['onair']}; }}
    .rf-go {{ color: {P['go']}; }}
    .rf-pfl {{ color: {P['pfl']}; }}
    .rf-accent {{ color: {P['accent']}; }}
    .rf-badge {{ background-color: {P['layer2']}; border-radius: 4px; padding: 1px 7px; font-weight: bold; }}
    .rf-badge.playing {{ background-color: {P['gosoft']}; }}
    .rf-badge.ending {{ background-color: {P['onairsoft']}; }}
    .rf-onairbox {{ border: 1px solid {P['linestrong']}; border-radius: 5px; padding: 3px 10px; color: {P['fg3']}; font-weight: bold; }}
    .rf-onairbox.on {{ background-color: {P['onairsoft']}; border-color: {P['onair']}; color: {P['onair']}; }}
    .rf-strip {{ border: 1px solid {P['line']}; border-radius: 6px; padding: 4px; background-color: {P['layer']}; }}
    .rf-strip.on {{ border-color: {P['onair']}; }}
    .rf-toast {{ background-color: {P['solid']}; border: 1px solid {P['linestrong']}; border-radius: 6px; padding: 10px 14px; }}
    .rf-toast, .rf-toast.error, .rf-toast.warn {{ color: {P['fg']}; }}
    .rf-toast.error {{ border-left: 4px solid {P['onair']}; }}
    .rf-toast.warn {{ border-left: 4px solid {P['pfl']}; }}
    .rf-ramp {{ background-color: {P['solid']}; }}
    .rf-cart {{ padding: 0; min-height: 34px; }}
    .rf-cart.playing {{ border: 2px solid {P['go']}; }}
    .rf-cart.ending {{ border: 2px solid {P['onair']}; }}
    .rf-cart.empty {{ opacity: {1.0 if STRONG else 0.6}; }}
    .rf-cart.drop, .rf-row.drop {{ border-top: 3px solid {P['accent']}; }}
    .rf-row.dim label {{ color: {P['fg3']}; }}
    .rf-row.conflict {{ background-color: {P['onairsoft']}; }}
    .rf-invalid {{ border-color: {P['onair']}; box-shadow: inset 0 0 0 1px {P['onair']}; }}
    .rf-warn {{ color: {P['onair']}; }}
    .rf-updcard {{ background-color: {P['layer']}; border: 1px solid {P['line']}; border-radius: 14px; padding: 18px 20px 16px 20px; }}
    .rf-updcard.available {{ border: 2px solid {'#b6ef76' if dark else '#285c20'}; }}
    .rf-frog {{ color: {'#b6ef76' if dark else '#285c20'}; }}
    window.rf button.rf-frogbtn, .rf-bg button.rf-frogbtn {{ background-image: none; background-color: {'#b6ef76' if dark else '#285c20'}; border-color: {'#b6ef76' if dark else '#285c20'}; padding: 6px 16px; font-weight: 600; }}
    window.rf button.rf-frogbtn label, window.rf button.rf-frogbtn image {{ color: {'#14230c' if dark else '#ffffff'}; }}
    window.rf button.rf-frogbtn:hover {{ background-color: {'#c8f593' if dark else '#336f29'}; }}
    frame.rf-cuerow {{ background-color: {P['layer']}; border: 1px solid {P['line']}; border-radius: 8px; }}
    frame.rf-cuerow.active {{ border: 2px solid {P['accent']}; }}
    frame.rf-cuerow > border {{ border: none; }}
    window.rf button:checked, .rf-bg button:checked {{ background-image: none; background-color: {P['accent']}; color: {P['accentfg']}; border-color: {P['accent']}; }}
    window.rf button:checked label {{ color: {P['accentfg']}; }}
    window.rf button.rf-voice-recording, .rf-bg button.rf-voice-recording {{ background-image: none; background-color: #b91c1c; border-color: #b91c1c; color: #ffffff; }}
    window.rf button.rf-voice-recording label, .rf-bg button.rf-voice-recording label {{ color: #ffffff; }}
    window.rf button.rf-voice-recording:hover {{ background-color: #991b1b; border-color: #991b1b; }}
    window.rf button.rf-onair:checked {{ background-color: {P['onair']}; border-color: {P['onair']}; }}
    '''
    css = f'''
    window.rf * {{ font-size: {size:.1f}px; }}
    .rf-mono {{ font-family: "DejaVu Sans Mono", "Noto Sans Mono", monospace; }}
    .rf-big {{ font-size: {size * 2.15:.1f}px; font-weight: 600; }}
    .rf-clock {{ font-size: {size * 1.6:.1f}px; font-weight: 600; }}
    .rf-title {{ font-size: {size * 1.2:.1f}px; font-weight: 600; }}
    .rf-head {{ font-size: {size * 1.07:.1f}px; font-weight: 600; }}
    window.rf .rf-updhead {{ font-size: {size * 1.55:.1f}px; font-weight: 600; }}
    .rf-small {{ font-size: {size * 0.85:.1f}px; }}
    .rf-ramptime {{ font-size: {size * 7:.1f}px; font-weight: bold; }}
    .rf-ramplabel {{ font-size: {size * 1.6:.1f}px; font-weight: bold; letter-spacing: 6px; }}
    ''' + colors
    if _css is None:
        _css = Gtk.CssProvider()
        Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), _css, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
    _css.load_from_data(css.encode())
    return dark


# ══════════════ Beschriftete Bedienelemente ══════════════

def acc(widget, name=None, desc=None, role=None):
    a = widget.get_accessible()
    if a is not None:
        if name is not None and a.get_name() != name:
            a.set_name(name)
        if desc is not None and a.get_description() != desc:
            a.set_description(desc)
        if role is not None:
            a.set_role(role)
    return widget


def tip(widget, text):
    if (widget.get_tooltip_text() or '') != (text or ''):
        widget.set_tooltip_text(text or None)


def cls(widget, name, on=True):
    ctx = widget.get_style_context()
    if on and not ctx.has_class(name):
        ctx.add_class(name)
    elif not on and ctx.has_class(name):
        ctx.remove_class(name)


def vis(widget, on):
    if widget.get_visible() != bool(on):
        widget.set_visible(bool(on))
        if on:
            widget.set_no_show_all(False)


def text(label, s):
    s = s or ''
    if label.get_text() != s:
        label.set_text(s)


def lbl(s='', css=None, xalign=0.0, wrap=False, ellipsize=False, selectable=False):
    l = Gtk.Label(label=s, xalign=xalign)
    if wrap:
        l.set_line_wrap(True)
        l.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
    if ellipsize:
        l.set_ellipsize(Pango.EllipsizeMode.END)
    if selectable:
        l.set_selectable(True)
    for c in (css or '').split():
        cls(l, c)
    return l


def quiet(label):
    """Schnell wechselnde Zahlen (Restzeit, Pegel) – für Screenreader stumm; abfragen per Alt-Taste."""
    a = label.get_accessible()
    if a is not None:
        a.set_role(Atk.Role.REDUNDANT_OBJECT)
    return label


def btn(label, name=None, tooltip=None, click=None, keys=None):
    b = Gtk.Button(label=label)
    b.set_use_underline(False)
    acc(b, name or label, (tooltip or '') + ((' (' + keys + ')') if keys and keys not in (tooltip or '') else '') or None)
    if tooltip:
        b.set_tooltip_text(tooltip + ((' (' + keys + ')') if keys and keys not in tooltip else ''))
    if click:
        b.connect('clicked', lambda *_: click())
    return b


class Toggle(Gtk.ToggleButton):
    """Umschalter, dessen Zustand aus der Engine kommt: Klick sendet den Befehl, Anzeige folgt dem Tick."""

    def __init__(self, label, name, tooltip, click, keys=None):
        super().__init__(label=label)
        self._sync = False
        acc(self, name, (tooltip or '') + ((' (' + keys + ')') if keys and keys not in (tooltip or '') else ''))
        if tooltip:
            self.set_tooltip_text(tooltip + ((' (' + keys + ')') if keys and keys not in tooltip else ''))
        self._click = click
        self.connect('toggled', self._on)

    def _on(self, *_):
        if self._sync:
            return
        # Zustand gleich zurücksetzen – die Engine meldet den echten Zustand im nächsten Tick
        self._sync = True
        self.set_active(not self.get_active())
        self._sync = False
        if self._click:
            self._click()

    def show_state(self, on):
        if self.get_active() != bool(on):
            self._sync = True
            self.set_active(bool(on))
            self._sync = False


class Flow(Gtk.FlowBox):
    """Umbrechende Knopfreihe (wie WrapPanel). Die Zellen selbst sind nicht fokussierbar – sonst gäbe es pro Knopf
    einen zusätzlichen, leeren Tab-Stopp für Screenreader."""

    def __init__(self, per_line=8, spacing=4):
        super().__init__()
        self.set_selection_mode(Gtk.SelectionMode.NONE)
        self.set_homogeneous(False)
        self.set_max_children_per_line(per_line)
        self.set_column_spacing(spacing)
        self.set_row_spacing(spacing)
        self.set_valign(Gtk.Align.START)

    def add(self, w):
        super().add(w)
        child = w.get_parent()
        if isinstance(child, Gtk.FlowBoxChild):
            child.set_can_focus(False)
        return w

    def pack_start(self, w, *_):
        return self.add(w)


def frame(name, child=None, css='rf-pane'):
    """Bereich mit Namen – Orca sagt beim Betreten „Playlist, Bereich“."""
    box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
    cls(box, css)
    acc(box, name, role=Atk.Role.PANEL)
    if child is not None:
        box.pack_start(child, True, True, 0)
    return box


def scrolled(child, h=Gtk.PolicyType.NEVER, v=Gtk.PolicyType.AUTOMATIC):
    s = Gtk.ScrolledWindow()
    s.set_policy(h, v)
    s.add(child)
    s.set_hexpand(True)
    s.set_vexpand(True)
    return s


def menu_item(label, action=None, accel=None, check=None):
    if check is not None:
        mi = Gtk.CheckMenuItem.new_with_mnemonic(label)
        mi.set_active(bool(check))
    else:
        mi = Gtk.MenuItem.new_with_mnemonic(label)
    if accel:
        child = mi.get_child()
        if isinstance(child, Gtk.AccelLabel):
            # nur Anzeige der Taste (die Tasten selbst wertet das Hauptfenster aus, wie unter Windows)
            box = Gtk.Box(spacing=24)
            mi.remove(child)
            l1 = Gtk.Label(label=child.get_label(), use_underline=True, xalign=0)
            l1.set_mnemonic_widget(mi)
            l2 = lbl(accel, 'rf-dim', xalign=1)
            box.pack_start(l1, True, True, 0)
            box.pack_end(l2, False, False, 0)
            mi.add(box)
            acc(mi, label.replace('_', ''), accel)
    if action:
        mi.connect('activate', lambda *_: action())
    return mi


def popup(items, widget=None, event=None):
    """Kontextmenü aus [(Text, Aktion, Taste)] – None = Trennlinie."""
    m = Gtk.Menu()
    for it in items:
        if it is None:
            m.append(Gtk.SeparatorMenuItem())
            continue
        m.append(menu_item(it[0], it[1], it[2] if len(it) > 2 else None))
    m.show_all()
    if widget is not None:
        m.attach_to_widget(widget, None)
    if event is not None:
        m.popup_at_pointer(event)
    elif widget is not None:
        m.popup_at_widget(widget, Gdk.Gravity.SOUTH_WEST, Gdk.Gravity.NORTH_WEST, None)
    else:
        m.popup_at_pointer(None)
    m.select_first(False) if event is None else None
    return m


def ask(parent, question, title='Radiofrog', warn=False):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.WARNING if warn else Gtk.MessageType.QUESTION,
                          buttons=Gtk.ButtonsType.NONE, text=question)
    d.set_title(title)
    d.add_button(T('Nein'), Gtk.ResponseType.NO)
    d.add_button(T('Ja'), Gtk.ResponseType.YES)
    d.set_default_response(Gtk.ResponseType.NO)
    r = d.run()
    d.destroy()
    return r == Gtk.ResponseType.YES


def message(parent, text_, title='Radiofrog'):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.INFO, buttons=Gtk.ButtonsType.OK, text=text_)
    d.set_title(title)
    d.run()
    d.destroy()


AUDIO_EXT = ('.mp3', '.wav', '.m4a', '.aac', '.mp4', '.wma', '.flac', '.aif', '.aiff', '.ogg', '.opus')


def choose(parent, title, save=False, folder=False, multiple=False, filters=None, name=None):
    """Dateiauswahl der Desktopumgebung. filters: [(Bezeichnung, ['*.mp3', …])]."""
    action = Gtk.FileChooserAction.SELECT_FOLDER if folder else Gtk.FileChooserAction.SAVE if save else Gtk.FileChooserAction.OPEN
    d = Gtk.FileChooserNative.new(title, parent, action, T('Speichern') if save else T('Wählen') if folder else T('Öffnen'), T('Abbrechen'))
    d.set_select_multiple(multiple)
    if save:
        d.set_do_overwrite_confirmation(True)
        if name:
            d.set_current_name(name)
    for label, patterns in filters or []:
        f = Gtk.FileFilter()
        f.set_name(label)
        for p in patterns:
            f.add_pattern(p)
            if p != p.upper():
                f.add_pattern(p.upper())
        d.add_filter(f)
    r = d.run()
    files = d.get_filenames() if r == Gtk.ResponseType.ACCEPT else []
    d.destroy()
    return files


AUDIO_FILTER = [(T('Audiodateien'), ['*' + e for e in AUDIO_EXT]), (T('Alle Dateien'), ['*'])]


def expand_files(paths):
    res = []
    for p in paths:
        if os.path.isdir(p):
            for root, _, files in os.walk(p):
                for f in sorted(files, key=str.lower):
                    if f.lower().endswith(AUDIO_EXT):
                        res.append(os.path.join(root, f))
        elif p.lower().endswith(AUDIO_EXT + ('.m3u', '.m3u8')):
            res.append(p)
    return res


# ══════════════ Ansagen für Orca ══════════════

class Speech:
    """Statusmeldungen an den Screenreader.

    Weg 1 (Standard): ATK-Benachrichtigung am Fenster – at-spi2-atk reicht sie als „Announcement“ an Orca weiter;
    Orca spricht sie und zeigt sie als Brailleblitzmeldung. Weg 2: speech-dispatcher direkt (spd-say), falls Orca
    nicht läuft oder die Ansagen ausdrücklich darüber laufen sollen."""

    def __init__(self, window, live_label):
        self.window = window
        self.live = live_label
        self.via = 'auto'
        self.mode = 'both'
        self.last_channel = ''
        self._spd = shutil.which('spd-say')

    @staticmethod
    def orca_running():
        try:
            return subprocess.run(['pgrep', '-x', 'orca'], capture_output=True, timeout=1).returncode == 0
        except (OSError, subprocess.SubprocessError):
            return False

    def say(self, text_, urgent=False):
        if not text_:
            return
        if self.live is not None:
            self.live.set_text(text_)
        via = self.via or 'auto'
        sent = False
        if via in ('auto', 'orca', 'atk', 'uia', 'nvda', 'jaws'):
            # Ansage über das Fenster des Screenreader-Fokus (Dialoge zuerst)
            target = None
            for w in Gtk.Window.list_toplevels():
                if w.is_active():
                    target = w
                    break
            target = target or self.window
            a = target.get_accessible() if target else None
            if a is not None:
                try:
                    a.emit('notification', text_, Atk.Live.ASSERTIVE if urgent else Atk.Live.POLITE)
                    sent = True
                    self.last_channel = T('Orca (Barrierefreiheits-Meldung)')
                except TypeError:
                    try:
                        a.emit('announcement', text_)
                        sent = True
                        self.last_channel = T('Orca (Barrierefreiheits-Meldung)')
                    except TypeError:
                        pass
        if (via == 'speechd' or (via == 'auto' and not self.orca_running())) and self._spd and self.mode != 'braille':
            try:
                args = [self._spd, '-P', 'important' if urgent else 'text']
                subprocess.Popen(args + ['--', text_], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                self.last_channel = 'speech-dispatcher'
                sent = True
            except OSError:
                pass
        return sent


def now_hms():
    return datetime.datetime.now().strftime('%H:%M:%S')
