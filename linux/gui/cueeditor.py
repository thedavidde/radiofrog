"""Cue-Editor wie unter Windows: große zoombare Wellenform mit ziehbaren Markern und Zeitleiste, Transportleiste,
darunter je Cue-Punkt eine Zeile mit ◀ Zeit ▶, Hinspringen, AUTO, SET, Entfernen und TEST. Die Wellenform ist nur
Anzeige (für Orca stumm); Zeitfelder und Positionsregler sind der vollwertige Tastaturweg."""
import math
import gi
gi.require_version('PangoCairo', '1.0')
from gi.repository import Gtk, Gdk, GLib, Pango, PangoCairo  # noqa: E402
import kit
from kit import T, F, acc, cls, lbl, parse_time, parse_num, num, TYPES
from dialogs import Dlg, entry, combo

# Schlüssel, Name, Fähnchen, Farbe, optional, AUTO möglich, Erklärung
MARKS = [
    ('cueIn', 'Cue-In', 'Cue In', (0x3d, 0xdc, 0x84), False, True, T('Start des Titels')),
    ('intro', T('Ramp / Intro-Ende'), 'Ramp', (0xff, 0xd2, 0x3f), True, False, T('Bis hierhin darf moderiert werden – während des Intros zeigt Radiofrog einen großen Countdown')),
    ('fadeOut', T('Ausblenden ab'), 'Fade Out', (0x7c, 0xc4, 0xff), True, False, T('Von hier bis Cue-Out leiser werden')),
    ('startNext', 'Start Next', 'Start Next', (0xff, 0x6b, 0xd6), True, True, T('Hier startet in der Automation der nächste Titel')),
    ('cueOut', 'Cue-Out', 'Cue Out', (0xff, 0x5a, 0x5f), False, True, T('Ende des Titels')),
]
MARK = {m[0]: m for m in MARKS}


def fms(sec):
    """m:ss.mmm wie Fmt.Ms unter Windows."""
    ms = int(round(max(0, sec or 0) * 1000))
    return f'{ms // 60000}:{ms // 1000 % 60:02}.{ms % 1000:03}'


def rgb(c, a=1.0):
    return (c[0] / 255, c[1] / 255, c[2] / 255, a)


class CueWave(Gtk.DrawingArea):
    RULER = 24
    PAD = 6

    def __init__(self, editor):
        super().__init__()
        self.ed = editor
        self.overview = None
        self.detail = None
        self.detail_from = self.detail_span = 0
        self.view_from, self.span = 0.0, 1.0
        self.cursor = 0.0
        self.play = None
        self.hover = None
        self.drag = None
        self.set_size_request(-1, 250)
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK | Gdk.EventMask.POINTER_MOTION_MASK
                        | Gdk.EventMask.LEAVE_NOTIFY_MASK | Gdk.EventMask.SCROLL_MASK | Gdk.EventMask.SMOOTH_SCROLL_MASK)
        kit.quiet(self)
        self.connect('draw', self.draw)
        self.connect('button-press-event', self.press)
        self.connect('button-release-event', self.release)
        self.connect('motion-notify-event', self.motion)
        self.connect('leave-notify-event', lambda *_: (setattr(self, 'hover', None), self.queue_draw()))
        self.connect('scroll-event', self.scroll)

    @property
    def dur(self):
        return self.ed.dur

    def X(self, s):
        return (s - self.view_from) / self.span * self.get_allocated_width()

    def T(self, x):
        return max(0.0, min(self.dur, self.view_from + x / max(1, self.get_allocated_width()) * self.span))

    def set_view(self, start, span, notify=True):
        span = max(min(1.0, self.dur), min(self.dur, span))
        start = max(0.0, min(self.dur - span, start))
        if abs(start - self.view_from) < 1e-6 and abs(span - self.span) < 1e-6:
            return
        self.view_from, self.span = start, span
        self.queue_draw()
        if notify:
            self.ed.view_changed()

    def zoom(self, factor, around):
        frac = (around - self.view_from) / self.span if self.span else .5
        span = self.span * factor
        self.set_view(around - frac * span, span)

    def mark_at(self, x):
        best, bd = None, 7
        for k, *_ in MARKS:
            if not self.ed.visible(k):
                continue
            d = abs(self.X(self.ed.get(k)) - x)
            if d < bd:
                best, bd = k, d
        return best

    def press(self, _, e):
        if e.button != 1:
            return False
        if e.type == Gdk.EventType._2BUTTON_PRESS:
            self.drag = None
            self.ed.play_from(self.T(e.x))
            return True
        if e.type != Gdk.EventType.BUTTON_PRESS:
            return True
        self.drag = self.mark_at(e.x) or ''
        if self.drag == '':
            self.ed.cursor_set(self.T(e.x))
            if self.ed.playing:
                self.ed.preview(self.T(e.x))
        return True

    def motion(self, _, e):
        self.hover = self.T(e.x)
        if self.drag is not None and e.state & Gdk.ModifierType.BUTTON1_MASK:
            if self.drag == '':
                self.ed.cursor_set(self.T(e.x))
            else:
                self.ed.put(self.drag, self.T(e.x), None)
        win = self.get_window()
        if win:
            near = (self.drag not in (None, '')) or (self.drag is None and self.mark_at(e.x))
            win.set_cursor(Gdk.Cursor.new_from_name(self.get_display(), 'col-resize' if near else 'text'))
        self.queue_draw()
        return True

    def release(self, _, e):
        if self.drag:
            k = self.drag
            self.ed.put(k, self.T(e.x), MARK[k][1] + ' ' + fms(self.ed.clamp(k, self.T(e.x))))
        self.drag = None
        return True

    def scroll(self, _, e):
        dy = 0
        if e.direction == Gdk.ScrollDirection.UP:
            dy = -1
        elif e.direction == Gdk.ScrollDirection.DOWN:
            dy = 1
        elif e.direction == Gdk.ScrollDirection.SMOOTH:
            dy = e.delta_y
        if not dy:
            return False
        if e.state & Gdk.ModifierType.SHIFT_MASK:
            self.set_view(self.view_from + (1 if dy > 0 else -1) * self.span * .15, self.span)
        else:
            self.zoom(1.4 if dy > 0 else 1 / 1.4, self.T(e.x))
        return True

    def text(self, cr, s, size, color, x, y, mono=False, bold=True, measure=False):
        layout = PangoCairo.create_layout(cr)
        fd = Pango.FontDescription(('DejaVu Sans Mono' if mono else 'Sans') + (' Bold ' if bold else ' ') + str(size))
        layout.set_font_description(fd)
        layout.set_text(s, -1)
        w, h = layout.get_pixel_size()
        if not measure:
            cr.set_source_rgba(*color)
            cr.move_to(x, y)
            PangoCairo.show_layout(cr, layout)
        return w, h

    @staticmethod
    def rrect(cr, x, y, w, h, r):
        cr.new_sub_path()
        cr.arc(x + w - r, y + r, r, -math.pi / 2, 0)
        cr.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
        cr.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
        cr.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
        cr.close_path()

    def draw(self, _, cr):
        w, h = self.get_allocated_width(), self.get_allocated_height()
        hc = kit.CONTRAST
        bg = (1, 1, 1, 1) if hc else rgb((0x10, 0x15, 0x1c))
        fg = (0, 0, 0, 1) if hc else rgb((0xe8, 0xec, 0xf1))
        dim = (.3, .3, .3, 1) if hc else rgb((0x8b, 0x95, 0xa3))
        cr.set_source_rgba(*bg)
        self.rrect(cr, 0, 0, w, h, 10)
        cr.fill()
        ed = self.ed
        if w <= 0 or h <= self.RULER + 20:
            return
        top, bottom = self.PAD + 20, h - self.RULER - 18
        mid, half = (top + bottom) / 2, (bottom - top) / 2

        # ── Wellenform ──
        detail = self.detail is not None and self.detail_from <= self.view_from + 1e-3 and self.detail_from + self.detail_span >= self.view_from + self.span - 1e-3
        ov = self.overview
        anything = False
        if hc:
            cr.set_source_rgba(0, 0, 0, 1)
        else:
            import cairo
            g = cairo.LinearGradient(0, top, 0, bottom)
            g.add_color_stop_rgb(0, 0x1e / 255, 0x9e / 255, 0x5e / 255)
            g.add_color_stop_rgb(.5, 0x6b / 255, 0xf2 / 255, 0xa8 / 255)
            g.add_color_stop_rgb(1, 0x1e / 255, 0x9e / 255, 0x5e / 255)
            cr.set_source(g)
        for i in range(int(w)):
            a = self.view_from + i / w * self.span
            b = self.view_from + (i + 1) / w * self.span
            v = 0.0
            if detail:
                n = len(self.detail)
                i0 = int((a - self.detail_from) / self.detail_span * n)
                i1 = int(math.ceil((b - self.detail_from) / self.detail_span * n))
                for k in range(max(0, i0), min(n, max(i0 + 1, i1))):
                    v = max(v, math.sqrt(self.detail[k]))
            elif ov:
                n = len(ov)
                i0 = int(a / self.dur * n)
                i1 = int(math.ceil(b / self.dur * n))
                for k in range(max(0, i0), min(n, max(i0 + 1, i1))):
                    v = max(v, ov[k] / 255.0)
            else:
                continue
            anything = True
            bh = max(.5, v * half)
            cr.rectangle(i, mid - bh, 1, 2 * bh)
        cr.fill()
        if not anything:
            self.text(cr, T('Wellenform wird geladen …'), 10, dim, 12, mid - 9, bold=False)
        cr.set_source_rgba(1, 1, 1, .13)
        cr.rectangle(0, mid, w, 1)
        cr.fill()

        cue_in, cue_out, intro, fade = ed.get('cueIn'), ed.get('cueOut'), ed.get('intro'), ed.get('fadeOut')
        if not hc:
            cr.set_source_rgba(0x10 / 255, 0x15 / 255, 0x1c / 255, .7)
            if self.X(cue_in) > 0:
                cr.rectangle(0, top - 4, min(w, max(0, self.X(cue_in))), bottom - top + 8)
            if self.X(cue_out) < w:
                xo = max(0, self.X(cue_out))
                cr.rectangle(xo, top - 4, max(0, w - xo), bottom - top + 8)
            cr.fill()
        if ed.is_set('intro') and intro > cue_in:
            cr.set_source_rgba(*rgb(MARK['intro'][3], .16))
            cr.rectangle(self.X(cue_in), top - 4, max(0, self.X(intro) - self.X(cue_in)), bottom - top + 8)
            cr.fill()
        if ed.is_set('fadeOut') and fade < cue_out:
            c = MARK['fadeOut'][3]
            for y in (top - 4, bottom + 4):
                cr.move_to(self.X(fade), y)
                cr.line_to(self.X(cue_out), y)
                cr.line_to(self.X(cue_out), mid)
                cr.close_path()
                cr.set_source_rgba(*rgb(c, .19))
                cr.fill()
                cr.move_to(self.X(fade), y)
                cr.line_to(self.X(cue_out), mid)
                cr.set_source_rgba(*rgb(c))
                cr.set_line_width(1.5)
                cr.stroke()

        # ── Marker: erst alle Linien, dann Fähnchen (oben) und Zeiten (unten) in freie Reihen ──
        for k, *_ in MARKS:
            if ed.visible(k):
                cr.set_source_rgba(*((0, 0, 0, 1) if hc else rgb(MARK[k][3])))
                cr.rectangle(round(self.X(ed.get(k))) - 1, top - 4, 2, bottom - top + 8)
                cr.fill()
        flag_rows, time_rows = [[], [], []], [[], [], []]

        def place(rows, a, b):
            for r, row in enumerate(rows):
                if not any(a < e + 3 and b > s - 3 for s, e in row):
                    row.append((a, b))
                    return r
            rows[-1].append((a, b))
            return len(rows) - 1
        order = sorted(MARKS, key=lambda m: (m[0] not in ('cueIn', 'cueOut'), ed.get(m[0])))
        for k, _, short, color, *_ in order:
            if not ed.visible(k):
                continue
            x = round(self.X(ed.get(k)))
            if x < -1 or x > w + 1:
                continue
            col = (0, 0, 0, 1) if hc else rgb(color)
            fw = self.text(cr, short, 8, fg, 0, 0, measure=True)[0] + 12
            left = k == 'cueOut' or x + fw > w
            fx = x - fw if left else x
            fy = self.PAD + place(flag_rows, fx, fx + fw) * 20
            cr.set_source_rgba(*col)
            self.rrect(cr, fx, fy, fw, 18, 5)
            cr.fill()
            self.text(cr, short, 8, (1, 1, 1, 1) if hc else rgb((0x10, 0x15, 0x1c)), fx + 6, fy + 1.5)
            label = fms(ed.get(k))
            tw = self.text(cr, label, 8, col, 0, 0, mono=True, measure=True)[0] + 6
            tx = x - tw - 3 if left or x + tw + 4 > w else x + 3
            ty = bottom - 12 - place(time_rows, tx, tx + tw) * 17
            cr.set_source_rgba(*((1, 1, 1, 1) if hc else rgb((0x10, 0x15, 0x1c), .82)))
            self.rrect(cr, tx, ty, tw, 15, 3)
            cr.fill()
            self.text(cr, label, 8, col, tx + 3, ty)

        # ── Zeitleiste ──
        ry = h - self.RULER
        cr.set_source_rgba(*((1, 1, 1, 1) if hc else rgb((0x0a, 0x0e, 0x13))))
        cr.rectangle(0, ry, w, self.RULER)
        cr.fill()
        steps = [.05, .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600]
        step = next((s for s in steps if s / self.span * w >= 80), 600)
        minor = step / 5
        s = math.floor(self.view_from / minor) * minor
        cr.set_line_width(1)
        while s <= self.view_from + self.span + minor:
            x = round(self.X(s)) + .5
            major = abs(s / step - round(s / step)) < 1e-6
            cr.set_source_rgba(*dim)
            cr.move_to(x, ry)
            cr.line_to(x, ry + (8 if major else 4))
            cr.stroke()
            if major:
                lab = fms(s).rstrip('0').rstrip('.') if step < 1 else kit.ftime(s)
                self.text(cr, lab, 7.5, dim, x + 3, ry + 7, mono=True, bold=False)
            s += minor

        # ── Maus, Cursor, Abspielkopf ──
        if self.hover is not None and self.drag is None:
            x = round(self.X(self.hover)) + .5
            cr.set_source_rgba(1, 1, 1, .33)
            cr.move_to(x, top - 4)
            cr.line_to(x, ry)
            cr.stroke()
            lab = fms(self.hover)
            tw = self.text(cr, lab, 7.5, fg, 0, 0, mono=True, measure=True)[0]
            hx = min(w - tw - 8, max(2, x - tw / 2 - 3))
            cr.set_source_rgba(*((1, 1, 1, 1) if hc else rgb((0x2a, 0x33, 0x40))))
            self.rrect(cr, hx, ry + 4, tw + 6, 16, 4)
            cr.fill()
            self.text(cr, lab, 7.5, fg, hx + 3, ry + 5, mono=True)
        cx = round(self.X(self.cursor)) + .5
        if 0 <= cx <= w:
            cr.set_source_rgba(*fg)
            cr.set_line_width(1.5)
            cr.set_dash([3, 3])
            cr.move_to(cx, top - 4)
            cr.line_to(cx, ry)
            cr.stroke()
            cr.set_dash([])
        if self.play is not None:
            px = round(self.X(self.play))
            if 0 <= px <= w:
                cr.set_source_rgba(*fg)
                cr.rectangle(px - 1, top - 4, 2, ry - top + 4)
                cr.fill()
                cr.move_to(px - 6, ry)
                cr.line_to(px + 6, ry)
                cr.line_to(px, ry - 7)
                cr.close_path()
                cr.fill()


def icon_btn(icon, label, name, tooltip, click, keys=None):
    b = kit.btn(label or '', name, tooltip, click, keys)
    img = Gtk.Image.new_from_icon_name(icon, Gtk.IconSize.BUTTON)
    b.set_image(img)
    b.set_always_show_image(True)
    if not label:
        b.set_label('')
    return b


class CueEditor(Dlg):
    """Cue-Editor im Aufbau eines klassischen Sendesoftware-Editors, modern umgesetzt (wie src/Ui/CueEditor.cs)."""
    current = None

    @staticmethod
    def show(app, it):
        if not it or not it.get('t'):
            return
        d = CueEditor(app, it)
        d.show_all()
        d.focus_first.grab_focus()
        d.run()
        d.destroy()
        nxt = d.open_next
        if nxt:
            GLib.idle_add(lambda: (CueEditor.show(app, nxt), False)[-1])

    def __init__(self, app, it):
        src = it['t']
        who = (src.get('artist') + ' – ' if src.get('artist') else '') + (src.get('title') or '')
        super().__init__(app, T('Cue-Editor: ') + who, 1060)
        CueEditor.current = self
        self.it = it
        self.open_next = None
        self.t = dict(src)
        self.dur = self.t.get('dur') or 1
        if not self.t.get('cueOut') or self.t['cueOut'] <= 0 or self.t['cueOut'] > self.dur:
            self.t['cueOut'] = self.dur
        if not self.t.get('startNext') or self.t['startNext'] <= 0:
            self.t['startNext'] = self.t['cueOut']
        self.cursor = self.t.get('cueIn') or 0
        self.active = 'cueIn'
        self.playing = self.paused = False
        self.cursor_moved = False
        self.preview_end_at = self.t['cueOut']
        self.req = 0
        self.sync_pos = False
        self.boxes, self.rows = {}, {}
        self.last_preview = None
        self.detail_timer = None
        self.pos_timer = None

        tabs = Gtk.Notebook()
        cue_page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        cue_page.set_margin_top(10)
        info_page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        info_page.set_margin_top(10)
        tabs.append_page(cue_page, Gtk.Label(label=T('Cue-Editor')))
        tabs.append_page(info_page, Gtk.Label(label=T('Titelangaben')))
        self.body.pack_start(tabs, True, True, 0)

        # ── Wellenform + Bildlauf ──
        self.wave = CueWave(self)
        self.wave.overview = app.peaks(self.t.get('path'))
        self.wave.cursor = self.cursor
        self.wave.set_view(0, self.dur, False)
        cue_page.pack_start(self.wave, False, False, 0)
        self.adj = Gtk.Adjustment(value=0, lower=0, upper=self.dur, step_increment=1, page_increment=10, page_size=self.dur)
        self.scrollbar = Gtk.Scrollbar(orientation=Gtk.Orientation.HORIZONTAL, adjustment=self.adj)
        self.scrollbar.set_can_focus(False)
        acc(self.scrollbar, T('Wellenform blättern'))
        self.adj.connect('value-changed', lambda a: self.wave.set_view(a.get_value(), self.wave.span) if not self.sync_pos else None)
        cue_page.pack_start(self.scrollbar, False, False, 0)

        # ── Transport ──
        bar = Gtk.Box(spacing=6)
        bar.set_margin_top(8)
        bar.pack_start(icon_btn('media-skip-backward-symbolic', None, T('Zum Cue-In'), T('Position auf Cue-In setzen'), self.to_start, 'Pos1'), False, False, 0)
        self.play_b = icon_btn('media-playback-start-symbolic', None, T('Abspielen'), T('Ab der Position vorhören bzw. pausieren – nur am Vorhörgerät'), self.play_pause, 'P')
        cls(self.play_b, 'suggested-action')
        bar.pack_start(self.play_b, False, False, 0)
        bar.pack_start(icon_btn('media-playback-stop-symbolic', None, T('Vorhören stoppen'), T('Strg+Punkt'), self.preview_stop, 'Strg+.'), False, False, 0)
        bar.pack_start(icon_btn('media-skip-forward-symbolic', None, T('Ende vorhören'), T('Die letzten fünf Sekunden vor Cue-Out vorhören (Strg+Umschalt+Leertaste)'), self.preview_end, 'Strg+Umschalt+Leertaste'), False, False, 0)

        def display(label):
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
            cls(box, 'rf-strip')
            box.set_size_request(150, -1)
            box.pack_start(lbl(label, 'rf-dim rf-small'), False, False, 0)
            v = lbl('', 'rf-mono rf-title')
            kit.quiet(v)
            box.pack_start(v, False, False, 0)
            bar.pack_start(box, False, False, 4)
            return v
        self.pos_l = display(T('Position'))
        self.rest_l = display(T('Rest bis Cue-Out'))
        self.len_l = display(T('Spielzeit'))
        self.follow = Gtk.ToggleButton()
        self.follow.set_image(Gtk.Image.new_from_icon_name('view-refresh-symbolic', Gtk.IconSize.BUTTON))
        self.follow.set_active(True)
        self.follow.set_tooltip_text(T('Ansicht folgt dem Vorhören'))
        acc(self.follow, T('Mitlaufen'), T('Ansicht folgt dem Vorhören'))
        bar.pack_end(self.follow, False, False, 0)
        bar.pack_end(icon_btn('zoom-in-symbolic', None, T('Vergrößern'), T('Hineinzoomen (Strg+Plus, Mausrad)'), lambda: self.wave.zoom(.5, self.zoom_center()), 'Strg+Plus'), False, False, 0)
        bar.pack_end(icon_btn('zoom-out-symbolic', None, T('Verkleinern'), T('Herauszoomen (Strg+Minus)'), lambda: self.wave.zoom(2, self.zoom_center()), 'Strg+Minus'), False, False, 0)
        bar.pack_end(icon_btn('zoom-fit-best-symbolic', None, T('Ganzer Titel'), T('Den ganzen Titel zeigen (Strg+0)'), lambda: self.wave.set_view(0, self.dur), 'Strg+0'), False, False, 0)
        cue_page.pack_start(bar, False, False, 0)

        self.pos_scale = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 0, self.dur, .1)
        self.pos_scale.set_draw_value(False)
        self.pos_scale.get_adjustment().set_page_increment(5)
        self.pos_scale.set_margin_top(8)
        acc(self.pos_scale, T('Abspielposition'), T('Pfeiltasten: 0,1 Sekunden, Bild auf/ab: 5 Sekunden. SET in einer Cue-Zeile übernimmt diese Position.'))
        self.pos_scale.connect('value-changed', self.scale_moved)
        cue_page.pack_start(self.pos_scale, False, False, 0)

        # ── Cue-Punkte ──
        head = lbl(T('Cue-Punkte'), 'rf-head')
        head.set_margin_top(10)
        cue_page.pack_start(head, False, False, 0)
        self.sizes = [Gtk.SizeGroup(mode=Gtk.SizeGroupMode.HORIZONTAL) for _ in range(6)]
        for m in MARKS:
            cue_page.pack_start(self.row(m), False, False, 0)
        self.hint(T('Marker in der Wellenform ziehen, klicken setzt die Position, Doppelklick spielt ab, Mausrad zoomt (Umschalt+Rad blättert). Tastatur: P spielt/pausiert, I setzt das Intro-Ende an der Vorhörposition, Strg+Leertaste hört ab dem gewählten Punkt vor, Strg+Punkt stoppt. Die Pfeilknöpfe verschieben um 0,1 s (Umschalt: 1 s, Strg: 0,01 s). Vorhören nur am Vorhörgerät.'), cue_page)

        # ── Titelangaben ──
        self.title_e = self.field(T('_Titel'), entry(src.get('title')), None, info_page)
        self.artist_e = self.field(T('_Interpret'), entry(src.get('artist')), None, info_page)
        self.album_e = self.field('_Album', entry(src.get('album')), T('Für die Albumprüfung bitte das ursprüngliche Album angeben.'), info_page)
        self.type_c = self.field(T('_Art'), combo(list(TYPES.items()), src.get('type') or 'music'), None, info_page)
        self.gain_e = self.field(T('_Lautstärke-Korrektur (dB)'), entry(num(src.get('gain', 0), 1).replace('−', '-')), T('Zwischen −20 und +12 dB.'), info_page)
        lufs = src.get('lufs')
        self.hint((('Lautheit: ' + num(lufs, 1) + ' LUFS' + (F(' – wird um {0}{1} dB angeglichen', '+' if src.get('norm', 0) > 0 else '', num(src.get('norm', 0), 1)) if abs(src.get('norm') or 0) > 0.05 else '') + '. ') if lufs is not None else T('Lautheit wird noch gemessen. '))
                  + F('Länge der Datei: {0}. ', fms(self.dur)) + T('Radiofrog merkt sich die Punkte für diese Datei. Datei: ') + (src.get('path') or ''), info_page)
        re_b = icon_btn('view-refresh-symbolic', T('Neu analysieren'), T('Neu analysieren'), T('Cue-Punkte und Lautheit der Datei neu messen; der Editor wird geschlossen'), self.reanalyze)
        re_b.set_halign(Gtk.Align.START)
        re_b.set_margin_top(8)
        info_page.pack_start(re_b, False, False, 0)

        # ── Fußleiste ──
        items = [x for x in ((app.full or {}).get('playlist') or []) if x.get('t')]
        idx = next((i for i, x in enumerate(items) if x.get('id') == it.get('id')), -1)
        self.prev_it = items[idx - 1] if idx > 0 else None
        self.next_it = items[idx + 1] if 0 <= idx < len(items) - 1 else None
        bp = self.foot(T('Vorheriger Titel'), lambda: self.save_and_open(self.prev_it), left=True)
        acc(bp, T('Speichern und vorherigen Titel bearbeiten'), T('Strg+Bild auf'))
        bp.set_sensitive(self.prev_it is not None)
        bn = self.foot(T('Nächster Titel'), lambda: self.save_and_open(self.next_it), left=True)
        acc(bn, T('Speichern und nächsten Titel bearbeiten'), T('Strg+Bild ab'))
        bn.set_sensitive(self.next_it is not None)
        self.foot(T('Abbrechen'), lambda: self.response(Gtk.ResponseType.CANCEL))
        self.foot('OK', lambda: self.save() and self.response(Gtk.ResponseType.OK), primary=True)
        self.focus_first = self.play_b

        self.connect('key-press-event', self.keys)
        self.connect('destroy', self.closed)
        self.wave.connect('size-allocate', lambda *_: self.view_changed())
        if self.t.get('path') not in app.auto_cues:
            app.send(type='wave', path=self.t.get('path'))
        GLib.idle_add(lambda: (self.redraw(), self.view_changed(), False)[-1])

    # ── Zeilen ──
    def row(self, m):
        k, name, _, color, optional, auto, help_ = m
        box = Gtk.Box(spacing=6)
        for side in ('start', 'end', 'top', 'bottom'):
            getattr(box, 'set_margin_' + side)(6 if side in ('top', 'bottom') else 8)
        sw = Gtk.DrawingArea()
        sw.set_size_request(8, 30)
        kit.quiet(sw)

        def sw_draw(_, cr):
            cr.set_source_rgba(*((0, 0, 0, 1) if kit.CONTRAST else rgb(color)))
            CueWave.rrect(cr, 0, 0, sw.get_allocated_width(), sw.get_allocated_height(), 4)
            cr.fill()
        sw.connect('draw', sw_draw)
        box.pack_start(sw, False, False, 0)
        nl = lbl(name, 'rf-title')
        nl.set_tooltip_text(help_)
        nl.set_size_request(190, -1)
        box.pack_start(nl, False, False, 4)

        def step(left):
            st = Gtk.get_current_event_state()[1] if Gtk.get_current_event_state()[0] else 0
            s = 1 if st & Gdk.ModifierType.SHIFT_MASK else .01 if st & Gdk.ModifierType.CONTROL_MASK else .1
            self.nudge(k, -s if left else s)
        box.pack_start(icon_btn('go-previous-symbolic', None, name + T(': früher'), T('0,1 s früher (Umschalt: 1 s, Strg: 0,01 s)'), lambda: step(True)), False, False, 0)
        e = entry(self.show_v(k))
        cls(e, 'rf-mono')
        e.set_alignment(.5)
        acc(e, name + T(' (Zeit)'), help_ + (T('. Leer = nicht gesetzt. Entf bei markiertem Text entfernt den Punkt.') if optional else '. ') + T(' Format Minuten:Sekunden, z. B. 0:12.5. Pfeil hoch/runter: 0,1 s.'))
        e.connect('focus-in-event', lambda *_: (self.activate_row(k), False)[-1])
        e.connect('focus-out-event', lambda w, *_: (self.apply_box(k, w, False), False)[-1])
        e.connect('activate', lambda w: self.apply_box(k, w))
        e.connect('key-press-event', self.box_keys, k)
        self.boxes[k] = e
        box.pack_start(e, True, True, 0)
        box.pack_start(icon_btn('go-next-symbolic', None, name + T(': später'), T('0,1 s später (Umschalt: 1 s, Strg: 0,01 s)'), lambda: step(False)), False, False, 0)

        def add(w, i):
            if w is None:
                w = Gtk.Box()
                kit.quiet(w)
            self.sizes[i].add_widget(w)
            box.pack_start(w, False, False, 0)
        add(icon_btn('go-jump-symbolic', None, name + T(': hinspringen'), T('Position auf diesen Punkt setzen'), lambda: self.jump(k)), 0)
        add(icon_btn('system-run-symbolic', 'AUTO', name + T(': automatisch erkennen'), T('Wert aus der Pegelanalyse übernehmen'), lambda: self.auto_set(k)) if auto else None, 1)
        add(icon_btn('find-location-symbolic', 'SET', name + T(': auf Abspielposition setzen'), T('Auf die aktuelle Vorhör- bzw. Cursorposition setzen'),
                     lambda: self.put(k, self.here(), name + T(' gesetzt: ') + fms(self.clamp(k, self.here())))), 2)
        add(icon_btn('edit-clear-symbolic', None, name + (T(': entfernen') if optional else T(': zurücksetzen')),
                     T('Punkt entfernen') if optional else (T('Auf den Dateianfang zurücksetzen') if k == 'cueIn' else T('Auf das Dateiende zurücksetzen')), lambda: self.clear(k)), 3)
        add(icon_btn('audio-headphones-symbolic', 'TEST', name + T(': vorhören'), self.test_tip(k), lambda: self.test(k)), 4)
        frame = Gtk.Frame()
        cls(frame, 'rf-cuerow')
        frame.add(box)
        frame.set_margin_bottom(6)
        self.rows[k] = frame
        return frame

    @staticmethod
    def test_tip(k):
        return {'cueIn': T('Ab Cue-In vorhören'), 'intro': T('Fünf Sekunden vor bis zwei Sekunden nach dem Intro-Ende (Strg+Alt+Leertaste)'),
                'fadeOut': T('Ab zwei Sekunden vor dem Ausblenden bis Cue-Out'), 'startNext': T('Fünf Sekunden vor Start Next bis Cue-Out')}.get(k, T('Die letzten fünf Sekunden vor Cue-Out'))

    # ── Werte ──
    def get(self, k):
        v = self.t.get(k)
        return -1 if v is None else v

    def is_set(self, k):
        v = self.get(k)
        if k in ('cueIn', 'cueOut'):
            return True
        if k == 'startNext':
            return 0 < v < self.t['cueOut'] - 1e-3
        return v > 0

    def visible(self, k):
        return k in ('cueIn', 'cueOut') or 0 < self.get(k) < self.dur and self.is_set(k)

    def show_v(self, k):
        return fms(self.get(k)) if self.is_set(k) else ''

    def here(self):
        return self.wave.play if self.wave.play is not None else self.cursor

    def clamp(self, k, s):
        s = max(0.0, min(self.dur, s))
        if k == 'cueIn':
            return min(s, self.t['cueOut'] - .1)
        if k == 'cueOut':
            return max(s, self.t['cueIn'] + .1)
        return max(self.t['cueIn'], min(self.t['cueOut'], s))

    def set_value(self, k, s):
        old = self.t['cueOut']
        self.t[k] = self.clamp(k, s)
        # Start Next hängt am Cue-Out, solange es nicht eigens gesetzt ist
        if k == 'cueOut' and self.t['startNext'] >= old - 1e-3:
            self.t['startNext'] = self.t['cueOut']
        if self.t['startNext'] > self.t['cueOut']:
            self.t['startNext'] = self.t['cueOut']

    def put(self, k, s, say):
        self.set_value(k, s)
        self.activate_row(k)
        self.redraw()
        if say:
            self.app.say(say)

    def nudge(self, k, d):
        base = self.get(k) if self.is_set(k) else self.here()
        self.put(k, base + d, MARK[k][1] + ' ' + fms(self.clamp(k, base + d)))

    def clear(self, k):
        if k == 'cueIn':
            self.t['cueIn'] = 0
        elif k == 'cueOut':
            was = self.t['cueOut']
            self.t['cueOut'] = self.dur
            if self.t['startNext'] >= was - 1e-3:
                self.t['startNext'] = self.dur
        elif k == 'startNext':
            self.t['startNext'] = self.t['cueOut']
        else:
            self.t[k] = -1
        self.redraw()
        self.app.say(MARK[k][1] + (T(' entfernt.') if MARK[k][4] else ' ' + fms(self.get(k))))

    def auto_set(self, k):
        a = self.app.auto_cues.get(self.t.get('path'))
        if not a:
            self.app.send(type='wave', path=self.t.get('path'))
            self.app.say(T('Analyse noch nicht fertig – bitte gleich noch einmal.'))
            return
        s = a[0] if k == 'cueIn' else a[1] if k == 'cueOut' else a[2]
        self.put(k, s, MARK[k][1] + T(' automatisch: ') + fms(self.clamp(k, s)))

    def jump(self, k):
        if not self.is_set(k):
            self.app.say(MARK[k][1] + T(' ist nicht gesetzt.'))
            return
        self.cursor_set(self.get(k))
        self.ensure_visible(self.get(k))
        if self.playing:
            self.preview(self.get(k))

    def activate_row(self, k):
        self.active = k
        for key, f in self.rows.items():
            cls(f, 'active', key == k)

    # ── Cursor, Ansicht ──
    def cursor_set(self, s, scale=True):
        self.cursor = max(0.0, min(self.dur, s))
        self.cursor_moved = True
        self.wave.cursor = self.cursor
        if scale:
            self.sync_pos = True
            self.pos_scale.set_value(self.cursor)
            self.sync_pos = False
        self.update_displays()
        self.wave.queue_draw()

    def play_from(self, s):
        self.cursor_set(s)
        self.preview(s)

    def scale_moved(self, sc):
        if self.sync_pos:
            return
        self.cursor = sc.get_value()
        self.cursor_moved = True
        self.wave.cursor = self.cursor
        self.update_displays()
        self.wave.queue_draw()
        if self.playing:
            if self.pos_timer:
                GLib.source_remove(self.pos_timer)
            self.pos_timer = GLib.timeout_add(250, lambda: (setattr(self, 'pos_timer', None), self.preview(self.cursor), False)[-1])

    def to_start(self):
        self.cursor_set(self.t['cueIn'])
        self.ensure_visible(self.t['cueIn'])
        if self.playing:
            self.preview(self.t['cueIn'])

    def zoom_center(self):
        w = self.wave
        if w.play is not None and w.view_from <= w.play <= w.view_from + w.span:
            return w.play
        if w.view_from <= self.cursor <= w.view_from + w.span:
            return self.cursor
        return w.view_from + w.span / 2

    def ensure_visible(self, s):
        w = self.wave
        if s < w.view_from or s > w.view_from + w.span:
            w.set_view(s - w.span * .2, w.span)

    def view_changed(self):
        w = self.wave
        self.sync_pos = True
        self.adj.configure(w.view_from, 0, self.dur, w.span * .1, w.span * .9, w.span)
        self.sync_pos = False
        self.scrollbar.set_opacity(1 if w.span < self.dur - 1e-3 else 0)
        if self.detail_timer:
            GLib.source_remove(self.detail_timer)
        self.detail_timer = GLib.timeout_add(160, self.request_detail)

    def request_detail(self):
        self.detail_timer = None
        w = self.wave
        width = w.get_allocated_width()
        if w.span > 110 or width <= 0:
            w.detail = None
            w.queue_draw()
            return False
        if w.detail is not None and w.detail_from <= w.view_from and w.detail_from + w.detail_span >= w.view_from + w.span and w.detail_span <= w.span * 2.2:
            return False
        seconds = min(120, w.span * 1.6)
        start = max(0, w.view_from - (seconds - w.span) / 2)
        seconds = min(seconds, max(1, self.dur - start))
        bins = int(min(1600, max(200, width * seconds / w.span)))
        self.req += 1
        self.app.send(type='cue.wave', req=str(self.req), path=self.t.get('path'), **{'from': start}, seconds=seconds, bins=bins)
        return False

    def on_detail(self, m):
        if m.get('req') != str(self.req) or not m.get('peaks'):
            return
        self.wave.detail = m['peaks']
        self.wave.detail_from = m.get('from') or 0
        self.wave.detail_span = m.get('seconds') or 1
        self.wave.queue_draw()

    # ── Vorhören (nur Vorhörgerät) ──
    def preview(self, start, end=None):
        self.preview_end_at = end if end is not None else self.t['cueOut']
        self.paused = False
        self.cursor_moved = False
        self.app.send(type='preview.start', id=self.it['id'], seconds=max(0, start), end=self.preview_end_at)

    def play_pause(self):
        if self.playing:
            self.app.send(type='preview.pause', paused=True)
        elif self.paused and not self.cursor_moved and self.wave.play is not None:
            self.app.send(type='preview.pause', paused=False)
        else:
            self.preview(self.cursor)

    def preview_stop(self):
        self.app.send(type='preview.stop')

    def preview_end(self):
        if self.all_valid():
            self.preview(max(self.t['cueIn'], self.t['cueOut'] - 5), self.t['cueOut'])

    def test(self, k):
        if not self.all_valid():
            return
        self.activate_row(k)
        t = self.t
        if k == 'cueIn':
            self.preview(t['cueIn'])
        elif k == 'intro':
            if not self.is_set('intro'):
                self.app.say(T('Bitte zuerst Ramp / Intro-Ende setzen.'))
                self.boxes['intro'].grab_focus()
                return
            self.preview(max(t['cueIn'], t['intro'] - 5), min(t['cueOut'], t['intro'] + 2))
        elif k == 'fadeOut':
            if not self.is_set('fadeOut'):
                self.app.say(T('Ausblenden ist nicht gesetzt.'))
                return
            self.preview(max(t['cueIn'], t['fadeOut'] - 2), t['cueOut'])
        elif k == 'startNext':
            self.preview(max(t['cueIn'], t['startNext'] - 5), t['cueOut'])
        else:
            self.preview_end()

    def mark_intro(self):
        pos = self.last_preview
        if pos is None:
            self.app.say(T('Bitte zuerst mit P am Vorhörgerät starten.'), True)
            return
        self.put('intro', pos, F('Gesangseinsatz bei {0} gesetzt. Zum Übernehmen OK wählen.', fms(self.clamp('intro', pos))))

    def preview_position(self, st):
        mine = bool(st and st.get('active') and st.get('path') == self.t.get('path'))
        pos = st.get('pos') if mine else None
        self.last_preview = pos
        playing = mine and not st.get('paused') and pos < self.preview_end_at - .06
        self.paused = mine and bool(st.get('paused'))
        if playing != self.playing:
            self.playing = playing
            self.play_b.set_image(Gtk.Image.new_from_icon_name('media-playback-pause-symbolic' if playing else 'media-playback-start-symbolic', Gtk.IconSize.BUTTON))
            acc(self.play_b, T('Pause') if playing else T('Abspielen'))
        if pos == self.wave.play:
            return
        self.wave.play = pos
        if pos is not None and playing:
            self.cursor = pos
            self.wave.cursor = pos
            self.sync_pos = True
            self.pos_scale.set_value(pos)
            self.sync_pos = False
            w = self.wave
            if self.follow.get_active() and (pos < w.view_from or pos > w.view_from + w.span * .92):
                w.set_view(pos - w.span * .1, w.span)
        self.update_displays()
        self.wave.queue_draw()

    # ── Anzeige ──
    def update_displays(self):
        at = self.here()
        co = self.t['cueOut']
        kit.text(self.pos_l, fms(at))
        kit.text(self.rest_l, ('−' + fms(co - at)) if at <= co else ('+' + fms(at - co)))
        kit.text(self.len_l, fms(max(0, co - self.t['cueIn'])))

    def redraw(self):
        if self.wave.overview is None:
            self.wave.overview = self.app.peaks(self.t.get('path'))
        for k, e in self.boxes.items():
            if not e.has_focus() and e.get_text() != self.show_v(k):
                e.set_text(self.show_v(k))
        self.update_displays()
        self.wave.queue_draw()

    def all_valid(self):
        return all(self.apply_box(k, e) for k, e in self.boxes.items())

    def apply_box(self, k, e, return_focus=True):
        raw = e.get_text()
        v = parse_time(raw)
        bad = (raw.strip() and v is None) or (v is not None and (math.isnan(v) or v < 0 or v > self.dur + 0.05))
        if bad:
            newly = not e.get_style_context().has_class('rf-invalid')
            cls(e, 'rf-invalid')
            acc(e, None, T('ungültig'))
            if newly:
                self.app.say(T('Ungültige Zeit bei ') + MARK[k][1] + T('. Bitte eine Zeit innerhalb der Titellänge eingeben oder Escape zum Abbrechen drücken.'), True)
            if return_focus and not e.has_focus():
                e.grab_focus()
            return False
        cls(e, 'rf-invalid', False)
        if v is None:
            if MARK[k][4] and self.is_set(k):
                self.clear(k)
            elif not MARK[k][4]:
                e.set_text(self.show_v(k))
            return True
        if self.show_v(k) != fms(v):
            self.set_value(k, v)
        self.redraw()
        return True

    def box_keys(self, e, ev, k):
        if ev.keyval in (Gdk.KEY_Up, Gdk.KEY_Down) and not ev.state & Gdk.ModifierType.MOD1_MASK:
            if not self.apply_box(k, e):
                return True
            s = 1 if ev.state & Gdk.ModifierType.SHIFT_MASK else .01 if ev.state & Gdk.ModifierType.CONTROL_MASK else .1
            self.nudge(k, s if ev.keyval == Gdk.KEY_Up else -s)
            e.set_text(self.show_v(k))
            e.select_region(0, -1)
            return True
        b = e.get_selection_bounds()
        if ev.keyval == Gdk.KEY_Delete and MARK[k][4] and e.get_text() and b and b[1] - b[0] == len(e.get_text()):
            self.clear(k)
            e.set_text('')
            return True
        return False

    def keys(self, _, e):
        ctrl = bool(e.state & Gdk.ModifierType.CONTROL_MASK)
        shift = bool(e.state & Gdk.ModifierType.SHIFT_MASK)
        alt = bool(e.state & Gdk.ModifierType.MOD1_MASK)
        in_text = isinstance(self.get_focus(), Gtk.Entry)
        k = e.keyval
        if not (ctrl or shift or alt) and not in_text and k in (Gdk.KEY_p, Gdk.KEY_i):
            self.play_pause() if k == Gdk.KEY_p else self.mark_intro()
            return True
        if ctrl and shift and k in (Gdk.KEY_I, Gdk.KEY_i):
            self.mark_intro()
            return True
        if not ctrl:
            return False
        if k == Gdk.KEY_space:
            if alt:
                self.test('intro')
            elif shift:
                self.preview_end()
            elif self.all_valid():
                if self.is_set(self.active):
                    self.preview(self.get(self.active))
                else:
                    self.app.say(MARK[self.active][1] + T(' ist nicht gesetzt.'))
            return True
        if k == Gdk.KEY_period:
            self.preview_stop()
            return True
        if k in (Gdk.KEY_plus, Gdk.KEY_KP_Add, Gdk.KEY_equal):
            self.wave.zoom(.5, self.zoom_center())
            return True
        if k in (Gdk.KEY_minus, Gdk.KEY_KP_Subtract):
            self.wave.zoom(2, self.zoom_center())
            return True
        if k in (Gdk.KEY_0, Gdk.KEY_KP_0) and not in_text:
            self.wave.set_view(0, self.dur)
            return True
        if k == Gdk.KEY_Page_Up:
            self.save_and_open(self.prev_it)
            return True
        if k == Gdk.KEY_Page_Down:
            self.save_and_open(self.next_it)
            return True
        return False

    # ── Speichern ──
    def reanalyze(self):
        self.app.send(type='playlist.reanalyze', id=self.it['id'])
        self.app.toast(T('Wird neu analysiert …'))
        self.response(Gtk.ResponseType.CANCEL)

    def save(self):
        if not self.all_valid():
            return False
        g = parse_num(self.gain_e.get_text()) or 0
        t = self.t
        self.app.send(type='playlist.edit', id=self.it['id'], t={'title': self.title_e.get_text(), 'artist': self.artist_e.get_text(), 'album': self.album_e.get_text(),
                      'type': self.type_c.get_active_id() or 'music', 'gain': max(-20, min(12, g)), 'cueIn': t['cueIn'],
                      'intro': t['intro'] if self.is_set('intro') else -1, 'fadeOut': t['fadeOut'] if self.is_set('fadeOut') else -1,
                      'startNext': t['startNext'], 'cueOut': t['cueOut']})
        return True

    def save_and_open(self, other):
        if other is None or not self.save():
            return
        self.open_next = other
        self.response(Gtk.ResponseType.OK)

    def closed(self, *_):
        for tid in (self.detail_timer, self.pos_timer):
            if tid:
                GLib.source_remove(tid)
        self.detail_timer = self.pos_timer = None
        self.app.send(type='preview.stop')
        if CueEditor.current is self:
            CueEditor.current = None
