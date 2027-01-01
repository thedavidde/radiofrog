using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Fläche für die fünf Hauptbereiche. Ohne eigene Anordnung (Standard) verhält sie sich wie bisher: links Player (feste Höhe) und Playlist,
    /// rechts Cartwall und Bibliothek, unten das Mischpult. Mit gespeicherter Anordnung (PaneLayout) liegt jeder Bereich auf einem Raster von 24 × 24 Zellen.
    /// </summary>
    public sealed class LayoutHost : Panel
    {
        readonly Dictionary<string, FrameworkElement> _panes = new Dictionary<string, FrameworkElement>();
        Dictionary<string, CellRect> _cells = PaneLayout.Default(true);
        public FrameworkElement SimpleNow, Bar;
        public bool Simple { get => _simple; set { if (_simple != value) { _simple = value; InvalidateMeasure(); } } }
        public bool Custom { get => _custom; set { if (_custom != value) { _custom = value; InvalidateMeasure(); } } }
        public bool MixerVisible { get => _mixer; set { if (_mixer != value) { _mixer = value; InvalidateMeasure(); } } }
        bool _simple, _custom, _mixer = true;
        public readonly Dictionary<string, EditFrame> Frames = new Dictionary<string, EditFrame>();
        const double Pad = 5; // halber Abstand zwischen Bereichen im Raster

        public void Register(string key, FrameworkElement el) { _panes[key] = el; el.ClipToBounds = true; Children.Add(el); }
        public FrameworkElement Pane(string key) => _panes.TryGetValue(key, out var e) ? e : null;
        public Dictionary<string, CellRect> Cells { get => _cells; set { _cells = value; InvalidateMeasure(); } }

        bool Shown(FrameworkElement e) => e != null && e.Visibility != Visibility.Collapsed;

        /// <summary>Fläche, auf der das Raster liegt (Rand wie in der bisherigen Anordnung).</summary>
        Rect GridArea(Size s) => new Rect(Pad, 0, Math.Max(0, s.Width - 2 * Pad), Math.Max(0, s.Height - Pad));

        public Rect CellToRect(CellRect c, Size s)
        {
            var a = GridArea(s);
            double cw = a.Width / PaneLayout.Cols, ch = a.Height / PaneLayout.Rows;
            var r = new Rect(a.X + c.X * cw + Pad, a.Y + c.Y * ch + Pad, Math.Max(0, c.W * cw - 2 * Pad), Math.Max(0, c.H * ch - 2 * Pad));
            return r;
        }

        public Size CellSize(Size s) { var a = GridArea(s); return new Size(a.Width / PaneLayout.Cols, a.Height / PaneLayout.Rows); }

        /// <summary>Aktuelle Lage eines Bereichs in Rasterzellen (zum Übernehmen der Standardanordnung in den Bearbeitungsmodus).</summary>
        public CellRect RectToCell(Rect r, Size s)
        {
            var a = GridArea(s);
            double cw = a.Width / PaneLayout.Cols, ch = a.Height / PaneLayout.Rows;
            int x0 = (int)Math.Round((r.Left - Pad - a.X) / cw), y0 = (int)Math.Round((r.Top - Pad - a.Y) / ch);
            int x1 = (int)Math.Round((r.Right + Pad - a.X) / cw), y1 = (int)Math.Round((r.Bottom + Pad - a.Y) / ch);
            return new CellRect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>Berechnet die Lage aller sichtbaren Bereiche.</summary>
        Dictionary<string, Rect> Compute(Size s, bool measure)
        {
            var d = new Dictionary<string, Rect>();
            var players = Pane("players"); var playlist = Pane("playlist"); var carts = Pane("carts"); var lib = Pane("library"); var mixer = Pane("mixer");
            if (_simple)
            {
                double w = Math.Max(0, s.Width - 20), top = 4;
                if (Shown(SimpleNow)) { if (measure) SimpleNow.Measure(new Size(w, double.PositiveInfinity)); var h = SimpleNow.DesiredSize.Height; d["#simple"] = new Rect(10, top, w, h); top += h + 10; }
                d["playlist"] = new Rect(10, top, w, Math.Max(0, s.Height - top - 6));
                return d;
            }
            if (_custom)
            {
                foreach (var k in PaneLayout.Keys)
                    if (_cells.ContainsKey(k) && Shown(Pane(k))) d[k] = CellToRect(_cells[k], s);
                return d;
            }
            // Standard: wie bisher
            double W = s.Width, H = s.Height;
            double bottom = H - 6;
            if (Shown(mixer))
            {
                if (measure) mixer.Measure(new Size(Math.Max(0, W - 20), double.PositiveInfinity));
                double mh = mixer.DesiredSize.Height;
                d["mixer"] = new Rect(10, Math.Max(0, H - mh - 10), Math.Max(0, W - 20), mh);
                bottom = H - mh - 10 - 6;
                if (bottom < 0) bottom = 0;
            }
            double ax = 10, ay = 4, aw = Math.Max(0, W - 20), ah = Math.Max(0, bottom - ay);
            double leftW = Math.Max(Math.Min(420, aw), (aw - 10) * 1.12 / 2.12), rightW = Math.Max(0, aw - 10 - leftW);
            if (rightW < 380 && aw - 10 - 380 >= 420) { rightW = 380; leftW = aw - 10 - rightW; }
            double ph = 0;
            if (Shown(players)) { if (measure) players.Measure(new Size(leftW, double.PositiveInfinity)); ph = Math.Min(players.DesiredSize.Height, ah); d["players"] = new Rect(ax, ay, leftW, ph); }
            double plTop = ay + (ph > 0 ? ph + 10 : 0);
            d["playlist"] = new Rect(ax, plTop, leftW, Math.Max(0, ay + ah - plTop));
            double rx = ax + leftW + 10, cartH = Math.Max(Math.Min(250, ah), (ah - 10) * 1.5 / 2.5);
            if (ah - 10 - cartH < 180 && ah - 10 - 180 >= 250) cartH = ah - 10 - 180;
            d["carts"] = new Rect(rx, ay, rightW, Math.Max(0, cartH));
            d["library"] = new Rect(rx, ay + cartH + 10, rightW, Math.Max(0, ah - cartH - 10));
            return d;
        }

        public Dictionary<string, Rect> CurrentRects() => Compute(new Size(ActualWidth, ActualHeight), false);

        protected override Size MeasureOverride(Size availableSize)
        {
            var s = new Size(double.IsInfinity(availableSize.Width) ? 1000 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 700 : availableSize.Height);
            var r = Compute(s, true);
            foreach (UIElement c in Children)
            {
                var key = KeyOf(c);
                if (key != null && r.TryGetValue(key, out var rc)) c.Measure(rc.Size);
                else if (c == Bar) c.Measure(new Size(Math.Min(s.Width - 40, 980), double.PositiveInfinity));
                else c.Measure(new Size(0, 0));
            }
            return s;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var r = Compute(finalSize, false);
            foreach (UIElement c in Children)
            {
                var key = KeyOf(c);
                if (key != null && r.TryGetValue(key, out var rc)) c.Arrange(rc);
                else if (c == Bar) { var ds = c.DesiredSize; c.Arrange(new Rect(Math.Max(0, (finalSize.Width - ds.Width) / 2), 8, ds.Width, ds.Height)); }
                else c.Arrange(new Rect(0, 0, 0, 0));
            }
            return finalSize;
        }

        /// <summary>Welcher Bereich gehört zu dem Element (Bereich selbst oder sein Bearbeitungsrahmen)?</summary>
        string KeyOf(UIElement c)
        {
            if (c == SimpleNow) return "#simple";
            if (c is EditFrame f) return f.Key;
            foreach (var kv in _panes) if (kv.Value == c) return kv.Key;
            return null;
        }
    }

    /// <summary>Rahmen über einem Bereich im Bearbeitungsmodus: verschieben (Mitte), Größe ändern (Ränder und Ecken) – per Maus und per Tastatur.</summary>
    public sealed class EditFrame : Border
    {
        public readonly string Key, Title;
        readonly TextBlock _info;
        readonly Func<string, CellRect> _get;
        readonly Func<string, CellRect, bool> _apply;
        readonly Action<string> _announce;
        readonly LayoutHost _host;
        bool _drag; string _zone = ""; Point _start; CellRect _orig;

        public EditFrame(LayoutHost host, string key, string title, Func<string, CellRect> get, Func<string, CellRect, bool> apply, Action<string> announce)
        {
            _host = host; Key = key; Title = title; _get = get; _apply = apply; _announce = announce;
            Focusable = true;
            CornerRadius = new CornerRadius(8); BorderThickness = new Thickness(3);
            SetResourceReference(BorderBrushProperty, "Rl.Accent");
            Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x10, 0x10, 0x14));
            Cursor = Cursors.SizeAll;
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _info = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD8)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            sp.Children.Add(_info);
            Child = sp;
            AutomationProperties.SetName(this, title + ", " + L.T("Fensterbereich"));
            AutomationProperties.SetHelpText(this, L.T("Pfeiltasten verschieben den Bereich, Umschalt plus Pfeiltasten ändern die Größe, Strg macht größere Schritte. Tab wechselt zum nächsten Bereich, Escape beendet."));
            GotKeyboardFocus += (_, __) => { BorderThickness = new Thickness(5); };
            LostKeyboardFocus += (_, __) => { BorderThickness = new Thickness(3); };
            Refresh();
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new FramePeer(this);
        sealed class FramePeer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer
        {
            public FramePeer(EditFrame o) : base(o) { }
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Group;
            protected override string GetClassNameCore() => "EditFrame";
            protected override bool IsControlElementCore() => true;
            protected override bool IsContentElementCore() => true;
            protected override bool IsKeyboardFocusableCore() => true;
        }

        public void Refresh()
        {
            var r = _get(Key);
            AutomationProperties.SetItemStatus(this, L.F("Spalte {0}, Zeile {1}, Breite {2}, Höhe {3}", r.X + 1, r.Y + 1, r.W, r.H));
            _info.Text = L.F("Spalte {0}, Zeile {1} · {2} × {3}", r.X + 1, r.Y + 1, r.W, r.H);
        }

        string ZoneAt(Point p)
        {
            const double edge = 12;
            string z = "";
            if (p.Y < edge) z += "T"; else if (p.Y > ActualHeight - edge) z += "B";
            if (p.X < edge) z += "L"; else if (p.X > ActualWidth - edge) z += "R";
            return z;
        }

        static Cursor CursorFor(string z)
        {
            if (z == "L" || z == "R") return Cursors.SizeWE;
            if (z == "T" || z == "B") return Cursors.SizeNS;
            if (z == "TL" || z == "BR" || z == "LT" || z == "RB") return Cursors.SizeNWSE;
            if (z.Length == 2) return Cursors.SizeNESW;
            return Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_drag) { Cursor = CursorFor(ZoneAt(e.GetPosition(this))); return; }
            var cs = _host.CellSize(new Size(_host.ActualWidth, _host.ActualHeight));
            if (cs.Width <= 0 || cs.Height <= 0) return;
            var p = e.GetPosition(_host);
            int dx = (int)Math.Round((p.X - _start.X) / cs.Width), dy = (int)Math.Round((p.Y - _start.Y) / cs.Height);
            var r = _orig;
            if (_zone.Length == 0) { r.X += dx; r.Y += dy; }
            else
            {
                if (_zone.Contains("L")) { r.X += dx; r.W -= dx; }
                if (_zone.Contains("R")) r.W += dx;
                if (_zone.Contains("T")) { r.Y += dy; r.H -= dy; }
                if (_zone.Contains("B")) r.H += dy;
            }
            var cur = _get(Key);
            if (r.X != cur.X || r.Y != cur.Y || r.W != cur.W || r.H != cur.H) { if (_apply(Key, r)) Refresh(); }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            _zone = ZoneAt(e.GetPosition(this));
            _start = e.GetPosition(_host); _orig = _get(Key); _drag = true;
            CaptureMouse(); e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_drag) return;
            _drag = false; ReleaseMouseCapture();
            _announce(PaneLayout.Describe(Title, _get(Key)));
            e.Handled = true;
        }
    }
}
