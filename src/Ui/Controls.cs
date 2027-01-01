using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Radiofrog.Ui
{
    /// <summary>Farben der Sendeoberfläche (hell/dunkel/Kontrast). Als DynamicResource „Rl.*“ in den App-Ressourcen.</summary>
    public static class Palette
    {
        public static bool Dark = true, Contrast, Strong;
        public static Brush OnAir, OnAirSoft, Go, GoSoft, Pfl, PflSoft, Fg, Fg2, Fg3, Line, LineStrong, Layer, Layer2, Solid, Accent, AccentFg,
            Jingle, Ad, News, Voice, Other, MeterLo, MeterMid, MeterHi, MeterBg, Wave, WavePlayed, Shade;

        static SolidColorBrush B(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c); b.Freeze(); return b;
        }
        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public static void Apply(bool dark, Color accent, Color accentFg, bool strong = false)
        {
            Dark = dark; Strong = strong;
            Contrast = SystemParameters.HighContrast;
            if (Contrast)
            {
                // Windows-Kontrastfarben: alles aus den Systemfarben
                Fg = Fg2 = Fg3 = SystemColors.WindowTextBrush; Line = LineStrong = SystemColors.WindowTextBrush;
                Layer = Layer2 = Solid = SystemColors.WindowBrush; Accent = SystemColors.HighlightBrush; AccentFg = SystemColors.HighlightTextBrush;
                OnAir = Go = Pfl = Jingle = Ad = News = Voice = Other = SystemColors.HighlightBrush;
                OnAirSoft = GoSoft = PflSoft = SystemColors.WindowBrush;
                MeterLo = MeterMid = MeterHi = SystemColors.HighlightBrush; MeterBg = SystemColors.WindowBrush;
                Wave = SystemColors.WindowTextBrush; WavePlayed = SystemColors.GrayTextBrush; Shade = B("#00000000");
            }
            else if (strong && dark)
            {
                // Radiofrog-eigener hoher Kontrast: reines Schwarz, weiße Schrift, kräftige Linien; alle Farben deutlich über 7:1
                Fg = B("#ffffff"); Fg2 = B("#f2f2f2"); Fg3 = B("#e6e6e6"); Line = B("#99ffffff"); LineStrong = B("#ffffff");
                Layer = B("#000000"); Layer2 = B("#141414"); Solid = B("#000000");
                OnAir = B("#ff9a9a"); OnAirSoft = B("#47ff6b6b"); Go = B("#66ff94"); GoSoft = B("#3866ff94"); Pfl = B("#ffd84d"); PflSoft = B("#40ffd84d");
                Jingle = B("#a9c4ff"); Ad = B("#ffae70"); News = B("#dcc6ff"); Voice = B("#55f0e0"); Other = B("#e6e6e6");
                MeterLo = B("#66ff94"); MeterMid = B("#ffe14d"); MeterHi = B("#ff7a7a"); MeterBg = B("#4dffffff");
                Wave = B("#ffffff"); WavePlayed = B("#8c8c8c"); Shade = B("#99000000");
            }
            else if (strong)
            {
                Fg = B("#000000"); Fg2 = B("#141414"); Fg3 = B("#1f1f1f"); Line = B("#99000000"); LineStrong = B("#000000");
                Layer = B("#ffffff"); Layer2 = B("#ececec"); Solid = B("#ffffff");
                OnAir = B("#8f0000"); OnAirSoft = B("#24b00000"); Go = B("#005a1e"); GoSoft = B("#24007a28"); Pfl = B("#6b3d00"); PflSoft = B("#29804a00");
                Jingle = B("#0a2f8f"); Ad = B("#7a3000"); News = B("#4a1f8f"); Voice = B("#00574f"); Other = B("#1f1f1f");
                MeterLo = B("#00701f"); MeterMid = B("#8a6a00"); MeterHi = B("#b00000"); MeterBg = B("#40000000");
                Wave = B("#000000"); WavePlayed = B("#6e6e6e"); Shade = B("#59000000");
            }
            else if (dark)
            {
                Fg = B("#eceef2"); Fg2 = B("#a9afbb"); Fg3 = B("#9aa1ad"); Line = B("#17ffffff"); LineStrong = B("#2effffff");
                Layer = B("#0bffffff"); Layer2 = B("#12ffffff"); Solid = B("#1e2128");
                OnAir = B("#ff8a8c"); OnAirSoft = B("#29ff4d4f"); Go = B("#3ccb6c"); GoSoft = B("#243ccb6c"); Pfl = B("#ffb627"); PflSoft = B("#29ffb627");
                Jingle = B("#7fa8ff"); Ad = B("#ff8a3d"); News = B("#c6a0ff"); Voice = B("#2ec4b6"); Other = B("#8c93a0");
                MeterLo = B("#3ccb6c"); MeterMid = B("#ffd23f"); MeterHi = B("#ff4d4f"); MeterBg = B("#26ffffff");
                Wave = B("#a9afbb"); WavePlayed = B("#5c6370"); Shade = B("#59000000");
            }
            else
            {
                Fg = B("#16181d"); Fg2 = B("#4d5461"); Fg3 = B("#5d6470"); Line = B("#17000000"); LineStrong = B("#2e000000");
                Layer = B("#9effffff"); Layer2 = B("#e6ffffff"); Solid = B("#f9fafb");
                OnAir = B("#b8221f"); OnAirSoft = B("#1fd92d2f"); Go = B("#0f6e30"); GoSoft = B("#1f13843a"); Pfl = B("#8a5300"); PflSoft = B("#24b86e00");
                Jingle = B("#1c4fae"); Ad = B("#9a420a"); News = B("#6a3fb5"); Voice = B("#0b6e66"); Other = B("#5d6470");
                MeterLo = B("#1f9d4c"); MeterMid = B("#d6a300"); MeterHi = B("#d92d2f"); MeterBg = B("#1f000000");
                Wave = B("#4d5461"); WavePlayed = B("#a3a9b3"); Shade = B("#40000000");
            }
            if (!Contrast && strong) { Accent = B(dark ? "#ffe14d" : "#0033cc"); AccentFg = B(dark ? "#000000" : "#ffffff"); }
            else if (!Contrast) { Accent = B(accent); AccentFg = B(accentFg); }

            var r = Application.Current.Resources;
            r["Rl.Fg"] = Fg; r["Rl.Fg2"] = Fg2; r["Rl.Fg3"] = Fg3; r["Rl.Line"] = Line; r["Rl.LineStrong"] = LineStrong;
            r["Rl.Layer"] = Layer; r["Rl.Layer2"] = Layer2; r["Rl.Solid"] = Solid; r["Rl.Accent"] = Accent; r["Rl.AccentFg"] = AccentFg;
            r["Rl.OnAir"] = OnAir; r["Rl.OnAirSoft"] = OnAirSoft; r["Rl.Go"] = Go; r["Rl.GoSoft"] = GoSoft; r["Rl.Pfl"] = Pfl; r["Rl.PflSoft"] = PflSoft;
            r["Rl.Jingle"] = Jingle; r["Rl.Ad"] = Ad; r["Rl.News"] = News; r["Rl.Voice"] = Voice; r["Rl.Other"] = Other;
        }

        public static Brush ForType(string type)
        {
            switch (type)
            {
                case "jingle": return Jingle;
                case "ad": return Ad;
                case "news": return News;
                case "voice": return Voice;
                case "music": return Fg3;
                default: return Other;
            }
        }

        public static Brush FromHex(string hex)
        {
            try { if (!string.IsNullOrEmpty(hex) && hex.Length == 7 && hex[0] == '#') return B(hex); } catch { }
            return null;
        }
    }

    /// <summary>Text, der für Screenreader unsichtbar ist (schnell wechselnde Zeiten, Pegelwerte) – Abfrage per Alt-Taste.</summary>
    public class QuietText : TextBlock
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new QuietPeer(this);
        sealed class QuietPeer : TextBlockAutomationPeer
        {
            public QuietPeer(TextBlock o) : base(o) { }
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
        public void SetText(string s) { if (Text != s) Text = s; }
    }

    /// <summary>Fader 0–1. Screenreader hören den Wert als „minus 3,5 dB“ statt als Prozent.</summary>
    public class DbSlider : Slider
    {
        public double Default = 1;
        public bool UserActive => IsMouseCaptureWithin || (DateTime.UtcNow - _lastUser).TotalMilliseconds < 600;
        DateTime _lastUser = DateTime.MinValue;
        bool _setting;
        /// <summary>Nur bei Bedienung (Maus, Tastatur, Screenreader) – nicht bei Aktualisierung aus der Engine.</summary>
        public event Action<double, bool> UserChanged;

        public DbSlider()
        {
            SetResourceReference(StyleProperty, typeof(Slider));
            Minimum = 0; Maximum = 1; SmallChange = 0.02; LargeChange = 0.1;
            Orientation = Orientation.Vertical;
            IsMoveToPointEnabled = true;
            Focusable = true;
            MouseDoubleClick += (_, e) => { SetUser(Default, true); e.Handled = true; };
            PreviewMouseWheel += (_, e) => { SetUser(Math.Max(0, Math.Min(1, Value + Math.Sign(e.Delta) * 0.02)), true); e.Handled = true; };
            PreviewMouseLeftButtonUp += (_, __) => UserChanged?.Invoke(Value, true);
            PreviewKeyDown += (_, e) =>
            {
                double v = Value;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                switch (e.Key)
                {
                    case Key.Up: case Key.Right: v += shift ? 0.1 : 0.02; break;
                    case Key.Down: case Key.Left: v -= shift ? 0.1 : 0.02; break;
                    case Key.PageUp: v += 0.1; break;
                    case Key.PageDown: v -= 0.1; break;
                    case Key.Home: v = Default; break;
                    case Key.End: v = 0; break;
                    default: return;
                }
                e.Handled = true;
                SetUser(Math.Max(0, Math.Min(1, v)), true);
            };
        }

        void SetUser(double v, bool final)
        {
            _lastUser = DateTime.UtcNow;
            _setting = true; Value = v; _setting = false;
            UserChanged?.Invoke(v, final);
        }

        /// <summary>Wert aus der Engine übernehmen (nicht während der Bedienung).</summary>
        public void Sync(double v)
        {
            if (UserActive || Math.Abs(Value - v) < 0.0005) return;
            _setting = true; Value = v; _setting = false;
        }

        string _text = "";
        protected override void OnValueChanged(double oldValue, double newValue)
        {
            base.OnValueChanged(oldValue, newValue);
            var t = Fmt.FaderSay(newValue);
            if (t != _text)
            {
                var old = _text; _text = t;
                (UIElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, t);
            }
            if (!_setting && IsMouseCaptureWithin) { _lastUser = DateTime.UtcNow; UserChanged?.Invoke(newValue, false); }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer : SliderAutomationPeer, IValueProvider
        {
            readonly DbSlider _s;
            public Peer(DbSlider s) : base(s) { _s = s; }
            public override object GetPattern(PatternInterface p)
            {
                if (p == PatternInterface.Value) return this;
                if (p == PatternInterface.RangeValue) return null; // sonst lesen Screenreader „85 Prozent“
                return base.GetPattern(p);
            }
            public string Value => Fmt.FaderSay(_s.Value);
            public bool IsReadOnly => false;
            public void SetValue(string value)
            {
                // „-6“, „-6 dB“, „0“ › Faderstellung
                var t = (value ?? "").ToLowerInvariant().Replace("db", "").Replace("minus", "-").Replace("−", "-").Replace(",", ".").Trim();
                if (t == "stumm" || t == "muted") { _s.SetUser(0, true); return; }
                if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var db)) throw new ArgumentException("Wert in dB angeben, z. B. −6");
                db = Math.Min(0, db);
                var v = db <= -59.9 ? 0 : 1 - Math.Pow(-db / 60, 1 / 1.5);
                _s.SetUser(Math.Max(0, Math.Min(1, v)), true);
            }
        }
    }

    /// <summary>Stereo-Pegelanzeige mit Spitzenhaltung (−60 … 0 dB). Für Screenreader unsichtbar (Abfrage: Alt+V).</summary>
    public sealed class Meter : FrameworkElement
    {
        public bool Horizontal;
        readonly double[] _shown = new double[2], _peak = new double[2];
        readonly DateTime[] _peakAt = new DateTime[2];

        public Meter() { SnapsToDevicePixels = true; IsHitTestVisible = false; }
        protected override AutomationPeer OnCreateAutomationPeer() => null;

        static double Pct(double db) => Math.Max(0, Math.Min(1, (db + 60) / 60));

        public void Set(double[] lr)
        {
            if (lr == null || lr.Length < 2) return;
            var now = DateTime.UtcNow;
            bool changed = false;
            for (int c = 0; c < 2; c++)
            {
                var p = Pct(lr[c]);
                var s = Math.Max(p, _shown[c] - 0.035); // weich abfallen
                if (Math.Abs(s - _shown[c]) > 0.002) { _shown[c] = s; changed = true; }
                if (p >= _peak[c] || (now - _peakAt[c]).TotalMilliseconds > 1200) { if (_peak[c] != p) changed = true; _peak[c] = p; _peakAt[c] = now; }
            }
            if (changed) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            const double gap = 2;
            for (int c = 0; c < 2; c++)
            {
                Rect bar = Horizontal ? new Rect(0, c * (h + gap) / 2, w, (h - gap) / 2) : new Rect(c * (w + gap) / 2, 0, (w - gap) / 2, h);
                dc.DrawRectangle(Palette.MeterBg, null, bar);
                double v = _shown[c];
                // Segmente: grün bis −18 dB, gelb bis −6 dB, rot darüber
                Seg(dc, bar, 0, Math.Min(v, 0.7), Palette.MeterLo);
                if (v > 0.7) Seg(dc, bar, 0.7, Math.Min(v, 0.9), Palette.MeterMid);
                if (v > 0.9) Seg(dc, bar, 0.9, v, Palette.MeterHi);
                var pk = _peak[c];
                if (pk > 0.01) Seg(dc, bar, Math.Max(0, pk - 0.012), pk, pk > 0.9 ? Palette.MeterHi : pk > 0.7 ? Palette.MeterMid : Palette.Fg);
            }
        }

        void Seg(DrawingContext dc, Rect bar, double from, double to, Brush b)
        {
            if (to <= from) return;
            Rect r = Horizontal
                ? new Rect(bar.X + bar.Width * from, bar.Y, bar.Width * (to - from), bar.Height)
                : new Rect(bar.X, bar.Bottom - bar.Height * to, bar.Width, bar.Height * (to - from));
            dc.DrawRectangle(b, null, r);
        }
    }

    /// <summary>Wellenform mit Cue-Punkten. Für Screenreader unsichtbar; Tastatur-Ersatz ist der Cue-Editor.</summary>
    public sealed class WaveView : FrameworkElement
    {
        public TrackDto Track;
        public double? Pos;
        public Func<string, byte[]> Peaks;
        /// <summary>Klick: Anteil 0–1 der Gesamtlänge, Umschalt gedrückt?</summary>
        public event Action<double, bool> Clicked;

        public WaveView()
        {
            SnapsToDevicePixels = true;
            Cursor = Cursors.Hand;
            MouseLeftButtonDown += (_, e) =>
            {
                if (ActualWidth <= 0) return;
                Clicked?.Invoke(Math.Max(0, Math.Min(1, e.GetPosition(this).X / ActualWidth)), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            };
        }
        protected override AutomationPeer OnCreateAutomationPeer() => null;

        public void Update(TrackDto t, double? pos)
        {
            if (ReferenceEquals(t, Track) && Nullable.Equals(pos, Pos) && !_pendingPeaks) return;
            Track = t; Pos = pos; InvalidateVisual();
        }
        bool _pendingPeaks;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // klickbar überall
            var t = Track;
            if (t == null || w <= 0 || h <= 0) return;
            double dur = t.Dur > 0 ? t.Dur : 1;
            double X(double s) => Math.Max(0, Math.Min(w, s / dur * w));
            var pk = Peaks?.Invoke(t.Path);
            _pendingPeaks = pk == null;
            double px = Pos.HasValue ? X(Pos.Value) : -1;
            if (pk != null && pk.Length > 0)
            {
                // eine Linie je Pixelspalte – als zwei Geometrien (gespielt/offen), damit es schnell bleibt
                var g1 = new StreamGeometry(); var g2 = new StreamGeometry();
                using (var c1 = g1.Open())
                using (var c2 = g2.Open())
                {
                    for (int i = 0; i < (int)w; i++)
                    {
                        var v = pk[Math.Min(pk.Length - 1, (int)(i / w * pk.Length))] / 255.0;
                        var bh = Math.Max(1, v * (h - 4));
                        var c = i < px ? c2 : c1;
                        double y0 = (h - bh) / 2;
                        c.BeginFigure(new Point(i, y0), true, true);
                        c.LineTo(new Point(i + 1, y0), false, false);
                        c.LineTo(new Point(i + 1, y0 + bh), false, false);
                        c.LineTo(new Point(i, y0 + bh), false, false);
                    }
                }
                g1.Freeze(); g2.Freeze();
                dc.DrawGeometry(Palette.Wave, null, g1);
                dc.DrawGeometry(Palette.WavePlayed, null, g2);
            }
            else dc.DrawRectangle(Palette.LineStrong, null, new Rect(0, h / 2 - 1, w, 2));
            // außerhalb Cue-In/Cue-Out abdunkeln
            dc.DrawRectangle(Palette.Shade, null, new Rect(0, 0, X(t.CueIn), h));
            dc.DrawRectangle(Palette.Shade, null, new Rect(X(t.CueOut), 0, Math.Max(0, w - X(t.CueOut)), h));
            void Mark(double s, Brush b) { if (s > 0 && s < dur) dc.DrawRectangle(b, null, new Rect(Math.Round(X(s)), 0, 2, h)); }
            Mark(t.CueIn, Palette.Go);
            if (t.Intro > 0) Mark(t.Intro, Palette.Voice);
            if (t.FadeOut > 0) Mark(t.FadeOut, Palette.Pfl);
            if (t.StartNext < t.CueOut) Mark(t.StartNext, Palette.Ad);
            Mark(t.CueOut, Palette.OnAir);
            if (px >= 0) dc.DrawRectangle(Palette.Fg, null, new Rect(Math.Round(px), 0, 2, h));
        }
    }

    /// <summary>Kleiner senkrechter Lautstärkebalken an einer Cart-Taste (Maus: ziehen, Rad, Doppelklick = 0 dB).</summary>
    public sealed class VolBar : FrameworkElement
    {
        public double Value = 1;
        public event Action<double, bool> Changed;
        public VolBar()
        {
            Width = 7; Cursor = Cursors.SizeNS; Margin = new Thickness(0, 3, 3, 3);
            MouseLeftButtonDown += (_, e) => { CaptureMouse(); Apply(e.GetPosition(this).Y, false); e.Handled = true; };
            MouseMove += (_, e) => { if (IsMouseCaptured) Apply(e.GetPosition(this).Y, false); };
            MouseLeftButtonUp += (_, e) => { if (IsMouseCaptured) { Apply(e.GetPosition(this).Y, true); ReleaseMouseCapture(); } e.Handled = true; };
            MouseWheel += (_, e) => { Set(Value + Math.Sign(e.Delta) * 0.03); Changed?.Invoke(Value, true); e.Handled = true; };
            PreviewMouseDown += (_, e) => { if (e.ClickCount == 2) { Set(1); Changed?.Invoke(1, true); e.Handled = true; } };
        }
        public bool Dragging => IsMouseCaptured;
        protected override AutomationPeer OnCreateAutomationPeer() => null;
        void Apply(double y, bool final) { Set(1 - y / Math.Max(1, ActualHeight)); Changed?.Invoke(Value, final); }
        public void Set(double v)
        {
            v = Math.Max(0, Math.Min(1, v));
            if (Math.Abs(v - Value) < 0.001) return;
            Value = v; InvalidateVisual();
            ToolTip = global::Radiofrog.Core.L.T("Lautstärke ") + Fmt.FaderDb(v);
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRoundedRectangle(Palette.MeterBg, null, new Rect(0, 0, w, h), 2, 2);
            dc.DrawRoundedRectangle(Value < 0.999 ? Palette.Pfl : Palette.Fg3, null, new Rect(0, h * (1 - Value), w, h * Value), 2, 2);
        }
    }

    /// <summary>Kleine Hilfen zum Bauen der Oberfläche im Code (jedes Bedienelement bekommt einen Namen für Screenreader).</summary>
    public static class UiKit
    {
        public static T Named<T>(this T e, string name, string help = null) where T : DependencyObject
        {
            AutomationProperties.SetName(e, name);
            if (help != null) AutomationProperties.SetHelpText(e, help);
            return e;
        }

        public static Button Btn(string text, string name, string tip, Action click, string keys = null)
        {
            var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), MinHeight = 30 };
            b.Named(name ?? text, tip);
            if (keys != null) AutomationProperties.SetAcceleratorKey(b, keys);
            if (click != null) b.Click += (_, __) => click();
            return b;
        }

        /// <summary>Knopf mit Windows-11-Symbol (Symbol ist für Screenreader unsichtbar, der Name zählt).</summary>
        public static Button IconBtn(Wpf.Ui.Controls.SymbolRegular icon, string text, string name, string tip, Action click, string keys = null)
        {
            var b = Btn(text ?? "", name, tip, click, keys);
            SetIconText(b, icon, text);
            if (text == null) b.Padding = new Thickness(8, 4, 8, 4);
            return b;
        }

        /// <summary>Inhalt „Symbol + Text“ setzen – nur bei Änderung (wird 20× pro Sekunde aufgerufen).</summary>
        public static void SetIconText(ContentControl b, Wpf.Ui.Controls.SymbolRegular icon, string text)
        {
            if (b.Content is StackPanel sp && sp.Tag is string key && key == icon + "|" + text) return;
            var p = new StackPanel { Orientation = Orientation.Horizontal, Tag = icon + "|" + text };
            var si = new Wpf.Ui.Controls.SymbolIcon { Symbol = icon, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(si, "");
            p.Children.Add(si);
            if (!string.IsNullOrEmpty(text)) p.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            b.Content = p;
        }

        public static ToggleButton Toggle(string text, string name, string tip, Action click, string keys = null)
        {
            var b = new ToggleButton { Content = text, ToolTip = tip, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), MinHeight = 30 };
            b.Named(name ?? text, tip);
            if (keys != null) AutomationProperties.SetAcceleratorKey(b, keys);
            // Zustand kommt aus der Engine – der Klick selbst schaltet nicht um
            b.Click += (_, __) => { b.IsChecked = !b.IsChecked; click?.Invoke(); };
            return b;
        }

        public static void Text(TextBlock t, string s) { if (t.Text != s) t.Text = s; }
        public static void Vis(UIElement e, bool on) { var v = on ? Visibility.Visible : Visibility.Collapsed; if (e.Visibility != v) e.Visibility = v; }
        public static void Check(ToggleButton b, bool on) { if (b.IsChecked != on) b.IsChecked = on; }
        public static void Name(DependencyObject e, string name) { if (AutomationProperties.GetName(e) != name) AutomationProperties.SetName(e, name); }
        public static void Tip(FrameworkElement e, string tip) { if (!Equals(e.ToolTip, tip)) e.ToolTip = tip; }
    }
}
