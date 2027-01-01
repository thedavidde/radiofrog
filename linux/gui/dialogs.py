"""Dialoge: Freischaltung, Eingabe, Cart-Taste wählen/bearbeiten, Cue-Editor, Sendung füllen, Tastenhilfe, Einführung,
Feedback, laut.fm-Prüfdetails. Jedes Feld hat eine Beschriftung (Orca liest Beschriftung und Hinweis)."""
import datetime, math
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, ftime, flong, fsay, parse_time, parse_num, num, TYPES


class Dlg(Gtk.Dialog):
    def __init__(self, parent, title, width=480):
        super().__init__(title=title, transient_for=parent, modal=True, destroy_with_parent=True)
        cls(self, 'rf')
        self.set_default_size(width, -1)
        self.body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        self.body.set_margin_start(20)
        self.body.set_margin_end(20)
        self.body.set_margin_top(12)
        self.body.set_margin_bottom(8)
        # Rollbereich: hohe Dialoge (Cue-Editor) passen so auch auf kleine Bildschirme
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        sc.set_propagate_natural_height(True)
        screen = parent.get_screen() if parent else Gdk.Screen.get_default()
        sc.set_max_content_height(max(300, screen.get_height() - 220))
        sc.add(self.body)
        self.scroll = sc
        self.get_content_area().pack_start(sc, True, True, 0)
        self.app = parent

    def show_all(self):
        # natürliche Höhe des Inhalts, höchstens Bildschirmhöhe minus Rand – darüber wird gerollt
        self.body.show_all()
        _, nat = self.body.get_preferred_height_for_width(max(300, self.get_default_size()[0] - 40))
        self.scroll.set_min_content_height(min(nat, self.scroll.get_max_content_height()))
        super().show_all()

    def hint(self, s, into=None):
        l = lbl(s, 'rf-dim', wrap=True)
        l.set_max_width_chars(80)
        l.set_selectable(True)
        (into or self.body).pack_start(l, False, False, 2)
        return l

    def heading(self, s, into=None):
        l = lbl(s, 'rf-head')
        l.set_margin_top(10)
        (into or self.body).pack_start(l, False, False, 0)
        return l

    def field(self, label, widget, hint=None, into=None):
        l = Gtk.Label(label=label, use_underline=True, xalign=0)
        l.set_margin_top(6)
        l.set_mnemonic_widget(widget)
        into = into or self.body
        into.pack_start(l, False, False, 0)
        into.pack_start(widget, False, False, 0)
        acc(widget, label.replace('_', ''), hint)
        if isinstance(widget, Gtk.Entry):
            widget.set_activates_default(True)
        if hint:
            h = lbl(hint, 'rf-dim rf-small', wrap=True)
            h.set_max_width_chars(80)
            kit.quiet(h)
            into.pack_start(h, False, False, 0)
        return widget

    def check(self, label, value, hint=None, into=None):
        c = Gtk.CheckButton.new_with_mnemonic(label)
        c.set_active(bool(value))
        if hint:
            acc(c, None, hint)
        (into or self.body).pack_start(c, False, False, 4)
        if hint:
            h = lbl(hint, 'rf-dim rf-small', wrap=True)
            h.set_margin_start(28)
            kit.quiet(h)
            (into or self.body).pack_start(h, False, False, 0)
        return c

    def foot(self, label, action, left=False, primary=False, cancel=False):
        b = Gtk.Button.new_with_mnemonic(label)
        self.get_action_area().pack_start(b, False, False, 0)
        if left:
            self.get_action_area().set_child_secondary(b, True)
        if primary:
            b.set_can_default(True)
            self.set_default(b)
            cls(b, 'suggested-action')
        if cancel:
            self.connect('response', lambda d, r: (action() if action else None) if r == Gtk.ResponseType.DELETE_EVENT else None)
        if action:
            b.connect('clicked', lambda *_: action())
        return b

    def run_modal(self, focus=None):
        self.show_all()
        if focus is not None:
            focus.grab_focus()
        self.app.say_pending = None
        self.run()
        self.destroy()


def entry(value='', width=None):
    e = Gtk.Entry()
    e.set_text(str(value if value is not None else ''))
    if width:
        e.set_width_chars(width)
    return e


def combo(options, value):
    c = Gtk.ComboBoxText()
    for ident, label in options:
        c.append(ident, label)
    if not c.set_active_id(value or ''):
        c.set_active(0)
    return c


def ask_text(parent, title, label, value):
    d = Dlg(parent, title, 420)
    e = d.field(label, entry(value))
    res = [None]
    d.foot(T('Abbrechen'), d.destroy)
    d.foot(T('Übernehmen'), lambda: (res.__setitem__(0, e.get_text()), d.response(Gtk.ResponseType.OK)), primary=True)
    d.show_all()
    e.grab_focus()
    r = d.run()
    d.destroy()
    return res[0] if r == Gtk.ResponseType.OK else None


class AskCart:
    """Tastatur-Ersatz für Ziehen auf die Cartwall: Seite und Tastennummer wählen."""

    @staticmethod
    def show(app, def_page, cb):
        if not app.full:
            return
        pages = app.full['cartPages']
        cur = def_page if def_page is not None else app.cart_page()
        d = Dlg(app, T('Auf Cart-Taste legen'), 440)
        page = d.field(T('_Seite'), combo([(str(i), app.page_name(i)) for i in range(len(pages))], str(min(cur, len(pages) - 1))))
        slots = pages[cur]['slots'] if cur < len(pages) else []
        free = next((i for i, s in enumerate(slots) if s is None), -1)
        n = d.field(T('_Taste (1 bis 64)'), entry(free + 1 if free >= 0 else 1))
        info = d.hint('')
        acc(info, None, None, Atk.Role.STATUSBAR)

        def number():
            try:
                return int(n.get_text().strip()) - 1
            except ValueError:
                return -1

        def upd(*_):
            i, pg = number(), int(page.get_active_id() or 0)
            s = pages[pg]['slots'][i] if 0 <= i < 64 and i < len(pages[pg]['slots']) else None
            text(info, (F('Taste {0} ist belegt mit „{1}“ und wird ersetzt.', i + 1, s['title']) if s else F('Taste {0} ist frei.', i + 1)) if 0 <= i < 64 else T('Bitte eine Zahl von 1 bis 64.'))
        n.connect('changed', upd)
        page.connect('changed', upd)
        upd()

        def ok():
            i = number()
            if not 0 <= i <= 63:
                n.grab_focus()
                app.say(T('Bitte eine Zahl von 1 bis 64.'), True)
                return
            d.response(Gtk.ResponseType.OK)
            cb(int(page.get_active_id() or 0), i)
        d.foot(T('Abbrechen'), lambda: d.response(Gtk.ResponseType.CANCEL))
        d.foot(T('Übernehmen'), ok, primary=True)
        d.show_all()
        n.grab_focus()
        n.select_region(0, -1)
        d.run()
        d.destroy()


class CartEditor:
    COLORS = [('', T('ohne')), ('#e81123', T('Rot')), ('#ff8c00', 'Orange'), ('#ffb900', T('Gelb')), ('#107c10', T('Grün')), ('#00b7c3', T('Türkis')),
              ('#0078d4', T('Blau')), ('#5c2d91', T('Lila')), ('#e3008c', 'Pink'), ('#7a7574', T('Grau'))]

    @staticmethod
    def show(app, page, index, s):
        if not s:
            return
        d = Dlg(app, 'Cart ' + str(index + 1) + ' bearbeiten', 480)
        title = d.field(T('_Beschriftung'), entry(s.get('title')))
        color = d.field(T('_Farbe'), combo(CartEditor.COLORS, (s.get('color') or '').lower()))
        loop = d.check(T('In _Schleife (Bett/Hintergrund)'), s.get('loop'))
        retrig = d.field(T('_Erneut drücken'), combo([('stop', T('stoppt das Cart')), ('restart', T('startet von vorn'))], 'restart' if s.get('retrigger') == 'restart' else 'stop'))
        fade = d.field(T('_Ausblenden beim Stopp (Sekunden)'), entry(num(s.get('stopFade', 0.3), 1)))
        gain = d.field(T('_Lautstärke-Korrektur (dB)'), entry(num(s.get('gain', 0), 1).replace('−', '-')), T('Zwischen −30 und +12 dB.'))
        path = d.field(T('Datei'), entry(s.get('path')))
        path.set_editable(False)

        def n(e, default):
            v = parse_num(e.get_text())
            return default if v is None or math.isnan(v) else v

        def save():
            app.send(type='cart.edit', page=page, index=index, slot={'title': title.get_text(), 'color': color.get_active_id() or '', 'loop': loop.get_active(),
                     'retrigger': retrig.get_active_id(), 'stopFade': max(0, min(10, n(fade, 0.3))), 'gain': max(-30, min(12, n(gain, 0)))})
            d.response(Gtk.ResponseType.OK)

        def other():
            d.response(Gtk.ResponseType.CANCEL)
            GLib.idle_add(lambda: (app.pick_cart(page, index), False)[-1])
        d.foot(T('Andere Datei …'), other, left=True)
        d.foot(T('Abbrechen'), lambda: d.response(Gtk.ResponseType.CANCEL))
        d.foot(T('Speichern'), save, primary=True)
        d.show_all()
        title.grab_focus()
        d.run()
        d.destroy()


class FillDialog(Dlg):
    """„Sendung füllen“: Länge der Sendung (oder Ende um …), Moderationen werden abgezogen, der Rest wird mit
    zufälliger Musik gefüllt (nur Titel mit Interpret und Titel in den Metadaten). Optional Mischung per Schieberegler."""

    @staticmethod
    def show(app, folder=None):
        d = FillDialog(app, folder)
        d.show_all()
        d.mix_scroll.hide()
        d.reset_btn.hide()
        d.len_e.grab_focus()
        d.run()
        d.destroy()

    def cell(self, box, widget, label=None, name=None, hint=None):
        if label is not None:
            l = Gtk.Label(label=label, use_underline=True, xalign=0)
            l.set_margin_top(6)
            l.set_mnemonic_widget(widget)
            box.pack_start(l, False, False, 0)
        box.pack_start(widget, False, False, 0)
        acc(widget, name or (label or '').replace('_', ''), hint)
        return widget

    def __init__(self, app, folder=None):
        super().__init__(app, T('Sendung füllen aus Ordner') if folder else T('Sendung füllen'), 600)
        self.folder = folder or None
        st = (app.set or {}).get('settings') or {}
        self.open_ = 0
        self.eligible = -1
        self.untagged = 0
        self.info = None
        self.pct, self.pct_text, self.pct_label, self.pct_count, self.keep = {}, {}, {}, {}, {}
        self.deb_id = None
        self.hint(F('Nur Titel aus dem Ordner „{0}“ und seinen Unterordnern. Moderationen und schon Geplantes werden abgezogen.', self.folder) if self.folder
                  else T('Füllt die Playlist mit zufälliger Musik aus der Bibliothek, genau passend zur Sendezeit. Moderationen und schon Geplantes werden abgezogen. Keine Doppelten, gleiche Interpreten nicht hintereinander.'))
        self.sum = lbl('', 'rf-head', wrap=True)
        self.sum.set_max_width_chars(80)
        acc(self.sum, None, None, Atk.Role.STATUSBAR)
        self.body.pack_start(self.sum, False, False, 6)

        # ── Sendung: zwei Spalten ──
        self.heading(T('Sendung'))
        grid = Gtk.Grid(column_spacing=16)
        grid.set_column_homogeneous(True)
        c1 = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        c2 = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        fl = st.get('FillLength', 3600)
        self.by_len = Gtk.RadioButton.new_with_mnemonic(None, T('_Länge (Stunden:Minuten)'))
        c1.pack_start(self.by_len, False, False, 0)
        self.len_e = self.cell(c1, entry(f'{int(fl // 3600)}:{int(fl % 3600 // 60):02}'), None, T('Länge der Sendung, Stunden und Minuten'), T('Zum Beispiel 1:00 oder 2:30.'))
        self.by_end = Gtk.RadioButton.new_with_mnemonic_from_widget(self.by_len, T('_Ende (Uhrzeit)'))
        c2.pack_start(self.by_end, False, False, 0)
        self.end_e = self.cell(c2, entry((datetime.datetime.now() + datetime.timedelta(seconds=fl)).strftime('%H:%M')), None, T('Sendung endet um, Uhrzeit'), T('Zum Beispiel 21:00. Gerechnet ab jetzt.'))
        self.mods_e = self.cell(c1, entry(st.get('FillMods', 4)), T('_Anzahl Moderationen'), T('Anzahl Moderationen'))
        self.modlen_e = self.cell(c2, entry(ftime(st.get('FillModSeconds', 90))), T('_Dauer je Moderation (Min:Sek)'), T('Dauer je Moderation, Minuten und Sekunden'), T('Durchschnitt, zum Beispiel 1:30.'))
        grid.attach(c1, 0, 0, 1, 1)
        grid.attach(c2, 1, 0, 1, 1)
        self.body.pack_start(grid, False, False, 0)
        self.stops = self.check(T('_Automation hält für jede Moderation an (Stopp nach dem Song)'), st.get('FillStops', True), T('Die Moderationen werden gleichmäßig zwischen die Songs gelegt.'))

        # ── Auswahl einschränken ──
        self.heading(T('Auswahl einschränken'))
        self.only_year = self.check(T('Nur Titel aus diesem Jahr'), False, T('Nimmt nur Titel, deren Jahr (aus den Tags oder dem Online-Abgleich) das aktuelle Jahr ist. Titel ohne Jahr fehlen dann; „Jahr und Genre online ergänzen“ holt das nach.'))
        self.no_xmas = self.check(T('Weihnachtslieder auslassen'), False, T('Lässt Weihnachtslieder weg, erkannt an Titel, Album und Genre (Christmas, Xmas, Weihnacht, Santa, Jingle, Stille Nacht …). Sinnvoll bei „Nur angesagte Hits“, wenn im Dezember die Charts voller Weihnachtslieder sind.'))
        self.no_xmas.connect('toggled', lambda *_: self.load_info())
        self.only_year.connect('toggled', lambda *_: self.load_info())

        # ── Mischung ──
        self.heading(T('Mischung'))
        seg = Gtk.Box(spacing=18)
        self.mix_none = Gtk.RadioButton.new_with_mnemonic(None, T('_Keine'))
        self.mix_dec = Gtk.RadioButton.new_with_mnemonic_from_widget(self.mix_none, T('_Jahrzehnt'))
        self.mix_gen = Gtk.RadioButton.new_with_mnemonic_from_widget(self.mix_none, T('_Genre'))
        acc(self.mix_none, None, T('Keine Mischung: alles zufällig aus der ganzen Bibliothek.'))
        acc(self.mix_dec, None, T('Radiofrog sortiert die Bibliothek aus den Tags nach Jahrzehnt. Mit den Reglern legst du fest, wie viel von der Sendung aus jeder Gruppe kommt.'))
        acc(self.mix_gen, None, T('Radiofrog sortiert die Bibliothek aus den Tags nach Genre. Mit den Reglern legst du fest, wie viel von der Sendung aus jeder Gruppe kommt.'))
        for w in (self.mix_none, self.mix_dec, self.mix_gen):
            seg.pack_start(w, False, False, 0)
            w.connect('toggled', lambda b: b.get_active() and self.build_mix())
        self.body.pack_start(seg, False, False, 4)
        self.mix_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.mix_scroll = Gtk.ScrolledWindow()
        self.mix_scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self.mix_scroll.set_min_content_height(60)
        self.mix_scroll.set_max_content_height(320)
        self.mix_scroll.set_propagate_natural_height(True)
        self.mix_scroll.add(self.mix_box)
        self.body.pack_start(self.mix_scroll, False, False, 2)
        self.mix_sum = lbl('', None, wrap=True)
        acc(self.mix_sum, None, None, Atk.Role.STATUSBAR)
        self.body.pack_start(self.mix_sum, False, False, 4)
        self.reset_btn = btn(T('Alle Regler auf 0'), None, None, self.reset_mix)
        self.reset_btn.set_halign(Gtk.Align.START)
        self.body.pack_start(self.reset_btn, False, False, 2)

        self.connect('destroy', lambda *_: (self.deb_id and GLib.source_remove(self.deb_id)))

        for e in (self.len_e, self.end_e, self.mods_e, self.modlen_e):
            e.connect('changed', lambda *_: self.update())
        self.len_e.connect('focus-in-event', lambda *_: (self.by_len.set_active(True), False)[-1])
        self.end_e.connect('focus-in-event', lambda *_: (self.by_end.set_active(True), False)[-1])
        self.by_len.connect('toggled', lambda *_: self.update())
        self.foot(T('Abbrechen'), lambda: self.response(Gtk.ResponseType.CANCEL))
        self.foot(T('Füllen'), self.fill, primary=True)

        self.load_info()
        self.update()

    def info_req(self):
        return {'type': 'playlist.fillInfo', 'folder': self.folder, 'thisYear': self.only_year.get_active(), 'noXmas': self.no_xmas.get_active()}

    def load_info(self):
        def info(m):
            self.open_ = m.get('open') or 0
            self.eligible = m.get('eligible') or 0
            self.untagged = m.get('untagged') or 0
            self.info = m
            self.build_mix()
            self.no_xmas.set_label(F('Weihnachtslieder auslassen – {0} Titel in der Bibliothek erkannt', m.get('xmasCount') or 0))
            self.only_year.set_label(F('Nur Titel aus diesem Jahr ({0}) – {1} Titel in der Bibliothek', m.get('year') or datetime.date.today().year, m.get('yearCount') or 0))
            self.update()
        self.app.request(self.info_req(), info)

    # ── Mischung ──
    def mix_kind(self):
        return 'decade' if self.mix_dec.get_active() else 'genre' if self.mix_gen.get_active() else None

    def build_mix(self):
        for k, sc in self.pct.items():
            self.keep[k] = sc.get_value()
        for c in self.mix_box.get_children():
            self.mix_box.remove(c)
        self.pct, self.pct_text, self.pct_label, self.pct_count = {}, {}, {}, {}
        kind = self.mix_kind()
        self.reset_btn.set_visible(bool(kind))
        self.mix_scroll.set_visible(bool(kind))
        if not kind:
            text(self.mix_sum, '')
            return
        if not self.info:
            text(self.mix_sum, T('Gruppen werden geladen …'))
            return
        cats = list(self.info.get('genres' if kind == 'genre' else 'decades') or [])
        if not cats:
            text(self.mix_sum, T('Keine passenden Titel gefunden.'))
            return
        if kind == 'genre':
            cats.sort(key=lambda c: ({'?': 2, '*': 1}.get(c['key'], 0), -c['count']))
        for c in cats:
            key, label, count = c['key'], c['label'], c['count']
            row = Gtk.Box(spacing=8)
            row.set_margin_top(5)
            row.set_margin_bottom(5)
            name = lbl(f'{label}  ', None, ellipsize=True)
            name.set_width_chars(20)
            name.set_max_width_chars(20)
            name.set_tooltip_text(f'{label} ({count} {T("Titel")})')
            cnt = lbl(str(count), 'rf-dim rf-small')
            cnt.set_width_chars(5)
            sc = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 0, 100, 5)
            sc.set_increments(5, 20)
            sc.set_draw_value(False)
            sc.set_round_digits(0)
            sc.set_hexpand(True)
            sc.set_value(self.keep.get(key, 0))
            acc(sc, f'{label}, {count} {T("Titel")}', T('Pfeil links und rechts ändern in Fünferschritten, Bild auf und ab in Zwanzigerschritten, Pos1 setzt auf 0. Die Regler sind Verhältnisse, Radiofrog rechnet sie auf 100 Prozent um.'))
            val = lbl('–', None, xalign=1.0)
            val.set_width_chars(14)
            sc.connect('value-changed', lambda *_: self.mix_changed())
            row.pack_start(name, False, False, 0)
            row.pack_start(cnt, False, False, 0)
            row.pack_start(sc, True, True, 0)
            row.pack_start(val, False, False, 0)
            self.mix_box.pack_start(row, False, False, 1)
            self.pct[key], self.pct_text[key], self.pct_label[key], self.pct_count[key] = sc, val, label, count
        self.mix_box.show_all()
        self.mix_labels()
        self.mix_summary()

    def mix_total(self):
        return sum(sc.get_value() for sc in self.pct.values())

    def music_seconds(self):
        ln, mo, ml = self.length(), self.mods(), self.modlen()
        if ln is None or mo is None or ml is None:
            return 0
        return max(0, ln - mo * ml - self.open_)

    def mix_labels(self):
        tot = self.mix_total()
        music = self.music_seconds()
        for k, sc in self.pct.items():
            v = sc.get_value()
            if v <= 0:
                text(self.pct_text[k], '–')
                acc(sc, None, F('aus, {0} Titel', self.pct_count[k]))
            else:
                share = round(100 * v / tot) if tot > 100 else round(v)
                mins = round(music * share / 100 / 60)
                text(self.pct_text[k], f'{share} % · {mins} {T("Min.")}')
                acc(sc, None, F('{0} Prozent der Sendung, etwa {1} Minuten', share, mins))

    def mix_changed(self):
        self.mix_labels()
        if self.deb_id:
            GLib.source_remove(self.deb_id)
        self.deb_id = GLib.timeout_add(500, self.mix_summary)

    def mix_summary(self):
        self.deb_id = None
        if not self.mix_kind() or not self.pct:
            return False
        tot = self.mix_total()
        if tot <= 0:
            text(self.mix_sum, T('Noch kein Regler gesetzt. Bitte mindestens eine Gruppe aufdrehen.'))
            return False
        f = 100 / tot if tot > 100 else 1
        parts = [f'{self.pct_label[k]} {round(sc.get_value() * f)} %' for k, sc in sorted(self.pct.items(), key=lambda kv: -kv[1].get_value()) if sc.get_value() > 0]
        txt = T('Verteilung: ') + ', '.join(parts) + '.'
        if tot > 100.5:
            txt += F(' Die Summe liegt bei {0} %, Radiofrog kürzt alle anteilig auf 100 %.', round(tot))
        elif tot < 99.5:
            txt += F(' Die restlichen {0} % kommen zufällig aus allem.', round(100 - tot))
        text(self.mix_sum, txt)
        return False

    def reset_mix(self):
        for sc in self.pct.values():
            sc.set_value(0)
        self.app.say(T('Alle Regler auf 0'))

    # ── Sendung ──
    def length(self):
        if self.by_end.get_active():
            try:
                h, m = (int(x) for x in self.end_e.get_text().strip().replace('.', ':').split(':')[:2])
            except ValueError:
                return None
            now = datetime.datetime.now()
            e = now.replace(hour=h % 24, minute=m % 60, second=0, microsecond=0)
            if e <= now:
                e += datetime.timedelta(days=1)
            return (e - now).total_seconds()
        p = self.len_e.get_text().strip().replace(',', ':').replace('.', ':').split(':')
        try:
            if len(p) == 1:
                return int(p[0]) * 60.0
            if len(p) == 2:
                return int(p[0]) * 3600.0 + int(p[1]) * 60
        except ValueError:
            pass
        return None

    def mods(self):
        try:
            n = int(self.mods_e.get_text().strip())
            return n if 0 <= n <= 60 else None
        except ValueError:
            return None

    def modlen(self):
        v = parse_time(self.modlen_e.get_text())
        return v if v is not None and not math.isnan(v) else None

    def update(self):
        ln, mo, ml = self.length(), self.mods(), self.modlen()
        if ln is None or mo is None or ml is None:
            text(self.sum, T('Bitte Länge, Anzahl und Dauer der Moderationen prüfen.'))
            return
        music = ln - mo * ml - self.open_
        s = f'Sendung {ftime(ln)} − Moderationen {ftime(mo * ml)}' + (f' − schon geplant {ftime(self.open_)}' if self.open_ > 0 else '') + F(' = {0} Musik.', ftime(max(0, music)))
        if music < 60:
            s += T(' Das reicht für keinen Song.')
        if self.eligible >= 0:
            s += F(' {0} passende Songs in der Bibliothek', self.eligible) + (F(' ({0} Musiktitel ohne Interpret/Titel in den Metadaten werden übergangen).', self.untagged) if self.untagged > 0 else '.')
        text(self.sum, s)
        if self.pct:
            self.mix_labels()

    def fill(self):
        ln, mo, ml = self.length(), self.mods(), self.modlen()
        if ln is None:
            self.app.say(T('Ungültige Länge'), True)
            (self.end_e if self.by_end.get_active() else self.len_e).grab_focus()
            return
        if mo is None:
            self.app.say(T('Ungültige Anzahl Moderationen'), True)
            self.mods_e.grab_focus()
            return
        if ml is None:
            self.app.say(T('Ungültige Dauer der Moderation'), True)
            self.modlen_e.grab_focus()
            return
        st = (self.app.set or {}).get('settings') or {}
        mix = None
        if self.mix_kind():
            mix = {k: sc.get_value() for k, sc in self.pct.items() if sc.get_value() > 0}
            if not mix:
                self.app.say(T('Bitte mindestens einen Regler aufdrehen oder „Keine“ wählen'), True)
                (next(iter(self.pct.values()), None) or self.mix_none).grab_focus()
                return
        self.app.send(type='ui.prefs', fillLength=ln if self.by_len.get_active() else st.get('FillLength', 3600), fillMods=mo, fillModSeconds=ml, fillStops=self.stops.get_active())
        self.app.send(type='playlist.fillShow', seconds=ln, mods=mo, modSeconds=ml, stops=self.stops.get_active(), folder=self.folder, mixMode=self.mix_kind(), mix=mix, thisYear=self.only_year.get_active(), noXmas=self.no_xmas.get_active())
        self.app.say(T('Playlist wird gefüllt …'))
        self.response(Gtk.ResponseType.OK)


def text_view(content, height=420):
    tv = Gtk.TextView()
    tv.set_editable(False)
    tv.set_cursor_visible(True)
    tv.set_wrap_mode(Gtk.WrapMode.WORD_CHAR)
    tv.get_buffer().set_text(content)
    tv.set_left_margin(8)
    tv.set_right_margin(8)
    sc = kit.scrolled(tv, Gtk.PolicyType.NEVER)
    sc.set_size_request(-1, height)
    return tv, sc


class KeyHelp:
    """Tastaturbedienung – als Text, damit Screenreader Zeile für Zeile lesen können."""

    @staticmethod
    def show(app):
        from keys import describe, STATUS_HELP
        d = Dlg(app, T('Tastaturbedienung'), 680)

        def name(k):
            return T('Leertaste') if k == 'Space' else 'Esc' if k == 'Escape' else k.replace('Ctrl+', 'Strg+').replace('Shift+', 'Umschalt+').replace('Win+', 'Super+')
        lines = [T('SENDUNG')] + [f'{name(k)}: {describe(v)}' for k, v in app.keys_map().items()] + ['', T('VORLESEN UND SPRINGEN')] + [f'{a}: {b}' for a, b in STATUS_HELP] + ['', T('IN LISTEN')] + [
            T('Pfeil hoch/runter, Pos1, Ende: Eintrag wählen'), T('Umschalt+Pfeil: Auswahl erweitern'), T('Strg+Pfeil hoch/runter: Playlist-Eintrag verschieben'),
            T('Eingabe: Playlist – als Nächstes laden. Bibliothek – anhängen'), T('Umschalt+Eingabe: Bibliothek – als Nächstes einfügen'),
            T('F2: einen Playlist-Eintrag bearbeiten; bei Mehrfachauswahl Vorproduktion öffnen'),
            T('Strg+Umschalt+F9: Moderation direkt aufnehmen/beenden und in die Playlist einfügen – unabhängig vom Sendungs-Studio.'),
            T('Strg+Umschalt+F2: Sendungs-Studio (markierte Titel werden übernommen). Im Studio: Alt+Pfeil hoch/runter verschiebt, Entf entfernt, Leertaste hört den Übergang, Strg+Punkt stoppt, Strg+R nimmt eine Moderation auf, Strg+Z/Y rückgängig/wiederholen.'),
            T('Cue-Editor: Zeitfeld wählen, Zeit eintippen; Strg+Leertaste hört ab diesem Punkt vor, Strg+Umschalt+Leertaste das Ende, Strg+Punkt stoppt.'),
            T('Entf: Playlist-Einträge entfernen'), T('Kontextmenü-Taste oder Umschalt+F10: alle Aktionen für den Eintrag'),
            T('Cartwall: Pfeiltasten wählen, Eingabe oder Leertaste startet/stoppt, Plus/Minus Lautstärke, F2 bearbeiten'),
            T('Fader: Pfeil hoch/runter (mit Umschalt größer), Pos1 = Normalwert, Ende = stumm. Orca liest den Wert in dB.'),
            T('Leertaste auf einem Knopf löst den Knopf aus, sonst gilt sie als „Weiter“.'),
            T('Umschalt+F5: Auto-Weiter – nach dem laufenden Titel startet einmal der nächste, ohne Automation'),
            T('Strg+Umschalt+W: Musikwünsche aus Telegram'),
            T('Strg+Umschalt+O: Playlist-Eintrag in O-Töne aufteilen'), '',
            T('Die Sendungstasten lassen sich unter Datei › Systemsteuerung › Tastatur ändern.'),
            T('Linux: Die Desktopumgebung kann Super-Kombinationen und einzelne Funktionstasten selbst belegen. Orca nutzt Einfügen oder Feststelltaste als Orca-Taste; diese Kombinationen bleiben Orca vorbehalten.')]
        tv, sc = text_view('\n'.join(lines))
        acc(tv, T('Tastaturbedienung'))
        d.body.pack_start(sc, True, True, 0)
        d.foot(T('Schließen'), lambda: d.response(Gtk.ResponseType.CLOSE), primary=True)
        d.show_all()
        tv.grab_focus()
        tv.get_buffer().place_cursor(tv.get_buffer().get_start_iter())
        d.run()
        d.destroy()


class Tour(Dlg):
    """Einführung beim ersten Start – Schritt für Schritt, der jeweilige Bereich wird hervorgehoben."""

    @staticmethod
    def show(app):
        Tour(app).run_tour()

    def __init__(self, app):
        super().__init__(app, T('Einführung'), 500)
        self.set_modal(False)
        sr = kit.Speech.orca_running()
        self.steps = [
            (None, T('Willkommen bei Radiofrog'), T('Radiofrog ist dein Sendepult am Computer: Playlist, Jingles, Mikrofone und Stream in einem Programm – ein Mischpult brauchst du nicht.\n\nIn ein paar Schritten zeige ich dir, wo was ist.') + (T('\n\nScreenreader erkannt: Alt+1 liest jederzeit Player A vor, Strg+F1 zeigt alle Tasten, F6 springt zwischen den Bereichen. Radiofrog sagt Titelwechsel, Mikrofone und Restzeiten selbst an.') if sr else '')),
            ('players', T('Player A und B'), T('Hier laufen deine Titel. Groß siehst du die Restzeit, darunter die Wellenform mit den Cue-Punkten. Ist ein Player „als Nächstes“ markiert, startet er beim nächsten „Weiter“.\n\nStart und Stopp gehen auch mit F1 (Player A) und F2 (Player B). PFL hört einen Titel vor, ohne dass er auf Sendung geht.')),
            ('playlist', T('Die Playlist'), T('Zieh Titel aus der Bibliothek oder dem Dateimanager hierher. Radiofrog lädt die nächsten Titel automatisch in die Player und berechnet die Startzeiten.\n\nDoppelklick öffnet den Cue-Editor, Eingabe lädt einen Titel als Nächstes. Kontextmenü (Rechtsklick oder Kontextmenü-Taste): „Automation danach anhalten“ und mehr.')),
            ('top', T('Automation oder Assist'), T('Automation: Die Titel laufen von selbst nacheinander und blenden ineinander über.\nAssist: Du startest jeden Titel selbst.\n\nWeiter (Leertaste) startet sofort den nächsten Titel und blendet den laufenden aus.')),
            ('carts', T('Die Cartwall'), T('64 Tasten für Jingles, Effekte und Betten – genau wie das 8×8-Feld des AKAI APC mini. Ein Klick startet, ein zweiter stoppt.\n\nLeere Taste anklicken oder eine Datei draufziehen, um sie zu belegen. Kontextmenü: Bearbeiten, Farbe, Schleife, Lautstärke.')),
            ('library', T('Bibliothek'), T('Hier suchst du in deiner Musik. Zuerst einmal deine Ordner hinzufügen (Datei › Systemsteuerung › Bibliothek) – Jingles und Werbung erkennt Radiofrog am Ordnernamen.')),
            ('mixer', T('Das Mischpult'), T('Statt eines echten Pults: je ein Fader für Player, Carts, bis zu vier Mikrofone und eine Gäste-Leitung. AN schaltet ein Mikrofon auf Sendung (F9 bis F12), die Musik wird dabei automatisch leiser (Talkover).')),
            (None, 'Los geht’s', T('Am besten richtest du jetzt das Wichtigste ein. Die Einführung findest du jederzeit wieder unter Hilfe › Einführung.'))]
        self.i = 0
        self.count = lbl('', 'rf-dim')
        self.txt = lbl('', wrap=True)
        self.txt.set_max_width_chars(60)
        self.txt.set_selectable(True)
        self.actions = kit.Flow(8)
        for w in (self.count, self.txt, self.actions):
            self.body.pack_start(w, False, False, 4)
        self.skip = self.foot(T('Einführung überspringen'), self.finish, left=True)
        self.back = self.foot(T('Zurück'), lambda: (setattr(self, 'i', max(0, self.i - 1)), self.show_step()))
        self.next = self.foot(T('Weiter'), self.forward, primary=True)
        self.hl = None
        self.connect('response', lambda *_: self.finish())

    def run_tour(self):
        self.show_all()
        self.show_step()
        self.run()
        self.finish()

    def forward(self):
        if self.i == len(self.steps) - 1:
            self.finish()
        else:
            self.i += 1
            self.show_step()

    def finish(self):
        if getattr(self, '_done', False):
            return
        self._done = True
        self.highlight(None)
        self.app.send(type='tour.done')
        self.destroy()

    def show_step(self):
        area, title, body = self.steps[self.i]
        self.set_title(title)
        text(self.count, F('Schritt {0} von {1}: {2}', self.i + 1, len(self.steps), title))
        text(self.txt, body)
        for c in self.actions.get_children():
            self.actions.remove(c)
        if self.i == len(self.steps) - 1:
            import settings as settings_ui
            for label, action in ((T('Musikordner hinzufügen'), self.app.add_library_folder), (T('Mikrofone einrichten'), lambda: settings_ui.open(self.app, 'inputs')),
                                  (T('Stream einrichten'), lambda: settings_ui.open(self.app, 'stream')), (T('Tastenkürzel ansehen'), lambda: KeyHelp.show(self.app))):
                self.actions.add(btn(label, None, None, lambda a=action: (self.finish(), a())))
            self.actions.show_all()
        vis(self.back, self.i > 0)
        vis(self.skip, self.i < len(self.steps) - 1)
        self.next.set_label(T('Fertig') if self.i == len(self.steps) - 1 else 'Los geht’s' if self.i == 0 else T('Weiter'))
        self.highlight(area)
        self.next.grab_focus()
        self.app.say(self.count.get_text() + '. ' + body.replace('\n', ' '))

    def highlight(self, area):
        if self.hl is not None:
            cls(self.hl, 'highlight', False)
        roots = {'players': self.app.players['A']['root'], 'playlist': self.app.pl_pane, 'carts': self.app.cart_pane, 'library': self.app.browser_pane,
                 'mixer': self.app.mixer_pane if self.app.mixer_pane.get_visible() else None, 'top': None}
        self.hl = roots.get(area) if area else None
        if self.hl is not None:
            cls(self.hl, 'highlight')


class Rotation:
    @staticmethod
    def show(app):
        d = Dlg(app, T('Automatische laut.fm-Warnungen'), 760)
        d.hint(T('Prüft bekannte gesendete Songs und die geplante Playlist ab jetzt: 3-Stunden-Fenster, Wiederholungen sowie Künstler- und Albumfolgen. Die Prüfung ist ein Hinweis und verhindert keinen Titelstart. Bei Assist, Pausen und manuellen Änderungen verschieben sich die angenommenen Zeiten. Fehlende API-Daten oder Tags machen die Prüfung unvollständig.'))
        rows = (app.full or {}).get('playlist', [])
        body = ((app.tick or {}).get('rotationStatus') or T('Verlauf wird automatisch geladen.')) + '\n\n' + '\n\n'.join(
            ((x.get('t') or {}).get('title') or T('Titel')) + '\n' + (x.get('rotationWarning') or '') + '\n' + (x.get('rotationNote') or '') for x in rows if x.get('rotationWarning') or x.get('rotationNote'))
        tv, sc = text_view(body, 360)
        acc(tv, T('Prüfergebnis'))
        d.body.pack_start(sc, True, True, 0)
        d.foot(T('Schließen'), lambda: d.response(Gtk.ResponseType.CLOSE), primary=True)
        d.show_all()
        tv.grab_focus()
        d.run()
        d.destroy()


from cueeditor import CueEditor  # noqa: E402,F401  (braucht Dlg von oben)
