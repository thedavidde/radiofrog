using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Radiofrog.Ui
{
    public sealed partial class NativeView
    {
        /// <summary>Eine Cart-Taste: Knopf (Starten/Stoppen) + Lautstärkebalken + Fortschritt.</summary>
        sealed class CartTile : Button
        {
            public int Index;
            public SlotDto Slot;
            public bool Playing;
            public readonly Border Prog = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Opacity = 0.35 };
            public readonly TextBlock Title = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32 };
            public readonly QuietText Time = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11 };
            public readonly QuietText Num = new QuietText { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            public readonly VolBar Vol = new VolBar { HorizontalAlignment = HorizontalAlignment.Right };
            public readonly Border Stripe = new Border { Width = 4, HorizontalAlignment = HorizontalAlignment.Left };
            public CartTile(int i)
            {
                Index = i;
                // abgeleitete Klasse: den Windows-11-Knopfstil ausdrücklich übernehmen
                SetResourceReference(StyleProperty, typeof(Button));
                Padding = new Thickness(0); Margin = new Thickness(2); MinHeight = 34;
                HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Stretch;
                HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
                var g = new Grid { ClipToBounds = true };
                g.Children.Add(Prog);
                g.Children.Add(Stripe);
                var inner = new Grid { Margin = new Thickness(8, 3, 12, 3) };
                inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                inner.Children.Add(Title);
                var foot = new DockPanel();
                foot.Children.Add(Time);
                foot.Children.Add(Num);
                Grid.SetRow(foot, 1); inner.Children.Add(foot);
                g.Children.Add(inner);
                g.Children.Add(Vol);
                Content = g;
                Num.Text = (i + 1).ToString();
                Num.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg3");
                Time.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
                // Titel steckt im Namen; der Text in der Taste selbst wird nicht doppelt vorgelesen
                AutomationProperties.SetName(Title, "");
            }
        }

        readonly CartTile[] _tiles = new CartTile[64];
        ListBox _pages;
        TextBlock _cartMode;
        ToggleButton _cartFaderBtn;
        bool _cartFadersOn = true;
        UniformGrid _cartGrid;
        Pane _cartPane;
        bool _pagesUpdating;

        FrameworkElement BuildCarts()
        {
            _cartPane = new Pane("Cartwall");
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
            var h = new TextBlock { Text = "Cartwall", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            head.Children.Add(h);
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(tools, Dock.Right);
            _cartMode = new TextBlock { Text = global::Radiofrog.Core.L.T("Vorhören"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
            _cartMode.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Pfl");
            tools.Children.Add(_cartMode);
            _cartFaderBtn = UiKit.Toggle(global::Radiofrog.Core.L.T("Regler"), global::Radiofrog.Core.L.T("Regler an den Cart-Tasten"), global::Radiofrog.Core.L.T("Lautstärkeregler an den Tasten ein-/ausblenden"), () => ShowCartFaders(!_cartFadersOn, true));
            tools.Children.Add(_cartFaderBtn);
            tools.Children.Add(UiKit.Btn(global::Radiofrog.Core.L.T("Alle aus"), global::Radiofrog.Core.L.T("Alle Carts ausblenden"), global::Radiofrog.Core.L.T("Alle Carts ausblenden (Esc)"), () => Cmd("CARTWALL FADEOUT ALL"), "Esc"));
            var more = UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.MoreHorizontal24, null, global::Radiofrog.Core.L.T("Cartwall-Menü"), global::Radiofrog.Core.L.T("Cartwall laden/speichern"), null);
            more.Click += (_, __) => CartwallMenu(more);
            tools.Children.Add(more);
            head.Children.Add(tools);
            _pages = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            _pages.ItemsPanel = new ItemsPanelTemplate(panel);
            ScrollViewer.SetHorizontalScrollBarVisibility(_pages, ScrollBarVisibility.Disabled);
            _pages.Named(global::Radiofrog.Core.L.T("Cart-Seiten"), global::Radiofrog.Core.L.T("Pfeil links und rechts wechseln die Seite. F2 benennt die Seite um."));
            _pages.SelectionChanged += (_, __) => { if (!_pagesUpdating && _pages.SelectedItem is PageRow p) Send(new { type = "cart.page", page = p.Index }); };
            _pages.MouseDoubleClick += (_, __) => RenamePage();
            _pages.KeyDown += (_, e) => { if (e.Key == Key.F2) { e.Handled = true; RenamePage(); } };
            head.Children.Add(_pages);
            g.Children.Add(head);

            _cartGrid = new UniformGrid { Columns = 8, Rows = 8 };
            _cartGrid.Named(global::Radiofrog.Core.L.T("Cart-Tasten"), global::Radiofrog.Core.L.T("Pfeiltasten bewegen sich im 8 mal 8 Raster. Eingabe oder Leertaste startet und stoppt. Plus und Minus ändern die Lautstärke, F2 bearbeitet."));
            KeyboardNavigation.SetDirectionalNavigation(_cartGrid, KeyboardNavigationMode.Contained);
            KeyboardNavigation.SetTabNavigation(_cartGrid, KeyboardNavigationMode.Once);
            for (int i = 0; i < 64; i++)
            {
                var t = new CartTile(i);
                int idx = i;
                // sofort beim Drücken – zählt auf Sendung
                t.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject d && IsInside(d, t.Vol)) return;
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && t.Slot != null) { _cartDragFrom = idx; _dragStart = e.GetPosition(null); return; }
                    e.Handled = true;
                    t.Focus();
                    CartPress(idx);
                };
                t.PreviewMouseMove += (_, e) =>
                {
                    if (_cartDragFrom != idx || e.LeftButton != MouseButtonState.Pressed) return;
                    var dd = e.GetPosition(null) - _dragStart;
                    if (Math.Abs(dd.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(dd.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    _cartDragFrom = -1;
                    DragDrop.DoDragDrop(t, new DataObject("radiolist/cart", new[] { Tick?.Carts.Page ?? 0, idx }), DragDropEffects.Move | DragDropEffects.Copy);
                };
                t.Click += (_, e) =>
                {
                    // Tastatur (Eingabe/Leertaste) und Screenreader („Klicken“) – Maus wurde schon beim Drücken ausgelöst
                    if (Mouse.LeftButton == MouseButtonState.Pressed) return;
                    CartPress(idx);
                };
                t.KeyDown += (_, e) => CartKeys(t, e);
                t.ContextMenuOpening += (_, __) => t.ContextMenu = CartMenu(idx);
                t.ContextMenu = new ContextMenu();
                t.Vol.Changed += (v, final) => SetCartVol(idx, v, final);
                t.AllowDrop = true;
                t.DragOver += (_, e) => { var k = DropKind(e); e.Effects = k == null ? DragDropEffects.None : k == "cart" ? DragDropEffects.Move : DragDropEffects.Copy; t.BorderThickness = new Thickness(2); t.SetResourceReference(Control.BorderBrushProperty, "Rl.Accent"); e.Handled = true; };
                t.DragLeave += (_, __) => { t.ClearValue(Control.BorderThicknessProperty); t.ClearValue(Control.BorderBrushProperty); };
                t.Drop += (_, e) => { t.ClearValue(Control.BorderThicknessProperty); t.ClearValue(Control.BorderBrushProperty); DropOnCart(e, idx); e.Handled = true; };
                _tiles[i] = t;
                _cartGrid.Children.Add(t);
            }
            Grid.SetRow(_cartGrid, 1); g.Children.Add(_cartGrid);
            _cartPane.Child = g;
            ShowCartFaders(true, false);
            return _cartPane;
        }
        int _cartDragFrom = -1;

        static bool IsInside(DependencyObject d, DependencyObject parent)
        {
            while (d != null) { if (d == parent) return true; d = d is Visual ? VisualTreeHelper.GetParent(d) : null; }
            return false;
        }

        int CartPage => Tick?.Carts.Page ?? 0;

        void CartPress(int idx)
        {
            var t = _tiles[idx];
            if (t.Slot == null) Send(new { type = "cart.pick", page = CartPage, index = idx });
            else Send(new { type = "cart.toggle", page = CartPage, index = idx });
        }

        void CartKeys(CartTile t, KeyEventArgs e)
        {
            int i = t.Index;
            switch (e.Key)
            {
                case Key.Home: e.Handled = true; _tiles[(Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 0 : i - i % 8].Focus(); return;
                case Key.End: e.Handled = true; _tiles[(Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 63 : i - i % 8 + 7].Focus(); return;
                case Key.F2 when t.Slot != null: e.Handled = true; CartEditor.Show(this, CartPage, i, t.Slot); return;
                case Key.Add: case Key.OemPlus: case Key.Subtract: case Key.OemMinus:
                    if (t.Slot == null || (Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
                    e.Handled = true;
                    var up = e.Key == Key.Add || e.Key == Key.OemPlus;
                    var v = Math.Max(0, Math.Min(1, t.Vol.Value + (up ? 0.05 : -0.05)));
                    t.Vol.Set(v);
                    SetCartVol(i, v, true);
                    Say($"Cart {i + 1}: {Fmt.FaderSay(v)}");
                    return;
            }
        }

        readonly DateTime[] _cartVolSent = new DateTime[64];
        void SetCartVol(int index, double v, bool final)
        {
            var now = DateTime.UtcNow;
            if (!final && (now - _cartVolSent[index]).TotalMilliseconds < 40) return;
            _cartVolSent[index] = now;
            Send(new { type = "cart.volume", page = CartPage, index, v, final });
        }

        public void ShowCartFaders(bool on, bool save)
        {
            _cartFadersOn = on;
            UiKit.Check(_cartFaderBtn, on);
            foreach (var t in _tiles) UiKit.Vis(t.Vol, on && t.Slot != null);
            if (save) { Send(new { type = "ui.prefs", cartFaders = on }); Say(on ? global::Radiofrog.Core.L.T("Regler eingeblendet") : global::Radiofrog.Core.L.T("Regler ausgeblendet")); }
        }

        void RenderCarts()
        {
            if (Full == null) return;
            int page = Math.Min(CartPage, Math.Max(0, Full.CartPages.Count - 1));
            // Seiten
            _pagesUpdating = true;
            var names = Full.CartPages.Select((p, i) => string.IsNullOrWhiteSpace(p.Name) ? global::Radiofrog.Core.L.T("Seite ") + (i + 1) : p.Name).ToList();
            var cur = _pages.Items.OfType<PageRow>().Select(p => p.Name).ToList();
            if (!cur.SequenceEqual(names)) { _pages.Items.Clear(); for (int i = 0; i < names.Count; i++) _pages.Items.Add(new PageRow { Index = i, Name = names[i] }); }
            if (_pages.SelectedIndex != page && page < _pages.Items.Count) _pages.SelectedIndex = page;
            _pagesUpdating = false;
            UiKit.Name(_cartGrid, global::Radiofrog.Core.L.T("Cart-Tasten, ") + (page < names.Count ? names[page] : global::Radiofrog.Core.L.T("Seite ") + (page + 1)));

            var slots = Full.CartPages.ElementAtOrDefault(page)?.Slots ?? new List<SlotDto>();
            for (int i = 0; i < 64; i++)
            {
                var t = _tiles[i];
                var s = i < slots.Count ? slots[i] : null;
                t.Slot = s;
                t.Playing = false;
                UiKit.Text(t.Title, s?.Title ?? "");
                t.Time.SetText(s != null ? Fmt.Time(s.Dur) : "");
                t.Prog.Width = 0;
                var color = s != null ? Palette.FromHex(s.Color) : null;
                if (color != null) t.Stripe.Background = color; else t.Stripe.SetResourceReference(Border.BackgroundProperty, s != null ? "Rl.Fg3" : "Rl.Layer");
                UiKit.Vis(t.Stripe, s != null);
                t.Prog.Background = color ?? Palette.Accent;
                t.Opacity = s == null ? 0.6 : 1;
                t.Vol.Set(s?.Vol ?? 1);
                UiKit.Vis(t.Vol, _cartFadersOn && s != null);
                t.ToolTip = s == null ? global::Radiofrog.Core.L.F("Cart {0}: leer – klicken, um eine Datei zuzuweisen",i + 1) : global::Radiofrog.Core.L.F("{0} · {1}{2} – Umschalt+Ziehen zum Verschieben",s.Title,Fmt.Time(s.Dur),(s.Loop ? " · Schleife" : ""));
                UiKit.Name(t, CartLabel(i, s, false));
            }
        }

        static string CartLabel(int i, SlotDto s, bool playing)
        {
            if (s == null) return global::Radiofrog.Core.L.F("Cart {0}, leer. Eingabe: Datei zuweisen",i + 1);
            var v = s.Vol;
            return $"Cart {i + 1}: {s.Title}, {Fmt.Say(s.Dur)}{(s.Loop ? ", Schleife" : "")}{(v < 0.999 ? global::Radiofrog.Core.L.T(", Lautstärke ") + Fmt.FaderSay(v) : "")}{(playing ? global::Radiofrog.Core.L.T(", läuft") : "")}";
        }

        void TickCarts(TickDto t)
        {
            var playing = t.Carts.Playing.ToDictionary(p => p.I);
            for (int i = 0; i < 64; i++)
            {
                var tile = _tiles[i];
                // Lautstärke von außen geändert (APC-Fader)? Balken nachziehen
                if (i < t.Carts.Vols.Count && !tile.Vol.Dragging) tile.Vol.Set(t.Carts.Vols[i]);
                bool on = playing.TryGetValue(i, out var p);
                if (on != tile.Playing)
                {
                    tile.Playing = on;
                    if (tile.Slot != null) { tile.Slot.Vol = tile.Vol.Value; UiKit.Name(tile, CartLabel(i, tile.Slot, on)); }
                    Res(tile, Control.BorderBrushProperty, on ? "Rl.Go" : null);
                    tile.BorderThickness = new Thickness(on ? 2 : 1);
                }
                if (!on) { if (tile.Prog.Width != 0) { tile.Prog.Width = 0; tile.Time.SetText(tile.Slot != null ? Fmt.Time(tile.Slot.Dur) : ""); } continue; }
                var w = tile.ActualWidth * Math.Min(1, p.Len > 0 ? p.Pos / p.Len : 0);
                if (Math.Abs(tile.Prog.Width - w) > 0.5) tile.Prog.Width = w;
                tile.Time.SetText("−" + Fmt.Time(Math.Max(0, p.Len - p.Pos)));
                bool ending = tile.Slot != null && !tile.Slot.Loop && p.Len - p.Pos < 5;
                Res(tile, Control.BorderBrushProperty, ending ? "Rl.OnAir" : "Rl.Go");
            }
        }

        void CartwallMenu(FrameworkElement at)
        {
            var cm = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
            void Add(string h, Action a) { var mi = new MenuItem { Header = h }; mi.Click += (_, __) => a(); cm.Items.Add(mi); }
            Add(global::Radiofrog.Core.L.T("Cartwall laden …"), () => Send(new { type = "cartset.open" }));
            Add(global::Radiofrog.Core.L.T("Cartwall speichern …"), () => Send(new { type = "cartset.save" }));
            Add(global::Radiofrog.Core.L.T("Seite umbenennen …"), RenamePage);
            cm.Items.Add(new Separator());
            Add(global::Radiofrog.Core.L.T("Vorhör-Modus an/aus"), () => Cmd("CARTWALL MODE TOGGLE ON AIR/PFL"));
            Add(global::Radiofrog.Core.L.T("Alle Carts sofort stoppen"), () => Cmd("CARTWALL STOP ALL"));
            cm.IsOpen = true;
        }

        ContextMenu CartMenu(int index)
        {
            var cm = new ContextMenu();
            void Add(string h, Action a, string g = null) { var mi = new MenuItem { Header = h, InputGestureText = g ?? "" }; mi.Click += (_, __) => a(); cm.Items.Add(mi); }
            int page = CartPage;
            var s = _tiles[index].Slot;
            Add(global::Radiofrog.Core.L.T("Datei wählen …"), () => Send(new { type = "cart.pick", page, index }));
            if (s != null)
            {
                Add(global::Radiofrog.Core.L.T("Bearbeiten …"), () => CartEditor.Show(this, page, index, s), "F2");
                Add(global::Radiofrog.Core.L.T("In die Playlist (als Nächstes)"), () => Send(new { type = "playlist.add", paths = new[] { s.Path }, index = NextInsertIndex() }));
                Add(global::Radiofrog.Core.L.T("Auf andere Taste verschieben …"), () => AskCart.Show(this, page, (pg, to) =>
                {
                    if (pg != page) Send(new { type = "cart.assign", page = pg, index = to, paths = new[] { s.Path }, cues = new[] { new[] { s.CueIn, s.CueOut } } });
                    else Send(new { type = "cart.move", page, from = index, to });
                }));
                Add(global::Radiofrog.Core.L.T("Lautstärke auf 0 dB"), () => { _tiles[index].Vol.Set(1); SetCartVol(index, 1, true); });
                cm.Items.Add(new Separator());
                Add(global::Radiofrog.Core.L.T("Taste leeren"), () => Send(new { type = "cart.clear", page, index }));
            }
            return cm;
        }

        void RenamePage()
        {
            if (Full == null) return;
            int i = CartPage;
            var cur = Full.CartPages.ElementAtOrDefault(i)?.Name ?? "";
            var name = InputDialog.Ask(_w, global::Radiofrog.Core.L.T("Seite umbenennen"), global::Radiofrog.Core.L.T("Name der Cart-Seite"), cur);
            if (name != null) Send(new { type = "cart.pageName", page = i, name });
        }

        void DropOnCart(DragEventArgs e, int index)
        {
            int page = CartPage;
            switch (DropKind(e))
            {
                case "cart":
                {
                    var c = (int[])e.Data.GetData("radiolist/cart");
                    if (c[1] != index) Send(new { type = "cart.move", page, from = c[1], to = index });
                    break;
                }
                case "lib": Send(new { type = "cart.assign", page, index, paths = (string[])e.Data.GetData("radiolist/lib") }); break;
                case "pl":
                {
                    var id = (string)e.Data.GetData("radiolist/pl");
                    var it = Full?.Playlist.FirstOrDefault(x => x.Id == id);
                    if (it?.T != null) Send(new { type = "cart.assign", page, index, paths = new[] { it.T.Path }, cues = new[] { new[] { it.T.CueIn, it.T.CueOut } } });
                    break;
                }
                case "files":
                {
                    var files = MainWindow.ExpandFiles((string[])e.Data.GetData(DataFormats.FileDrop));
                    if (files.Count > 0) Send(new { type = "cart.assign", page, index, paths = files });
                    break;
                }
            }
        }
    }
}
