"""Cartwall: 64 Tasten je Seite (wie das 8×8-Feld des APC mini), Seitenwahl, Regler an den Tasten, Ziehen und Ablegen."""
import time
from gi.repository import Gtk, Gdk, GLib, Atk
import kit
from kit import T, F, acc, cls, vis, text, lbl, btn, Toggle, popup, ftime, fsay, fader_say, set_source
from widgets import VolBar
import dialogs


class CartTile(Gtk.Button):
    def __init__(self, i, owner):
        super().__init__()
        self.index = i
        self.slot = None
        self.playing = False
        self.state_css = ''
        self.progress = 0.0
        self.color = None
        cls(self, 'rf-cart')
        self.set_relief(Gtk.ReliefStyle.NORMAL)
        self.set_hexpand(True)
        self.set_vexpand(True)
        ov = Gtk.Overlay()
        self.bg = Gtk.DrawingArea()
        self.bg.connect('draw', self.draw_bg)
        ov.add(self.bg)
        row = Gtk.Box()
        inner = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        inner.set_margin_start(8)
        inner.set_margin_end(4)
        inner.set_margin_top(3)
        inner.set_margin_bottom(3)
        self.title = lbl('', 'rf-small', wrap=True)
        self.title.set_lines(2)
        self.title.set_ellipsize(3)
        self.title.set_width_chars(1)
        self.title.set_max_width_chars(10)
        self.title.set_valign(Gtk.Align.START)
        self.title.set_vexpand(True)
        foot = Gtk.Box()
        self.time = lbl('', 'rf-dim rf-mono rf-small')
        self.num = lbl(str(i + 1), 'rf-faint rf-small', xalign=1)
        foot.pack_start(self.time, True, True, 0)
        foot.pack_end(self.num, False, False, 0)
        inner.pack_start(self.title, True, True, 0)
        inner.pack_end(foot, False, False, 0)
        row.pack_start(inner, True, True, 0)
        self.vol = VolBar(lambda v, final: owner.set_cart_vol(self.index, v, final))
        row.pack_end(self.vol, False, False, 0)
        ov.add_overlay(row)
        self.add(ov)
        # Titel steckt im Namen der Taste; die Beschriftung darin nicht doppelt vorlesen
        for w in (self.title, self.time, self.num):
            kit.quiet(w)

    def draw_bg(self, w, cr):
        width, h = w.get_allocated_width(), w.get_allocated_height()
        if self.slot is None:
            return
        c = self.color or 'fg3'
        set_source(cr, c)
        cr.rectangle(0, 0, 4, h)
        cr.fill()
        if self.progress > 0:
            set_source(cr, self.color or 'accent', 0.35)
            cr.rectangle(0, 0, width * self.progress, h)
            cr.fill()

    def set_state(self, css):
        if css != self.state_css:
            for c in ('playing', 'ending'):
                cls(self, c, c == css)
            self.state_css = css


class CartsMixin:

    def build_carts(self):
        self.cart_pane = kit.frame('Cartwall')
        head = Gtk.Box(spacing=6)
        head.set_margin_bottom(6)
        head.pack_start(lbl('Cartwall', 'rf-head'), False, False, 4)
        self.pages_box = Gtk.Box(spacing=2)
        cls(self.pages_box, 'linked')
        acc(self.pages_box, T('Cart-Seiten'), T('Pfeil links und rechts wechseln die Seite. F2 benennt die Seite um.'), Atk.Role.PAGE_TAB_LIST)
        self.page_buttons = []
        self.page_names = []
        sc = Gtk.ScrolledWindow()
        sc.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.NEVER)
        sc.add(self.pages_box)
        sc.set_hexpand(True)
        sc.set_propagate_natural_width(True)
        head.pack_start(sc, True, True, 0)
        self.cart_mode = lbl(T('Vorhören'), 'rf-pfl')
        head.pack_end(self.cart_mode, False, False, 0)
        more = btn('⋯', T('Cartwall-Menü'), T('Cartwall laden/speichern'), None)
        more.connect('clicked', lambda b: self.cartwall_menu(b))
        head.pack_end(more, False, False, 0)
        head.pack_end(btn(T('Alle aus'), T('Alle Carts ausblenden'), T('Alle Carts ausblenden (Esc)'), lambda: self.cmd('CARTWALL FADEOUT ALL'), 'Esc'), False, False, 0)
        self.cart_fader_btn = Toggle(T('Regler'), T('Regler an den Cart-Tasten'), T('Lautstärkeregler an den Tasten ein-/ausblenden'), lambda: self.show_cart_faders(not self.cart_faders_on, True))
        head.pack_end(self.cart_fader_btn, False, False, 0)
        self.cart_pane.pack_start(head, False, False, 0)
        self.cart_grid = Gtk.Grid(row_homogeneous=True, column_homogeneous=True, row_spacing=2, column_spacing=2)
        acc(self.cart_grid, T('Cart-Tasten'), T('Pfeiltasten bewegen sich im 8 mal 8 Raster. Eingabe oder Leertaste startet und stoppt. Plus und Minus ändern die Lautstärke, F2 bearbeitet.'), Atk.Role.PANEL)
        self.tiles = []
        self.cart_vol_sent = [0.0] * 64
        self.cart_faders_on = True
        self.cart_drag_from = -1
        for i in range(64):
            t = CartTile(i, self)
            t.connect('button-press-event', self.cart_press_event)
            t.connect('clicked', lambda b: self.cart_clicked(b))
            t.connect('key-press-event', self.cart_keys)
            self.drag_source(t, 'cart', lambda tile=t: [self.cart_page(), tile.index] if tile.slot else None)
            # Ziehen nur mit Umschalt: ohne Umschalt nimmt cart_press_event den Klick sofort (zählt auf Sendung)
            self.drop_target(t, lambda kind, data, y, idx=i: self.drop_on_cart(kind, data, idx))
            self.tiles.append(t)
        # rückwärts einhängen: GtkGrid führt die Kinder in umgekehrter Reihenfolge – so lesen Screenreader 1 bis 64
        for t in reversed(self.tiles):
            self.cart_grid.attach(t, t.index % 8, t.index // 8, 1, 1)
        self.cart_pane.pack_start(self.cart_grid, True, True, 0)
        return self.cart_pane

    def cart_page(self):
        return ((self.tick or {}).get('carts') or {}).get('page', 0)

    def cart_press_event(self, tile, e):
        if e.button == 3:
            tile.grab_focus()
            self.cart_menu(tile.index, e)
            return True
        if e.button != 1 or e.type != Gdk.EventType.BUTTON_PRESS:
            return e.type in (Gdk.EventType._2BUTTON_PRESS, Gdk.EventType._3BUTTON_PRESS)
        if e.state & Gdk.ModifierType.SHIFT_MASK and tile.slot is not None:
            return False  # Umschalt+Ziehen verschiebt
        # sofort beim Drücken – zählt auf Sendung
        tile.grab_focus()
        tile._mouse = time.monotonic()
        self.cart_press(tile.index)
        return True

    def cart_clicked(self, tile):
        # Tastatur (Eingabe/Leertaste) und Screenreader („Klicken“) – Maus wurde schon beim Drücken ausgelöst
        if time.monotonic() - getattr(tile, '_mouse', 0) < 0.4:
            return
        self.cart_press(tile.index)

    def cart_press(self, idx):
        t = self.tiles[idx]
        if t.slot is None:
            f = kit.choose(self, T('Datei für Cart ') + str(idx + 1), multiple=True, filters=kit.AUDIO_FILTER)
            if f:
                self.send(type='cart.pick', page=self.cart_page(), index=idx, paths=f)
        else:
            self.send(type='cart.toggle', page=self.cart_page(), index=idx)

    def cart_keys(self, tile, e):
        i = tile.index
        ctrl = bool(e.state & Gdk.ModifierType.CONTROL_MASK)
        k = e.keyval
        if k in (Gdk.KEY_Home, Gdk.KEY_KP_Home):
            self.tiles[0 if ctrl else i - i % 8].grab_focus()
            return True
        if k in (Gdk.KEY_End, Gdk.KEY_KP_End):
            self.tiles[63 if ctrl else i - i % 8 + 7].grab_focus()
            return True
        if k in (Gdk.KEY_Up, Gdk.KEY_Down, Gdk.KEY_Left, Gdk.KEY_Right) and not ctrl:
            d = {Gdk.KEY_Up: -8, Gdk.KEY_Down: 8, Gdk.KEY_Left: -1, Gdk.KEY_Right: 1}[k]
            j = i + d
            if 0 <= j < 64 and not (d == -1 and i % 8 == 0) and not (d == 1 and i % 8 == 7):
                self.tiles[j].grab_focus()
            return True
        if k == Gdk.KEY_F2 and tile.slot is not None:
            dialogs.CartEditor.show(self, self.cart_page(), i, tile.slot)
            return True
        if k in (Gdk.KEY_plus, Gdk.KEY_KP_Add, Gdk.KEY_minus, Gdk.KEY_KP_Subtract) and tile.slot is not None and not ctrl:
            up = k in (Gdk.KEY_plus, Gdk.KEY_KP_Add)
            v = max(0, min(1, tile.vol.value + (0.05 if up else -0.05)))
            tile.vol.set(v)
            self.set_cart_vol(i, v, True)
            self.say(f'Cart {i + 1}: {fader_say(v)}')
            return True
        if k == Gdk.KEY_Menu or (k == Gdk.KEY_F10 and e.state & Gdk.ModifierType.SHIFT_MASK):
            self.cart_menu(i, None)
            return True
        return False

    def set_cart_vol(self, index, v, final):
        now = time.monotonic()
        if not final and now - self.cart_vol_sent[index] < 0.04:
            return
        self.cart_vol_sent[index] = now
        self.send(type='cart.volume', page=self.cart_page(), index=index, v=v, final=final)

    def show_cart_faders(self, on, save):
        self.cart_faders_on = on
        self.cart_fader_btn.show_state(on)
        for t in self.tiles:
            vis(t.vol, on and t.slot is not None)
        if save:
            self.send(type='ui.prefs', cartFaders=on)
            self.say(T('Regler eingeblendet') if on else T('Regler ausgeblendet'))

    def page_name(self, i):
        pages = (self.full or {}).get('cartPages', [])
        n = pages[i].get('name') if i < len(pages) else None
        return n if n and n.strip() else T('Seite ') + str(i + 1)

    def render_carts(self):
        if not self.full:
            return
        pages = self.full.get('cartPages', [])
        page = min(self.cart_page(), max(0, len(pages) - 1))
        names = [self.page_name(i) for i in range(len(pages))]
        if names != self.page_names:
            self.page_names = names
            for b in self.page_buttons:
                self.pages_box.remove(b)
            self.page_buttons = []
            for i, n in enumerate(names):
                b = Toggle(n, n, None, lambda i=i: self.send(type='cart.page', page=i))
                acc(b, n, None, Atk.Role.PAGE_TAB)
                b.connect('key-press-event', self.page_keys)
                b.connect('button-press-event', lambda w, e: (self.rename_page(), True)[-1] if e.type == Gdk.EventType._2BUTTON_PRESS else False)
                self.pages_box.pack_start(b, False, False, 0)
                self.page_buttons.append(b)
            self.pages_box.show_all()
        for i, b in enumerate(self.page_buttons):
            b.show_state(i == page)
            a = b.get_accessible()
            if a:
                a.notify_state_change(Atk.StateType.SELECTED, i == page)
        acc(self.cart_grid, T('Cart-Tasten, ') + (names[page] if page < len(names) else T('Seite ') + str(page + 1)))
        slots = pages[page]['slots'] if page < len(pages) else []
        for i, t in enumerate(self.tiles):
            s = slots[i] if i < len(slots) else None
            t.slot = s
            t.playing = False
            text(t.title, (s or {}).get('title') or '')
            text(t.time, ftime(s['dur']) if s else '')
            t.progress = 0
            col = (s or {}).get('color') or ''
            t.color = col if len(col) == 7 and col.startswith('#') else None
            cls(t, 'empty', s is None)
            t.vol.set((s or {}).get('vol', 1))
            vis(t.vol, self.cart_faders_on and s is not None)
            t.set_state('')
            t.bg.queue_draw()
            t.set_tooltip_text(F('Cart {0}: leer – klicken, um eine Datei zuzuweisen', i + 1) if s is None else F('{0} · {1}{2} – Umschalt+Ziehen zum Verschieben', s['title'], ftime(s['dur']), ' · Schleife' if s.get('loop') else ''))
            acc(t, self.cart_label(i, s, False))

    def cart_label(self, i, s, playing):
        if s is None:
            return F('Cart {0}, leer. Eingabe: Datei zuweisen', i + 1)
        v = s.get('vol', 1)
        return f"Cart {i + 1}: {s['title']}, {fsay(s['dur'])}" + (', Schleife' if s.get('loop') else '') + ((T(', Lautstärke ') + fader_say(v)) if v < 0.999 else '') + (T(', läuft') if playing else '')

    def tick_carts(self, t):
        c = t.get('carts') or {}
        playing = {p['i']: p for p in c.get('playing', [])}
        vols = c.get('vols') or []
        for i, tile in enumerate(self.tiles):
            if i < len(vols) and not tile.vol.dragging:
                tile.vol.set(vols[i])
            p = playing.get(i)
            on = p is not None
            if on != tile.playing:
                tile.playing = on
                if tile.slot is not None:
                    tile.slot['vol'] = tile.vol.value
                    acc(tile, self.cart_label(i, tile.slot, on))
            if not on:
                if tile.progress:
                    tile.progress = 0
                    tile.bg.queue_draw()
                    text(tile.time, ftime(tile.slot['dur']) if tile.slot else '')
                tile.set_state('')
                continue
            prog = min(1, p['pos'] / p['len']) if p.get('len') else 0
            if abs(prog - tile.progress) > 0.003:
                tile.progress = prog
                tile.bg.queue_draw()
            text(tile.time, '−' + ftime(max(0, p['len'] - p['pos'])))
            ending = tile.slot is not None and not tile.slot.get('loop') and p['len'] - p['pos'] < 5
            tile.set_state('ending' if ending else 'playing')

    def page_keys(self, b, e):
        k = e.keyval
        page = self.cart_page()
        if k in (Gdk.KEY_Left, Gdk.KEY_Right):
            n = len(self.page_buttons)
            j = max(0, min(n - 1, page + (1 if k == Gdk.KEY_Right else -1)))
            if j != page:
                self.send(type='cart.page', page=j)
                self.page_buttons[j].grab_focus()
            return True
        if k == Gdk.KEY_F2:
            self.rename_page()
            return True
        return False

    def cartwall_menu(self, at):
        popup([(T('Cartwall laden …'), self.cartset_open), (T('Cartwall speichern …'), self.cartset_save), (T('Seite umbenennen …'), self.rename_page), None,
               (T('Vorhör-Modus an/aus'), lambda: self.cmd('CARTWALL MODE TOGGLE ON AIR/PFL')),
               (T('Alle Carts sofort stoppen'), lambda: self.cmd('CARTWALL STOP ALL'))], at)

    def cart_menu(self, index, event):
        page = self.cart_page()
        s = self.tiles[index].slot
        items = [(T('Datei wählen …'), lambda: self.cart_press(index) if s is None else self.pick_cart(page, index))]
        if s is not None:
            def move():
                def done(pg, to):
                    if pg != page:
                        self.send(type='cart.assign', page=pg, index=to, paths=[s['path']], cues=[[s.get('cueIn') or 0, s.get('cueOut') or -1]])
                    else:
                        self.send(type='cart.move', page=page, **{'from': index, 'to': to})
                dialogs.AskCart.show(self, page, done)
            items += [(T('Bearbeiten …'), lambda: dialogs.CartEditor.show(self, page, index, s), 'F2'),
                      (T('In die Playlist (als Nächstes)'), lambda: self.send(type='playlist.add', paths=[s['path']], index=self.next_insert_index())),
                      (T('Auf andere Taste verschieben …'), move),
                      (T('Lautstärke auf 0 dB'), lambda: (self.tiles[index].vol.set(1), self.set_cart_vol(index, 1, True))), None,
                      (T('Taste leeren'), lambda: self.send(type='cart.clear', page=page, index=index))]
        popup(items, self.tiles[index], event)

    def pick_cart(self, page, index):
        f = kit.choose(self, T('Datei für Cart ') + str(index + 1), multiple=True, filters=kit.AUDIO_FILTER)
        if f:
            self.send(type='cart.pick', page=page, index=index, paths=f)

    def rename_page(self):
        if not self.full:
            return
        i = self.cart_page()
        pages = self.full.get('cartPages', [])
        name = dialogs.ask_text(self, T('Seite umbenennen'), T('Name der Cart-Seite'), pages[i].get('name') if i < len(pages) else '')
        if name is not None:
            self.send(type='cart.pageName', page=i, name=name)

    def cartset_open(self):
        f = kit.choose(self, T('Cartwall laden'), filters=[('Radiofrog-Cartwall (*.rlcarts)', ['*.rlcarts'])])
        if f:
            self.send(type='cartset.open', path=f[0])

    def cartset_save(self):
        f = kit.choose(self, T('Cartwall speichern'), save=True, filters=[('Radiofrog-Cartwall (*.rlcarts)', ['*.rlcarts'])], name='Cartwall.rlcarts')
        if f:
            self.send(type='cartset.save', path=f[0] if f[0].endswith('.rlcarts') else f[0] + '.rlcarts')

    def drop_on_cart(self, kind, data, index):
        page = self.cart_page()
        if kind == 'cart':
            if data[1] != index:
                self.send(type='cart.move', page=page, **{'from': data[1], 'to': index})
        elif kind == 'lib':
            self.send(type='cart.assign', page=page, index=index, paths=data)
        elif kind == 'pl':
            it = next((x for x in (self.full or {}).get('playlist', []) if x['id'] == data), None)
            if it and it.get('t'):
                self.send(type='cart.assign', page=page, index=index, paths=[it['t']['path']], cues=[[it['t'].get('cueIn') or 0, it['t'].get('cueOut') or -1]])
        elif kind == 'files':
            files = kit.expand_files(data)
            if files:
                self.send(type='cart.assign', page=page, index=index, paths=files)
