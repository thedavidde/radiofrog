"""Selbst gezeichnete Anzeigen: Pegel, Wellenform, Fader (in dB für Screenreader), Cart-Regler und Frogmix-Zeitleiste."""
import math, time
from gi.repository import Gtk, Gdk, GLib, Atk
from kit import T, F, P, set_source, rgba, acc, quiet, fader_db, fader_say, pos_to_db, db_to_pos, type_color


class Meter(Gtk.DrawingArea):
    """Stereo-Pegel −60 … 0 dB mit Spitzenhaltung. Für Screenreader unsichtbar (Abfrage mit Alt+V)."""

    def __init__(self, horizontal=False, width=12, height=96):
        super().__init__()
        self.horizontal = horizontal
        self.shown = [0.0, 0.0]
        self.peak = [0.0, 0.0]
        self.peak_at = [0.0, 0.0]
        if horizontal:
            self.set_size_request(-1, height)
        else:
            self.set_size_request(width, height)
        quiet(self)
        self.connect('draw', self.draw)

    @staticmethod
    def pct(db):
        return max(0.0, min(1.0, (db + 60) / 60))

    def set(self, lr):
        if not lr or len(lr) < 2:
            return
        now = time.monotonic()
        changed = False
        for c in range(2):
            p = self.pct(lr[c])
            s = max(p, self.shown[c] - 0.035)
            if abs(s - self.shown[c]) > 0.002:
                self.shown[c] = s
                changed = True
            if p >= self.peak[c] or now - self.peak_at[c] > 1.2:
                if self.peak[c] != p:
                    changed = True
                self.peak[c] = p
                self.peak_at[c] = now
        if changed:
            self.queue_draw()

    def draw(self, _, cr):
        w, h = self.get_allocated_width(), self.get_allocated_height()
        gap = 2
        for c in range(2):
            if self.horizontal:
                bar = (0, c * (h + gap) / 2, w, (h - gap) / 2)
            else:
                bar = (c * (w + gap) / 2, 0, (w - gap) / 2, h)
            set_source(cr, 'meterbg')
            cr.rectangle(*bar)
            cr.fill()
            v = self.shown[c]
            self.seg(cr, bar, 0, min(v, 0.7), 'meterlo')
            if v > 0.7:
                self.seg(cr, bar, 0.7, min(v, 0.9), 'metermid')
            if v > 0.9:
                self.seg(cr, bar, 0.9, v, 'meterhi')
            pk = self.peak[c]
            if pk > 0.01:
                self.seg(cr, bar, max(0, pk - 0.012), pk, 'meterhi' if pk > 0.9 else 'metermid' if pk > 0.7 else 'fg')

    def seg(self, cr, bar, a, b, color):
        if b <= a:
            return
        x, y, w, h = bar
        set_source(cr, color)
        if self.horizontal:
            cr.rectangle(x + w * a, y, w * (b - a), h)
        else:
            cr.rectangle(x, y + h - h * b, w, h * (b - a))
        cr.fill()


class WaveView(Gtk.DrawingArea):
    """Wellenform mit Cue-Punkten. Klick: Position (Anteil 0–1, Umschalt gedrückt?)."""

    def __init__(self, peaks, height=42):
        super().__init__()
        self.peaks = peaks
        self.track = None
        self.pos = None
        self.clicked = None
        self.set_size_request(-1, height)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK)
        quiet(self)
        self.connect('draw', self.draw)
        self.connect('button-press-event', self.press)

    def press(self, _, e):
        w = self.get_allocated_width()
        if w > 0 and e.button == 1 and self.clicked:
            self.clicked(max(0.0, min(1.0, e.x / w)), bool(e.state & Gdk.ModifierType.SHIFT_MASK))
        return True

    def update(self, track, pos):
        if track is self.track and pos == self.pos and not getattr(self, '_pending', False):
            return
        self.track = track
        self.pos = pos
        self.queue_draw()

    def draw(self, _, cr):
        w, h = self.get_allocated_width(), self.get_allocated_height()
        t = self.track
        if not t or w <= 0 or h <= 0:
            return
        dur = t.get('dur') or 1

        def X(s):
            return max(0, min(w, s / dur * w))
        pk = self.peaks(t.get('path'))
        self._pending = pk is None
        px = X(self.pos) if self.pos is not None else -1
        if pk:
            n = len(pk)
            for played in (False, True):
                set_source(cr, 'waveplayed' if played else 'wave')
                for i in range(int(w)):
                    if (i < px) != played:
                        continue
                    v = pk[min(n - 1, int(i / w * n))] / 255.0
                    bh = max(1, v * (h - 4))
                    cr.rectangle(i, (h - bh) / 2, 1, bh)
                cr.fill()
        else:
            set_source(cr, 'linestrong')
            cr.rectangle(0, h / 2 - 1, w, 2)
            cr.fill()
        set_source(cr, 'shade')
        cr.rectangle(0, 0, X(t.get('cueIn', 0)), h)
        cr.rectangle(X(t.get('cueOut', dur)), 0, max(0, w - X(t.get('cueOut', dur))), h)
        cr.fill()

        def mark(s, color):
            if s and 0 < s < dur:
                set_source(cr, color)
                cr.rectangle(round(X(s)), 0, 2, h)
                cr.fill()
        mark(t.get('cueIn'), 'go')
        if (t.get('intro') or 0) > 0:
            mark(t.get('intro'), 'voice')
        if (t.get('fadeOut') or 0) > 0:
            mark(t.get('fadeOut'), 'pfl')
        if (t.get('startNext') or 0) < (t.get('cueOut') or 0):
            mark(t.get('startNext'), 'ad')
        mark(t.get('cueOut'), 'onair')
        if px >= 0:
            set_source(cr, 'fg')
            cr.rectangle(round(px), 0, 2, h)
            cr.fill()


class Fader(Gtk.Scale):
    """Senkrechter Fader wie am Pult. Der Wert für Screenreader ist die Dämpfung in dB (Orca liest z. B. „−3,5“);
    die Tasten bewegen den Fader wie unter Windows in festen Wegstücken. Pos1 = Normalwert, Ende = stumm."""

    def __init__(self, name, default=1.0, height=96, changed=None):
        adj = Gtk.Adjustment(value=pos_to_db(default), lower=-60, upper=0, step_increment=0.5, page_increment=3)
        super().__init__(orientation=Gtk.Orientation.VERTICAL, adjustment=adj)
        self.set_inverted(True)
        self.set_draw_value(False)
        self.set_size_request(-1, height)
        self.set_can_focus(True)
        self.default = default
        self.changed = changed
        self._sync = False
        self._user_at = 0.0
        self._pressed = False
        self.position = default
        acc(self, name, T('Pfeil hoch und runter ändern die Lautstärke, mit Umschalt in größeren Schritten. Pos1 setzt auf ') + fader_db(default) + T(', Ende auf stumm.'))
        self.set_tooltip_text(name + ' – ' + T('Doppelklick: ') + fader_db(default))
        self.connect('value-changed', self._value)
        self.connect('key-press-event', self._key)
        self.connect('button-press-event', self._press)
        self.connect('button-release-event', self._release)
        self.connect('scroll-event', self._scroll)

    def user_active(self):
        return self._pressed or time.monotonic() - self._user_at < 0.6

    def _value(self, *_):
        if self._sync:
            return
        self._user_at = time.monotonic()
        self.position = db_to_pos(self.get_value())
        if self.changed:
            self.changed(self.position, not self._pressed)

    def set_user(self, v):
        v = max(0.0, min(1.0, v))
        self.position = v
        self._user_at = time.monotonic()
        self._sync = True
        self.set_value(pos_to_db(v))
        self._sync = False
        if self.changed:
            self.changed(v, True)

    def _key(self, _, e):
        k = e.keyval
        shift = bool(e.state & Gdk.ModifierType.SHIFT_MASK)
        v = self.position
        if k in (Gdk.KEY_Up, Gdk.KEY_Right, Gdk.KEY_KP_Up):
            v += 0.1 if shift else 0.02
        elif k in (Gdk.KEY_Down, Gdk.KEY_Left, Gdk.KEY_KP_Down):
            v -= 0.1 if shift else 0.02
        elif k in (Gdk.KEY_Page_Up, Gdk.KEY_KP_Page_Up):
            v += 0.1
        elif k in (Gdk.KEY_Page_Down, Gdk.KEY_KP_Page_Down):
            v -= 0.1
        elif k in (Gdk.KEY_Home, Gdk.KEY_KP_Home):
            v = self.default
        elif k in (Gdk.KEY_End, Gdk.KEY_KP_End):
            v = 0
        else:
            return False
        self.set_user(v)
        return True

    def _press(self, _, e):
        if e.type == Gdk.EventType._2BUTTON_PRESS:
            self.set_user(self.default)
            return True
        self._pressed = True
        return False

    def _release(self, *_):
        self._pressed = False
        self._user_at = time.monotonic()
        if self.changed:
            self.changed(self.position, True)
        return False

    def _scroll(self, _, e):
        d = 0
        if e.direction == Gdk.ScrollDirection.UP:
            d = 1
        elif e.direction == Gdk.ScrollDirection.DOWN:
            d = -1
        elif e.direction == Gdk.ScrollDirection.SMOOTH:
            d = -1 if e.delta_y > 0 else 1 if e.delta_y < 0 else 0
        if d:
            self.set_user(self.position + d * 0.02)
        return True

    def sync(self, v):
        """Wert aus der Engine übernehmen (nicht während der Bedienung)."""
        if self.user_active() or abs(self.position - v) < 0.0005:
            return
        self.position = v
        self._sync = True
        self.set_value(pos_to_db(v))
        self._sync = False


class VolBar(Gtk.DrawingArea):
    """Kleiner senkrechter Lautstärkebalken an einer Cart-Taste (Maus: ziehen, Rad, Doppelklick = 0 dB)."""

    def __init__(self, changed):
        super().__init__()
        self.value = 1.0
        self.changed = changed
        self.dragging = False
        self.set_size_request(7, -1)
        self.set_margin_top(3)
        self.set_margin_bottom(3)
        self.set_margin_end(3)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.SCROLL_MASK)
        quiet(self)
        self.connect('draw', self.draw)
        self.connect('button-press-event', self.press)
        self.connect('button-release-event', self.release)
        self.connect('motion-notify-event', self.motion)
        self.connect('scroll-event', self.scroll)

    def apply(self, y, final):
        self.set(1 - y / max(1, self.get_allocated_height()))
        self.changed(self.value, final)

    def press(self, _, e):
        if e.type == Gdk.EventType._2BUTTON_PRESS:
            self.set(1)
            self.changed(1, True)
            return True
        self.dragging = True
        self.apply(e.y, False)
        return True

    def release(self, _, e):
        if self.dragging:
            self.dragging = False
            self.apply(e.y, True)
        return True

    def motion(self, _, e):
        if self.dragging:
            self.apply(e.y, False)
        return True

    def scroll(self, _, e):
        d = 1 if e.direction == Gdk.ScrollDirection.UP else -1 if e.direction == Gdk.ScrollDirection.DOWN else (-1 if e.delta_y > 0 else 1)
        self.set(self.value + d * 0.03)
        self.changed(self.value, True)
        return True

    def set(self, v):
        v = max(0.0, min(1.0, v))
        if abs(v - self.value) < 0.001:
            return
        self.value = v
        self.set_tooltip_text(T('Lautstärke ') + fader_db(v))
        self.queue_draw()

    def draw(self, _, cr):
        w, h = self.get_allocated_width(), self.get_allocated_height()
        set_source(cr, 'meterbg')
        cr.rectangle(0, 0, w, h)
        cr.fill()
        set_source(cr, 'pfl' if self.value < 0.999 else 'fg3')
        cr.rectangle(0, h * (1 - self.value), w, h * self.value)
        cr.fill()


class Timeline(Gtk.DrawingArea):
    """Frogmix: Wellenformen des Übergangs. Ziehen am Einsatz/Blende, Klick setzt die Vorhörposition.
    Alles auch über die beschrifteten Knöpfe bedienbar – die Zeichnung ist für Screenreader unsichtbar."""
    LEFT, TOP, ROW = 16, 34, 112

    def __init__(self):
        super().__init__()
        self.clips = []
        self.incoming = 0
        self.start = 0.0
        self.seconds = 30.0
        self.cursor = 0.0
        self.peaks = {}
        self.seek = self.move_incoming = self.change_fade = None
        self._drag = 0
        self._origin = 0
        self._delta = 0.0
        self.set_size_request(-1, 254)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK)
        acc(self, T('Wellenformen des Übergangs; Einsatz und Blende auch über die beschrifteten Tastaturknöpfe ändern.'))
        self.connect('draw', self.draw)
        self.connect('button-press-event', self.press)
        self.connect('motion-notify-event', self.motion)
        self.connect('button-release-event', self.release)

    def visible_clips(self):
        if not self.clips:
            return []
        i = self.incoming
        pair = self.clips[max(0, i - 1):i + 1] if i > 0 else self.clips[0:1]
        nxt = self.clips[i + 1] if i + 1 < len(self.clips) else None
        if nxt and nxt['start'] < self.start + self.seconds and nxt['end'] > self.start:
            pair = pair + [nxt]
        return pair

    def X(self, at):
        w = self.get_allocated_width()
        return self.LEFT + (at - self.start) / self.seconds * max(1, w - self.LEFT * 2)

    def time_at(self, x):
        w = self.get_allocated_width()
        return self.start + (x - self.LEFT) / max(1, w - self.LEFT * 2) * self.seconds

    def text(self, cr, s, x, y, color='fg', size=12):
        set_source(cr, color)
        cr.set_font_size(size)
        cr.move_to(x, y + size)
        cr.show_text(s or '')

    def draw(self, _, cr):
        w, h = self.get_allocated_width(), self.get_allocated_height()
        cr.set_source_rgb(14 / 255, 25 / 255, 38 / 255)
        cr.rectangle(0, 0, w, h)
        cr.fill()
        rows = self.visible_clips()
        want = self.TOP + max(2, len(rows)) * self.ROW + 25
        if abs(want - h) > 1:
            self.set_size_request(-1, want)
        step = 1 if self.seconds <= 15 else 5 if self.seconds <= 40 else 10
        at = math.ceil(self.start / step) * step
        while at < self.start + self.seconds:
            x = self.X(at)
            cr.set_source_rgb(48 / 255, 66 / 255, 86 / 255)
            cr.rectangle(x, 28, 1, h - 48)
            cr.fill()
            s = int(max(0, at))
            self.text(cr, f'{s // 60:02}:{s % 60:02}' if s < 3600 else f'{s // 3600:02}:{s % 3600 // 60:02}:{s % 60:02}', x + 3, 5, 'fg', 11)
            at += step
        colors = {'voice': (102, 193, 237), 'jingle': (240, 187, 79)}
        inc = self.clips[self.incoming] if 0 <= self.incoming < len(self.clips) else None
        prev = self.clips[self.incoming - 1] if self.incoming > 0 else None
        for row, clip in enumerate(rows):
            y = self.TOP + row * self.ROW
            shift = self._delta if clip is inc and self._drag == 1 else 0
            vs, ve = clip['start'] + shift, clip['end'] + shift
            x, end = max(self.LEFT, self.X(vs)), min(w - self.LEFT, self.X(ve))
            self.text(cr, (clip.get('display') or '') + ' · ' + (clip.get('kind') or ''), self.LEFT, y)
            if end <= x:
                continue
            r, g, b = colors.get(clip.get('type'), (114, 207, 139))
            cr.set_source_rgba(140 / 255, 192 / 255, 200 / 255, 34 / 255)
            cr.rectangle(x, y + 23, end - x, 48)
            cr.fill()
            cr.set_source_rgb(r / 255, g / 255, b / 255)
            cr.set_line_width(1)
            cr.rectangle(x, y + 23, end - x, 48)
            cr.stroke()
            pk = self.peaks.get(clip['id'])
            if pk:
                n = len(pk)
                for j in range(n):
                    px = self.LEFT + j / n * (w - self.LEFT * 2) + shift / self.seconds * (w - self.LEFT * 2)
                    if px < x or px > end:
                        continue
                    amp = pk[j] * 21
                    cr.rectangle(px, y + 47 - amp, 1, max(1, amp * 2))
                cr.fill()
            else:
                self.text(cr, T('Wellenform wird geladen …'), x + 8, y + 37, 'fg', 11)
            out = clip['fadeOut']
            if self._drag == 2 and clip is prev:
                out = max(0, min(clip['length'], clip['fadeOut'] - self._delta))
            sx, ex = self.X(vs), self.X(ve)
            fi, fo = self.X(vs + clip['fadeIn']), self.X(ve - out)
            cr.save()
            cr.rectangle(x, y + 23, end - x, 48)
            cr.clip()
            set_source(cr, 'fg')
            cr.set_line_width(1.5)
            cr.move_to(sx, y + 70)
            cr.line_to(fi, y + 25)
            cr.line_to(fo, y + 25)
            cr.line_to(ex, y + 70)
            cr.stroke()
            cr.restore()
            if clip is inc and self.LEFT <= sx < w - self.LEFT:
                set_source(cr, 'fg')
                cr.rectangle(sx - 1, y + 23, 3, 51)
                cr.fill()
                self.text(cr, T('Einsatz'), sx + 5, y + 74, 'fg', 10)
            if clip is prev and self.LEFT <= fo < w - self.LEFT:
                cr.arc(fo, y + 25, 4, 0, 2 * math.pi)
                cr.fill()
        c = self.X(self.cursor)
        if self.LEFT <= c <= w - self.LEFT:
            cr.set_source_rgb(1, 0.65, 0)
            cr.rectangle(c - 1, 28, 2, h - 48)
            cr.fill()

    def press(self, _, e):
        self._origin = e.x
        self._delta = 0
        self._drag = 0
        b = self.clips[self.incoming] if 0 <= self.incoming < len(self.clips) else None
        a = self.clips[self.incoming - 1] if self.incoming > 0 else None
        iy = self.TOP + self.ROW if self.incoming > 0 else self.TOP
        if self.incoming > 0 and b and (abs(e.x - self.X(b['start'])) < 12 or self.X(b['start']) <= e.x <= self.X(b['end'])) and iy + 20 < e.y < iy + 76:
            self._drag = 1
        elif a and abs(e.x - self.X(a['end'] - a['fadeOut'])) < 12 and self.TOP + 18 < e.y < self.TOP + 74:
            self._drag = 2
        if not self._drag:
            self.cursor = max(0.0, self.time_at(e.x))
            if self.seek:
                self.seek(self.cursor)
            self.queue_draw()
        return True

    def motion(self, _, e):
        if self._drag:
            self._delta = max(-30, min(30, self.time_at(e.x) - self.time_at(self._origin)))
            self.set_tooltip_text((T('Einsatz: ') if self._drag == 1 else T('Blende: ')) + f'{self._delta:+.2f}' + T(' Sekunden'))
            self.queue_draw()
        return True

    def release(self, *_):
        mode, self._drag = self._drag, 0
        self.set_tooltip_text(None)
        self.queue_draw()
        if mode == 1 and self.move_incoming and abs(self._delta) > 0.005:
            self.move_incoming(self._delta)
        elif mode == 2 and self.change_fade and abs(self._delta) > 0.005:
            self.change_fade(-self._delta)
        return True
