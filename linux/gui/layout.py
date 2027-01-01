"""Fenster anpassen: Raster-Anordnung der fünf Hauptbereiche (wie Windows, gleiches JSON-Format) und Bearbeitungsmodus
mit Maus und Tastatur."""
import json
import gi
gi.require_version('Gtk', '3.0')
from gi.repository import Gtk, Gdk, GLib
import kit
from kit import T, F

COLS, ROWS = 24, 24
KEYS = ['players', 'playlist', 'carts', 'library', 'mixer']
MINS = {'players': (6, 3), 'playlist': (6, 4), 'carts': (5, 3), 'library': (5, 3), 'mixer': (8, 2)}
PAD = 5


def default(mixer):
    if mixer:
        return {'players': (0, 0, 13, 5), 'playlist': (0, 5, 13, 14), 'carts': (13, 0, 11, 11), 'library': (13, 11, 11, 8), 'mixer': (0, 19, 24, 5)}
    return {'players': (0, 0, 13, 6), 'playlist': (0, 6, 13, 18), 'carts': (13, 0, 11, 14), 'library': (13, 14, 11, 10), 'mixer': (0, 19, 24, 5)}


def _overlap(a, b):
    return a[0] < b[0] + b[2] and b[0] < a[0] + a[2] and a[1] < b[1] + b[3] and b[1] < a[1] + a[3]


def valid(l, mixer):
    if not l or any(k not in l for k in KEYS):
        return False
    for k in KEYS:
        x, y, w, h = l[k]
        mw, mh = MINS[k]
        if x < 0 or y < 0 or x + w > COLS or y + h > ROWS or w < mw or h < mh:
            return False
    return True


def to_json(l):
    return json.dumps({k: list(l[k]) for k in KEYS}, separators=(',', ':'))


def parse(text, mixer):
    if not text:
        return None
    try:
        o = json.loads(text)
        d = {}
        for k in KEYS:
            a = o[k]
            if len(a) != 4:
                return None
            d[k] = tuple(int(v) for v in a)
        return d if valid(d, mixer) else None
    except Exception:
        return None


def try_set(l, key, r, mixer):
    c = dict(l)
    c[key] = tuple(r)
    return c if valid(c, mixer) else None


def covered(l, key, mixer):
    return [k for k in KEYS if k != key and (mixer or k != 'mixer') and _overlap(l[k], l[key])]


def describe(name, r):
    return F('{0}: Spalte {1}, Zeile {2}, Breite {3}, Höhe {4}', name, r[0] + 1, r[1] + 1, r[2], r[3])


def pane_title(k):
    return {'players': 'Player', 'playlist': 'Playlist', 'carts': 'Cartwall', 'library': T('Bibliothek')}.get(k, T('Mischpult'))


_css_done = False


def _ensure_css():
    global _css_done
    if _css_done:
        return
    _css_done = True
    p = Gtk.CssProvider()
    p.load_from_data(b""".rf-editframe { background-color: rgba(16,16,20,0.78); border: 3px solid #5aa9ff; border-radius: 8px; }
.rf-editframe.rf-editfocus { border-width: 5px; border-color: #ffd04a; }
.rf-editbar { background-color: rgba(24,24,30,0.92); border: 1px solid rgba(255,255,255,0.35); border-radius: 10px; padding: 6px 10px; }
.rf-edittitle { color: #ffffff; font-size: 20px; font-weight: 600; }
.rf-editinfo { color: #d0d0d8; font-size: 13px; }""")
    Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), p, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION + 5)


class LayoutHost(Gtk.Container):
    __gtype_name__ = 'RfLayoutHost'

    def __init__(self):
        super().__init__()
        self.set_has_window(False)
        self.set_redraw_on_allocate(True)
        self.panes = {}
        self.extra = []          # Bearbeitungsrahmen, Leiste
        self.simple_now = None
        self.simple = False
        self.custom = False
        self.mixer_on = True
        self.cells = default(True)
        self.bar = None
        self.frames = {}

    # ── Container ──
    def register(self, key, w):
        self.panes[key] = w
        w.set_parent(self)

    def set_simple_now(self, w):
        self.simple_now = w
        w.set_parent(self)

    def add_extra(self, w):
        self.extra.append(w)
        w.set_parent(self)

    def remove_extra(self, w):
        if w in self.extra:
            self.extra.remove(w)
            w.unparent()

    def _all(self):
        out = list(self.panes.values())
        if self.simple_now is not None:
            out.append(self.simple_now)
        return out + self.extra

    def do_add(self, w):
        self.add_extra(w)

    def do_remove(self, w):
        self.remove_extra(w)

    def do_forall(self, include_internals, callback, *data):
        for w in self._all():
            callback(w, *data)

    def do_get_preferred_width(self):
        return 700, 1000

    def do_get_preferred_height(self):
        return 400, 700

    def set_custom(self, on):
        self.custom = on
        self.queue_resize()

    def set_cells(self, c):
        self.cells = c
        self.queue_resize()

    # ── Geometrie ──
    def _area(self, w, h):
        return PAD, 0, max(0, w - 2 * PAD), max(0, h - PAD)

    def cell_size(self):
        a = self.get_allocation()
        x, y, w, h = self._area(a.width, a.height)
        return w / COLS, h / ROWS

    def cell_rect(self, c, w, h):
        ax, ay, aw, ah = self._area(w, h)
        cw, ch = aw / COLS, ah / ROWS
        return (ax + c[0] * cw + PAD, ay + c[1] * ch + PAD, max(0, c[2] * cw - 2 * PAD), max(0, c[3] * ch - 2 * PAD))

    def rect_to_cell(self, r, w, h):
        ax, ay, aw, ah = self._area(w, h)
        cw, ch = aw / COLS, ah / ROWS
        x0 = round((r[0] - PAD - ax) / cw)
        y0 = round((r[1] - PAD - ay) / ch)
        x1 = round((r[0] + r[2] + PAD - ax) / cw)
        y1 = round((r[1] + r[3] + PAD - ay) / ch)
        return (x0, y0, x1 - x0, y1 - y0)

    @staticmethod
    def _shown(w):
        return w is not None and w.get_visible()

    def compute(self, W, H):
        d = {}
        pw = self.panes
        if self.simple:
            w = max(0, W - 20)
            top = 4
            if self._shown(self.simple_now):
                h = self.simple_now.get_preferred_height_for_width(w)[1]
                d['#simple'] = (10, top, w, h)
                top += h + 10
            d['playlist'] = (10, top, w, max(0, H - top - 6))
            return d
        if self.custom:
            for k in KEYS:
                if k in self.cells and self._shown(pw.get(k)):
                    d[k] = self.cell_rect(self.cells[k], W, H)
            return d
        bottom = H - 6
        if self._shown(pw.get('mixer')):
            mh = pw['mixer'].get_preferred_height_for_width(max(1, W - 20))[1]
            d['mixer'] = (10, max(0, H - mh - 10), max(0, W - 20), mh)
            bottom = max(0, H - mh - 10 - 6)
        ax, ay, aw = 10, 4, max(0, W - 20)
        ah = max(0, bottom - ay)
        left_w = max(min(420, aw), (aw - 10) * 1.12 / 2.12)
        right_w = max(0, aw - 10 - left_w)
        if right_w < 380 and aw - 10 - 380 >= 420:
            right_w = 380
            left_w = aw - 10 - right_w
        ph = 0
        if self._shown(pw.get('players')):
            ph = min(pw['players'].get_preferred_height_for_width(int(left_w))[1], ah)
            d['players'] = (ax, ay, left_w, ph)
        pl_top = ay + (ph + 10 if ph > 0 else 0)
        d['playlist'] = (ax, pl_top, left_w, max(0, ay + ah - pl_top))
        rx = ax + left_w + 10
        cart_h = max(min(250, ah), (ah - 10) * 1.5 / 2.5)
        if ah - 10 - cart_h < 180 and ah - 10 - 180 >= 250:
            cart_h = ah - 10 - 180
        d['carts'] = (rx, ay, right_w, max(0, cart_h))
        d['library'] = (rx, ay + cart_h + 10, right_w, max(0, ah - cart_h - 10))
        return d

    def current_rects(self):
        a = self.get_allocation()
        return self.compute(a.width, a.height)

    def do_size_allocate(self, alloc):
        self.set_allocation(alloc)
        d = self.compute(alloc.width, alloc.height)
        hide = Gdk.Rectangle()
        for k, w in self.panes.items():
            self._place(w, d.get(k), alloc)
        if self.simple_now is not None:
            self._place(self.simple_now, d.get('#simple'), alloc)
        for w in self.extra:
            key = getattr(w, 'key', None)
            if key is not None:
                self._place(w, d.get(key), alloc)
            elif w is self.bar:
                mw = w.get_preferred_width()[1]
                mh = w.get_preferred_height_for_width(mw)[1]
                r = Gdk.Rectangle()
                r.x, r.y, r.width, r.height = alloc.x + max(0, (alloc.width - mw) // 2), alloc.y + 8, mw, mh
                w.size_allocate(r)

    @staticmethod
    def _place(w, rect, alloc):
        if not w.get_visible():
            return
        r = Gdk.Rectangle()
        if rect is None:
            r.x, r.y, r.width, r.height = alloc.x, alloc.y, 1, 1
        else:
            r.x, r.y, r.width, r.height = alloc.x + int(rect[0]), alloc.y + int(rect[1]), max(1, int(rect[2])), max(1, int(rect[3]))
        w.size_allocate(r)


class EditFrame(Gtk.EventBox):
    """Rahmen über einem Bereich: ziehen = verschieben, Ränder/Ecken = Größe; per Tastatur siehe App.edit_key."""

    def __init__(self, host, key, title, get, apply, announce):
        super().__init__()
        _ensure_css()
        self.host, self.key, self.title, self._get, self._apply, self._announce = host, key, title, get, apply, announce
        self.set_visible_window(False)
        self.set_can_focus(True)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        kit.cls(box, 'rf-editframe')
        self.box = box
        t = Gtk.Label(label=title)
        kit.cls(t, 'rf-edittitle')
        t.set_vexpand(True)
        t.set_valign(Gtk.Align.END)
        self.info = Gtk.Label()
        kit.cls(self.info, 'rf-editinfo')
        self.info.set_vexpand(True)
        self.info.set_valign(Gtk.Align.START)
        box.pack_start(t, True, True, 0)
        box.pack_start(self.info, True, True, 0)
        self.add(box)
        self.connect('focus-in-event', lambda *_: (kit.cls(box, 'rf-editfocus', True), False)[-1])
        self.connect('focus-out-event', lambda *_: (kit.cls(box, 'rf-editfocus', False), False)[-1])
        self.connect('button-press-event', self.on_press)
        self.connect('button-release-event', self.on_release)
        self.connect('motion-notify-event', self.on_motion)
        self.drag = False
        self.zone = ''
        self.refresh()
        kit.acc(self, title + ', ' + T('Fensterbereich'), T('Pfeiltasten verschieben den Bereich, Umschalt plus Pfeiltasten ändern die Größe, Strg macht größere Schritte. Tab wechselt zum nächsten Bereich, Escape beendet.'))

    def refresh(self):
        r = self._get(self.key)
        self.info.set_text(F('Spalte {0}, Zeile {1} · {2} × {3}', r[0] + 1, r[1] + 1, r[2], r[3]))

    def zone_at(self, x, y):
        a = self.get_allocation()
        e = 12
        z = ''
        if y < e:
            z += 'T'
        elif y > a.height - e:
            z += 'B'
        if x < e:
            z += 'L'
        elif x > a.width - e:
            z += 'R'
        return z

    def _cursor(self, z):
        name = {'': 'move', 'L': 'ew-resize', 'R': 'ew-resize', 'T': 'ns-resize', 'B': 'ns-resize', 'TL': 'nwse-resize', 'BR': 'nwse-resize', 'TR': 'nesw-resize', 'BL': 'nesw-resize'}.get(z, 'move')
        win = self.get_window()
        if win:
            win.set_cursor(Gdk.Cursor.new_from_name(win.get_display(), name))

    def on_press(self, w, e):
        if e.button != 1:
            return False
        self.grab_focus()
        self.zone = self.zone_at(e.x, e.y)
        self.start = (e.x_root, e.y_root)
        self.orig = self._get(self.key)
        self.drag = True
        return True

    def on_motion(self, w, e):
        if not self.drag:
            self._cursor(self.zone_at(e.x, e.y))
            return False
        cw, ch = self.host.cell_size()
        if cw <= 0 or ch <= 0:
            return True
        dx = round((e.x_root - self.start[0]) / cw)
        dy = round((e.y_root - self.start[1]) / ch)
        x, y, ww, hh = self.orig
        z = self.zone
        if not z:
            x += dx
            y += dy
        else:
            if 'L' in z:
                x += dx
                ww -= dx
            if 'R' in z:
                ww += dx
            if 'T' in z:
                y += dy
                hh -= dy
            if 'B' in z:
                hh += dy
        if (x, y, ww, hh) != tuple(self._get(self.key)):
            if self._apply(self.key, (x, y, ww, hh)):
                self.refresh()
        return True

    def on_release(self, w, e):
        if self.drag:
            self.drag = False
            self._announce(describe(self.title, self._get(self.key)))
        return True


class LayoutMixin:
    """Wird in App eingemischt: Fenster anpassen."""
    editing = False

    def layout_media(self):
        return (self.full or {}).get('settings', {})

    def mixer_on(self):
        return bool(self.layout_media().get('showMixer', True))

    def apply_layout(self):
        if self.editing or not hasattr(self, 'host'):
            return
        mixer = self.mixer_on()
        self.host.mixer_on = mixer
        parsed = parse(self.layout_media().get('uiLayout'), mixer)
        if parsed:
            self.host.set_cells(parsed)
            self.host.set_custom(True)
        else:
            self.host.set_custom(False)

    def edit_layout(self):
        if self.editing:
            return
        if self.simple:
            self.say(T('In der Einfachen Ansicht gibt es nur Playlist und laufenden Titel. Zum Anpassen zuerst die Einfache Ansicht beenden.'), True)
            return
        if self.full is None:
            return
        self.edit_backup = self.layout_media().get('uiLayout') or ''
        mixer = self.mixer_on()
        start = parse(self.edit_backup, mixer)
        if start is None:
            a = self.host.get_allocation()
            conv = dict(default(mixer))
            for k, r in self.host.current_rects().items():
                if k in KEYS:
                    conv[k] = self.host.rect_to_cell(r, a.width, a.height)
            for k in KEYS:
                mw, mh = MINS[k]
                x, y, w, h = conv[k]
                conv[k] = (x, y, max(w, mw), max(h, mh))
            start = conv if valid(conv, mixer) else default(mixer)
        self.work = start
        self.editing = True
        self.host.mixer_on = mixer
        self.host.set_cells(self.work)
        self.host.set_custom(True)
        self.host.frames = {}
        for k in KEYS:
            pane = self.host.panes.get(k)
            if pane is None:
                continue
            pane.set_sensitive(False)
            if not pane.get_visible():
                continue
            f = EditFrame(self.host, k, pane_title(k), lambda kk: self.work[kk], self.edit_set, lambda t: self.say(t, True))
            f.key = k
            self.host.frames[k] = f
            self.host.add_extra(f)
            f.show_all()
        bar = Gtk.Box(spacing=6)
        kit.cls(bar, 'rf-editbar')
        t = Gtk.Label(label=T('Fenster anpassen'))
        kit.cls(t, 'rf-edittitle')
        bar.pack_start(t, False, False, 8)
        for label, tip, fn in ((T('Fertig'), T('Anordnung speichern'), lambda *_: self.edit_end(True)),
                               (T('Standard'), T('Standardanordnung wiederherstellen'), lambda *_: self.edit_reset()),
                               (T('Abbrechen'), T('Änderungen verwerfen'), lambda *_: self.edit_end(False))):
            b = Gtk.Button(label=label)
            kit.acc(b, label, tip)
            b.connect('clicked', fn)
            bar.pack_start(b, False, False, 0)
        self.edit_bar = bar
        self.host.bar = bar
        self.host.add_extra(bar)
        bar.show_all()
        self.say(T('Fenster anpassen. Pfeiltasten verschieben den gewählten Bereich, Umschalt plus Pfeiltasten ändern seine Größe, Strg macht größere Schritte. Tab wechselt den Bereich. Enter speichert, Escape bricht ab.'), True)
        first = next(iter(self.host.frames.values()), None)
        if first:
            GLib.idle_add(lambda: (first.grab_focus(), False)[-1])

    def edit_set(self, key, r):
        n = try_set(self.work, key, r, self.mixer_on())
        if n is None:
            return False
        self.work = n
        self.host.set_cells(n)
        for f in self.host.frames.values():
            f.refresh()
        return True

    def edit_reset(self):
        if not self.editing:
            return
        self.work = default(self.mixer_on())
        self.host.set_cells(self.work)
        for f in self.host.frames.values():
            f.refresh()
        self.say(T('Standardanordnung. Mit Fertig speichern.'), True)

    def edit_end(self, save):
        if not self.editing:
            return
        self.editing = False
        for f in list(self.host.frames.values()):
            self.host.remove_extra(f)
        self.host.frames = {}
        if getattr(self, 'edit_bar', None) is not None:
            self.host.remove_extra(self.edit_bar)
        self.host.bar = None
        self.edit_bar = None
        for k in KEYS:
            p = self.host.panes.get(k)
            if p is not None:
                p.set_sensitive(True)
        mixer = self.mixer_on()
        if save:
            d = default(mixer)
            js = '' if all(tuple(self.work[k]) == d[k] for k in KEYS) else to_json(self.work)
            if self.full is not None:
                self.full.setdefault('settings', {})['uiLayout'] = js
            self.send(type='ui.prefs', uiLayout=js)
        else:
            js = self.edit_backup or ''
        parsed = parse(js, mixer)
        if parsed:
            self.host.set_cells(parsed)
            self.host.set_custom(True)
        else:
            self.host.set_custom(False)
        self.say(T('Anordnung gespeichert.') if save else T('Abgebrochen. Anordnung unverändert.'), True)
        GLib.idle_add(lambda: (self.focus_area('playlist'), False)[-1])

    def edit_key(self, e):
        """Tasten im Bearbeitungsmodus; True = verarbeitet."""
        from keys import key_name
        name = key_name(e)
        st = e.state
        ctrl = bool(st & Gdk.ModifierType.CONTROL_MASK)
        shift = bool(st & Gdk.ModifierType.SHIFT_MASK)
        if st & Gdk.ModifierType.MOD1_MASK:
            return False
        if name == 'Escape':
            self.edit_end(False)
            return True
        focused = self.get_focus()
        if not isinstance(focused, EditFrame):
            if name == 'Enter' and not isinstance(focused, Gtk.Button):
                self.edit_end(True)
                return True
            return False
        if name == 'Enter':
            self.edit_end(True)
            return True
        d = {'ArrowLeft': (-1, 0), 'ArrowRight': (1, 0), 'ArrowUp': (0, -1), 'ArrowDown': (0, 1)}.get(name)
        if d is None:
            return False
        dx, dy = d
        cur = self.work[focused.key]
        for st_ in range(3 if ctrl else 1, 0, -1):
            n = (cur[0], cur[1], cur[2] + dx * st_, cur[3] + dy * st_) if shift else (cur[0] + dx * st_, cur[1] + dy * st_, cur[2], cur[3])
            if self.edit_set(focused.key, n):
                cov = covered(self.work, focused.key, self.mixer_on())
                self.say(describe(focused.title, n) + ('. ' + F('Überdeckt {0}', ', '.join(pane_title(c) for c in cov)) if cov else ''), True)
                return True
        t = (cur[0], cur[1], cur[2] + dx, cur[3] + dy) if shift else (cur[0] + dx, cur[1] + dy, cur[2], cur[3])
        mw, mh = MINS[focused.key]
        if shift and (t[2] < mw or t[3] < mh):
            why = T('Kleiner geht nicht')
        elif t[0] < 0 or t[1] < 0 or t[0] + t[2] > COLS or t[1] + t[3] > ROWS:
            why = T('Am Rand des Fensters')
        else:
            why = T('Nicht möglich')
        self.say(why, True)
        return True
