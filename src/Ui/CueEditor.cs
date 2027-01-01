using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using L = global::Radiofrog.Core.L;

namespace Radiofrog.Ui
{
    /// <summary>Ein Cue-Punkt im Editor: Schlüssel, Name, Farbe und Erklärung.</summary>
    public sealed class CueMark
    {
        public string Key, Name, Short, Help;
        public Color Color;
        public bool Optional, Auto;
        public static readonly CueMark[] All =
        {
            new CueMark { Key = "cueIn", Name = "Cue-In", Short = "Cue In", Color = Color.FromRgb(0x3d, 0xdc, 0x84), Auto = true, Help = L.T("Start des Titels") },
            new CueMark { Key = "intro", Name = L.T("Ramp / Intro-Ende"), Short = "Ramp", Color = Color.FromRgb(0xff, 0xd2, 0x3f), Optional = true, Help = L.T("Bis hierhin darf moderiert werden – während des Intros zeigt Radiofrog einen großen Countdown") },
            new CueMark { Key = "fadeOut", Name = L.T("Ausblenden ab"), Short = "Fade Out", Color = Color.FromRgb(0x7c, 0xc4, 0xff), Optional = true, Help = L.T("Von hier bis Cue-Out leiser werden") },
            new CueMark { Key = "startNext", Name = "Start Next", Short = "Start Next", Color = Color.FromRgb(0xff, 0x6b, 0xd6), Optional = true, Auto = true, Help = L.T("Hier startet in der Automation der nächste Titel") },
            new CueMark { Key = "cueOut", Name = "Cue-Out", Short = "Cue Out", Color = Color.FromRgb(0xff, 0x5a, 0x5f), Auto = true, Help = L.T("Ende des Titels") },
        };
    }

    /// <summary>
    /// Zoombare Wellenform des Cue-Editors: Marker mit Fähnchen, Zeitleiste, Abspielkopf. Marker lassen sich ziehen,
    /// Klick setzt die Abspielposition, Mausrad zoomt (Umschalt+Rad blättert). Für Screenreader unsichtbar –
    /// die Zeitfelder und der Positionsregler im Editor sind der vollwertige Tastaturweg.
    /// </summary>
    public sealed class CueWave : FrameworkElement
    {
        public TrackDto Track;
        public byte[] Overview;
        public float[] Detail; public double DetailFrom, DetailSpan;
        public double From, Span = 1, CursorAt;
        public double? Play;
        double? _hover;
        string _drag;
        public Func<string, double> Get;
        public event Action<double> CursorSet, PlayFrom;
        public event Action<string, double, bool> MarkMoved;
        public event Action ViewChanged;

        const double RulerH = 24, Pad = 6;
        static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface Mono = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        public CueWave()
        {
            SnapsToDevicePixels = true;
            ClipToBounds = true;
            Focusable = false;
        }
        protected override AutomationPeer OnCreateAutomationPeer() => null;

        double Dur => Track != null && Track.Dur > 0 ? Track.Dur : 1;
        double X(double s) => (s - From) / Span * ActualWidth;
        double T(double x) => Math.Max(0, Math.Min(Dur, From + x / Math.Max(1, ActualWidth) * Span));
        bool Visible(string k) { var v = Get?.Invoke(k) ?? -1; return k == "cueIn" || k == "cueOut" || (v > 0 && v < Dur); }

        /// <summary>Sichtbaren Bereich setzen (wird auf die Titellänge begrenzt).</summary>
        public void SetView(double from, double span, bool notify = true)
        {
            span = Math.Max(Math.Min(1, Dur), Math.Min(Dur, span));
            from = Math.Max(0, Math.Min(Dur - span, from));
            if (Math.Abs(from - From) < 1e-6 && Math.Abs(span - Span) < 1e-6) return;
            From = from; Span = span;
            InvalidateVisual();
            if (notify) ViewChanged?.Invoke();
        }
        public void Zoom(double factor, double around)
        {
            var frac = Span > 0 ? (around - From) / Span : .5;
            var span = Span * factor;
            SetView(around - frac * span, span);
        }

        string MarkAt(double x)
        {
            string best = null; double bd = 7;
            foreach (var m in CueMark.All)
            {
                if (!Visible(m.Key)) continue;
                var d = Math.Abs(X(Get(m.Key)) - x);
                if (d < bd) { bd = d; best = m.Key; }
            }
            return best;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Track == null) return;
            var x = e.GetPosition(this).X;
            if (e.ClickCount == 2) { PlayFrom?.Invoke(T(x)); e.Handled = true; return; }
            _drag = MarkAt(x) ?? "";
            CaptureMouse();
            if (_drag == "") CursorSet?.Invoke(T(x));
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Track == null) return;
            var x = e.GetPosition(this).X;
            _hover = T(x);
            if (IsMouseCaptured && _drag != null)
            {
                if (_drag == "") CursorSet?.Invoke(T(x)); else MarkMoved?.Invoke(_drag, T(x), false);
            }
            Cursor = (IsMouseCaptured ? _drag != "" : MarkAt(x) != null) ? Cursors.SizeWE : Cursors.IBeam;
            InvalidateVisual();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (IsMouseCaptured)
            {
                if (!string.IsNullOrEmpty(_drag)) MarkMoved?.Invoke(_drag, T(e.GetPosition(this).X), true);
                ReleaseMouseCapture();
            }
            _drag = null;
        }
        protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Track == null) return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) SetView(From - Math.Sign(e.Delta) * Span * .15, Span);
            else Zoom(e.Delta > 0 ? 1 / 1.4 : 1.4, T(e.GetPosition(this).X));
            e.Handled = true;
        }

        FormattedText Text(string s, double size, Brush b, Typeface f = null) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f ?? Face, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        static Brush Solid(Color c, byte a = 255) { var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); b.Freeze(); return b; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            bool hc = SystemParameters.HighContrast;
            var bg = hc ? SystemColors.WindowBrush : Solid(Color.FromRgb(0x10, 0x15, 0x1c));
            var fg = hc ? SystemColors.WindowTextBrush : Solid(Color.FromRgb(0xe8, 0xec, 0xf1));
            var dim = hc ? SystemColors.GrayTextBrush : Solid(Color.FromRgb(0x8b, 0x95, 0xa3));
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, w, h), 10, 10);
            var t = Track;
            if (t == null || w <= 0 || h <= RulerH + 20) return;
            double top = Pad + 20, bottom = h - RulerH - 18, mid = (top + bottom) / 2, half = (bottom - top) / 2;

            // ── Wellenform (gespiegelt, je Pixelspalte) ──
            var g = new StreamGeometry();
            bool any = false;
            using (var c = g.Open())
            {
                bool detail = Detail != null && DetailFrom <= From + 1e-3 && DetailFrom + DetailSpan >= From + Span - 1e-3;
                for (int i = 0; i < (int)w; i++)
                {
                    double a = From + i / w * Span, b = From + (i + 1) / w * Span, v = 0;
                    if (detail)
                    {
                        int n = Detail.Length;
                        int i0 = (int)((a - DetailFrom) / DetailSpan * n), i1 = (int)Math.Ceiling((b - DetailFrom) / DetailSpan * n);
                        for (int k = Math.Max(0, i0); k < Math.Min(n, Math.Max(i0 + 1, i1)); k++) v = Math.Max(v, Math.Sqrt(Detail[k]));
                    }
                    else if (Overview != null && Overview.Length > 0)
                    {
                        int n = Overview.Length;
                        int i0 = (int)(a / Dur * n), i1 = (int)Math.Ceiling(b / Dur * n);
                        for (int k = Math.Max(0, i0); k < Math.Min(n, Math.Max(i0 + 1, i1)); k++) v = Math.Max(v, Overview[k] / 255.0);
                    }
                    else continue;
                    any = true;
                    double bh = Math.Max(.5, v * half);
                    c.BeginFigure(new Point(i, mid - bh), true, true);
                    c.LineTo(new Point(i + 1, mid - bh), false, false);
                    c.LineTo(new Point(i + 1, mid + bh), false, false);
                    c.LineTo(new Point(i, mid + bh), false, false);
                }
            }
            g.Freeze();
            Brush wave;
            if (hc) wave = SystemColors.WindowTextBrush;
            else
            {
                var lg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), MappingMode = BrushMappingMode.Absolute };
                lg.StartPoint = new Point(0, top); lg.EndPoint = new Point(0, bottom);
                lg.GradientStops.Add(new GradientStop(Color.FromRgb(0x1e, 0x9e, 0x5e), 0));
                lg.GradientStops.Add(new GradientStop(Color.FromRgb(0x6b, 0xf2, 0xa8), .5));
                lg.GradientStops.Add(new GradientStop(Color.FromRgb(0x1e, 0x9e, 0x5e), 1));
                lg.Freeze(); wave = lg;
            }
            if (any) dc.DrawGeometry(wave, null, g);
            else dc.DrawText(Text(L.T("Wellenform wird geladen …"), 13, dim), new Point(12, mid - 9));
            dc.DrawRectangle(Solid(Color.FromRgb(0xff, 0xff, 0xff), 0x22), null, new Rect(0, mid, w, 1));

            double cueIn = Get("cueIn"), cueOut = Get("cueOut"), intro = Get("intro"), fade = Get("fadeOut");
            // außerhalb von Cue-In/Cue-Out abdunkeln
            var shade = hc ? (Brush)Brushes.Transparent : Solid(Color.FromRgb(0x10, 0x15, 0x1c), 0xb4);
            if (X(cueIn) > 0) dc.DrawRectangle(shade, null, new Rect(0, top - 4, Math.Min(w, Math.Max(0, X(cueIn))), bottom - top + 8));
            if (X(cueOut) < w) dc.DrawRectangle(shade, null, new Rect(Math.Max(0, X(cueOut)), top - 4, Math.Max(0, w - Math.Max(0, X(cueOut))), bottom - top + 8));
            // Intro (Ramp): Band oben; Ausblenden: Hüllkurve nach unten
            if (intro > cueIn && intro < Dur)
            {
                var c = CueMark.All[1].Color;
                dc.DrawRectangle(Solid(c, 0x2a), null, new Rect(X(cueIn), top - 4, Math.Max(0, X(intro) - X(cueIn)), bottom - top + 8));
            }
            if (fade > 0 && fade < cueOut)
            {
                var c = CueMark.All[2].Color;
                var tri = new StreamGeometry();
                using (var k = tri.Open()) { k.BeginFigure(new Point(X(fade), top - 4), true, true); k.LineTo(new Point(X(cueOut), top - 4), false, false); k.LineTo(new Point(X(cueOut), mid), false, false); }
                tri.Freeze();
                dc.DrawGeometry(Solid(c, 0x30), null, tri);
                var tri2 = new StreamGeometry();
                using (var k = tri2.Open()) { k.BeginFigure(new Point(X(fade), bottom + 4), true, true); k.LineTo(new Point(X(cueOut), bottom + 4), false, false); k.LineTo(new Point(X(cueOut), mid), false, false); }
                tri2.Freeze();
                dc.DrawGeometry(Solid(c, 0x30), null, tri2);
                var pen = new Pen(Solid(c), 1.5); pen.Freeze();
                dc.DrawLine(pen, new Point(X(fade), top - 4), new Point(X(cueOut), mid));
                dc.DrawLine(pen, new Point(X(fade), bottom + 4), new Point(X(cueOut), mid));
            }

            // ── Marker: Linie, Fähnchen oben (Name), Zeit unten; Überlappungen weichen in weitere Reihen aus ──
            var flagRows = new List<List<(double, double)>> { new List<(double, double)>(), new List<(double, double)>(), new List<(double, double)>() };
            var timeRows = new List<List<(double, double)>> { new List<(double, double)>(), new List<(double, double)>(), new List<(double, double)>() };
            int Place(List<List<(double, double)>> rows, double a, double b)
            {
                for (int r = 0; r < rows.Count; r++)
                    if (!rows[r].Any(iv => a < iv.Item2 + 3 && b > iv.Item1 - 3)) { rows[r].Add((a, b)); return r; }
                rows[rows.Count - 1].Add((a, b)); return rows.Count - 1;
            }
            foreach (var m in CueMark.All)
                if (Visible(m.Key)) dc.DrawRectangle(hc ? SystemColors.HighlightBrush : Solid(m.Color), null, new Rect(Math.Round(X(Get(m.Key))) - 1, top - 4, 2, bottom - top + 8));
            foreach (var m in CueMark.All.OrderByDescending(m => m.Key == "cueIn" || m.Key == "cueOut").ThenBy(m => Get(m.Key)))
            {
                if (!Visible(m.Key)) continue;
                double x = Math.Round(X(Get(m.Key)));
                if (x < -1 || x > w + 1) continue;
                var col = hc ? SystemColors.HighlightBrush : Solid(m.Color);
                var name = Text(m.Short, 11.5, hc ? SystemColors.HighlightTextBrush : Solid(Color.FromRgb(0x10, 0x15, 0x1c)));
                double fw = name.Width + 12;
                bool leftSide = m.Key == "cueOut" || x + fw > w;
                double fx = leftSide ? x - fw : x;
                double fy = Pad + Place(flagRows, fx, fx + fw) * 20;
                dc.DrawRoundedRectangle(col, null, new Rect(fx, fy, fw, 18), 5, 5);
                dc.DrawText(name, new Point(fx + 6, fy + 1.5));
                var time = Text(Fmt.Ms(Get(m.Key)), 11, hc ? SystemColors.WindowTextBrush : Solid(m.Color), Mono);
                double tw = time.Width + 6, tx = leftSide || x + tw + 4 > w ? x - tw - 3 : x + 3;
                double ty = bottom - 12 - Place(timeRows, tx, tx + tw) * 17;
                dc.DrawRoundedRectangle(hc ? SystemColors.WindowBrush : Solid(Color.FromRgb(0x10, 0x15, 0x1c), 0xd0), null, new Rect(tx, ty, tw, 15), 3, 3);
                dc.DrawText(time, new Point(tx + 3, ty));
            }

            // ── Zeitleiste ──
            double rulerY = h - RulerH;
            dc.DrawRectangle(hc ? SystemColors.WindowBrush : Solid(Color.FromRgb(0x0a, 0x0e, 0x13)), null, new Rect(0, rulerY, w, RulerH));
            double[] steps = { .05, .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 };
            double step = steps.FirstOrDefault(s => s / Span * w >= 80); if (step <= 0) step = 600;
            var tick = new Pen(dim, 1); tick.Freeze();
            double minor = step / 5;
            for (double s = Math.Floor(From / minor) * minor; s <= From + Span + minor; s += minor)
            {
                double x = Math.Round(X(s)) + .5;
                bool major = Math.Abs(s / step - Math.Round(s / step)) < 1e-6;
                dc.DrawLine(tick, new Point(x, rulerY), new Point(x, rulerY + (major ? 8 : 4)));
                if (major)
                {
                    var lbl = Text(step < 1 ? Fmt.Ms(s).TrimEnd('0').TrimEnd('.') : Fmt.Time(s), 10.5, dim, Mono);
                    dc.DrawText(lbl, new Point(x + 3, rulerY + 7));
                }
            }

            // ── Abspielkopf, Cursor, Maus ──
            if (_hover.HasValue && !IsMouseCaptured)
            {
                double x = Math.Round(X(_hover.Value)) + .5;
                var hp = new Pen(Solid(Color.FromRgb(0xff, 0xff, 0xff), 0x55), 1); hp.Freeze();
                dc.DrawLine(hp, new Point(x, top - 4), new Point(x, rulerY));
                var ht = Text(Fmt.Ms(_hover.Value), 10.5, fg, Mono);
                double hx = Math.Min(w - ht.Width - 8, Math.Max(2, x - ht.Width / 2 - 3));
                dc.DrawRoundedRectangle(hc ? SystemColors.WindowBrush : Solid(Color.FromRgb(0x2a, 0x33, 0x40)), null, new Rect(hx, rulerY + 4, ht.Width + 6, 16), 4, 4);
                dc.DrawText(ht, new Point(hx + 3, rulerY + 5));
            }
            double cx = Math.Round(X(CursorAt));
            var cp = new Pen(fg, 1.5) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }; cp.Freeze();
            if (cx >= 0 && cx <= w) dc.DrawLine(cp, new Point(cx + .5, top - 4), new Point(cx + .5, rulerY));
            if (Play.HasValue)
            {
                double px = Math.Round(X(Play.Value));
                if (px >= 0 && px <= w)
                {
                    dc.DrawRectangle(fg, null, new Rect(px - 1, top - 4, 2, rulerY - top + 4));
                    var head = new StreamGeometry();
                    using (var k = head.Open()) { k.BeginFigure(new Point(px - 6, rulerY), true, true); k.LineTo(new Point(px + 6, rulerY), false, false); k.LineTo(new Point(px, rulerY - 7), false, false); }
                    head.Freeze(); dc.DrawGeometry(fg, null, head);
                }
            }
        }
    }

    /// <summary>
    /// Cue-Editor im Aufbau eines klassischen Sendesoftware-Editors, modern umgesetzt: große zoombare Wellenform,
    /// Transportleiste mit Zeitanzeigen, darunter je Cue-Punkt eine Zeile mit ◀ Zeit ▶, Springen, AUTO, SET, Entfernen, TEST.
    /// Alles ist per Tastatur und Screenreader bedienbar (die Wellenform selbst ist nur Anzeige).
    /// </summary>
    public sealed class CueEditor : Dlg
    {
        public static CueEditor Current;
        readonly NativeView _v;
        readonly PlItemDto _it;
        readonly TrackDto _t;
        readonly CueWave _wave;
        readonly ScrollBar _scroll;
        readonly Slider _pos;
        readonly TextBlock _posText, _lenText, _restText;
        readonly Button _play;
        readonly ToggleButton _follow;
        readonly Dictionary<string, TextBox> _boxes = new Dictionary<string, TextBox>();
        readonly Dictionary<string, Border> _rows = new Dictionary<string, Border>();
        readonly DispatcherTimer _detailTimer;
        TextBox _title, _artist, _album, _gain;
        ComboBox _type;
        string _active = "cueIn";
        double _cursor, _previewEnd;
        bool _playing, _paused, _cursorMovedSincePause, _syncPos;
        int _req;

        double Dur => _t.Dur > 0 ? _t.Dur : 1;
        double Get(string k) { switch (k) { case "cueIn": return _t.CueIn; case "intro": return _t.Intro; case "fadeOut": return _t.FadeOut; case "startNext": return _t.StartNext; default: return _t.CueOut; } }
        void SetV(string k, double v) { switch (k) { case "cueIn": _t.CueIn = v; break; case "intro": _t.Intro = v; break; case "fadeOut": _t.FadeOut = v; break; case "startNext": _t.StartNext = v; break; default: _t.CueOut = v; break; } }
        bool IsSet(string k) { var v = Get(k); return k == "cueIn" || k == "cueOut" || (k == "startNext" ? v > 0 && v < _t.CueOut - 1e-3 : v > 0); }
        string Show(string k) => IsSet(k) ? Fmt.Ms(Get(k)) : "";
        static CueMark M(string k) => CueMark.All.First(m => m.Key == k);
        /// <summary>Wo „SET“ hinsetzt: laufendes Vorhören dieses Titels, sonst der Cursor.</summary>
        double Here => _wave.Play ?? _cursor;

        CueEditor(NativeView v, PlItemDto it) : base(Window.GetWindow(v), L.T("Cue-Editor: ") + (string.IsNullOrEmpty(it.T.Artist) ? it.T.Title : it.T.Artist + " – " + it.T.Title), 1060)
        {
            _v = v; _it = it;
            var src = it.T;
            _t = new TrackDto { Path = src.Path, Title = src.Title, Artist = src.Artist, Album = src.Album, Type = src.Type, Dur = src.Dur, CueIn = src.CueIn, Intro = src.Intro, FadeOut = src.FadeOut, StartNext = src.StartNext, CueOut = src.CueOut, Gain = src.Gain, Lufs = src.Lufs, Norm = src.Norm };
            if (_t.CueOut <= 0 || _t.CueOut > Dur) _t.CueOut = Dur;
            if (_t.StartNext <= 0) _t.StartNext = _t.CueOut;
            _cursor = _t.CueIn;
            MinWidth = 820;
            Body.Margin = new Thickness(16, 4, 16, 8);

            var tabs = new TabControl { Margin = new Thickness(0, 0, 0, 4) };
            var cuePage = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            tabs.Items.Add(new TabItem { Header = L.T("Cue-Editor"), Content = cuePage });
            var infoPage = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            tabs.Items.Add(new TabItem { Header = L.T("Titelangaben"), Content = infoPage });
            Body.Children.Add(tabs);

            // ── Wellenform + Bildlauf ──
            _wave = new CueWave { Height = 250, Track = _t, Get = Get, Overview = v.Peaks(_t.Path) };
            _wave.SetView(0, Dur, false);
            _wave.CursorAt = _cursor;
            _wave.CursorSet += s => { SetCursor(s); if (_playing) Preview(s, null); };
            _wave.PlayFrom += s => { SetCursor(s); Preview(s, null); };
            _wave.MarkMoved += (k, s, final) => { Put(k, s, final ? M(k).Name + " " + Fmt.Ms(Clamp(k, s)) : null); };
            _wave.ViewChanged += ViewChanged;
            cuePage.Children.Add(_wave);
            _scroll = new ScrollBar { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 0), Minimum = 0, Focusable = false };
            AutomationProperties.SetName(_scroll, L.T("Wellenform blättern"));
            _scroll.Scroll += (_, __) => _wave.SetView(_scroll.Value, _wave.Span);
            cuePage.Children.Add(_scroll);

            // ── Transport ──
            var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
            Button Tb(SymbolRegular icon, string name, string tip, Action a, string keys = null)
            {
                var b = UiKit.IconBtn(icon, null, name, tip, a, keys);
                b.MinWidth = 44; b.MinHeight = 40; b.Margin = new Thickness(0, 0, 6, 0);
                return b;
            }
            bar.Children.Add(Tb(SymbolRegular.Previous24, L.T("Zum Cue-In"), L.T("Position auf Cue-In setzen"), () => { SetCursor(_t.CueIn); if (_playing) Preview(_t.CueIn, null); }, "Pos1"));
            _play = Tb(SymbolRegular.Play24, L.T("Abspielen"), L.T("Ab der Position vorhören bzw. pausieren – nur am Vorhörgerät"), PlayPause, "P");
            _play.SetResourceReference(Control.BackgroundProperty, "AccentFillColorDefaultBrush");
            _play.SetResourceReference(Control.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
            bar.Children.Add(_play);
            bar.Children.Add(Tb(SymbolRegular.Stop24, L.T("Vorhören stoppen"), L.T("Strg+Punkt"), PreviewStop, "Strg+."));
            bar.Children.Add(Tb(SymbolRegular.Next24, L.T("Ende vorhören"), L.T("Die letzten fünf Sekunden vor Cue-Out vorhören (Strg+Umschalt+Leertaste)"), PreviewEnd, "Strg+Umschalt+Leertaste"));
            foreach (var c in bar.Children.OfType<FrameworkElement>()) DockPanel.SetDock(c, Dock.Left);
            Border Display(string label, out TextBlock value, double width)
            {
                var sp = new StackPanel();
                var l = new TextBlock { Text = label, FontSize = 11 };
                l.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                value = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 20, FontWeight = FontWeights.SemiBold };
                sp.Children.Add(l); sp.Children.Add(value);
                var bd = new Border { Child = sp, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 3, 12, 4), Margin = new Thickness(6, 0, 0, 0), MinWidth = width };
                bd.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
                bd.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
                bd.BorderThickness = new Thickness(1);
                DockPanel.SetDock(bd, Dock.Left);
                return bd;
            }
            bar.Children.Add(Display(L.T("Position"), out _posText, 140));
            bar.Children.Add(Display(L.T("Rest bis Cue-Out"), out _restText, 140));
            bar.Children.Add(Display(L.T("Spielzeit"), out _lenText, 140));
            _follow = new ToggleButton { IsChecked = true, MinHeight = 40, MinWidth = 44, Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("Ansicht folgt dem Vorhören") };
            UiKit.SetIconText(_follow, SymbolRegular.ArrowSync24, null);
            AutomationProperties.SetName(_follow, L.T("Mitlaufen"));
            DockPanel.SetDock(_follow, Dock.Right); bar.Children.Add(_follow);
            var zIn = Tb(SymbolRegular.ZoomIn24, L.T("Vergrößern"), L.T("Hineinzoomen (Strg+Plus, Mausrad)"), () => _wave.Zoom(.5, ZoomCenter()), "Strg+Plus");
            var zOut = Tb(SymbolRegular.ZoomOut24, L.T("Verkleinern"), L.T("Herauszoomen (Strg+Minus)"), () => _wave.Zoom(2, ZoomCenter()), "Strg+Minus");
            var zFit = Tb(SymbolRegular.ZoomFit24, L.T("Ganzer Titel"), L.T("Den ganzen Titel zeigen (Strg+0)"), () => _wave.SetView(0, Dur), "Strg+0");
            foreach (var b in new[] { zIn, zOut, zFit }) { b.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }
            cuePage.Children.Add(bar);

            _pos = new Slider { Minimum = 0, Maximum = Dur, SmallChange = .1, LargeChange = 5, Margin = new Thickness(0, 10, 0, 2), IsMoveToPointEnabled = true };
            AutomationProperties.SetName(_pos, L.T("Abspielposition"));
            AutomationProperties.SetHelpText(_pos, L.T("Pfeiltasten: 0,1 Sekunden, Bild auf/ab: 5 Sekunden. SET in einer Cue-Zeile übernimmt diese Position."));
            _pos.ValueChanged += (_, e) => { if (_syncPos) return; SetCursor(e.NewValue, false); if (_playing && _posDebounce != null) { _posDebounce.Stop(); _posDebounce.Start(); } };
            cuePage.Children.Add(_pos);
            _posDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _posDebounce.Tick += (_, __) => { _posDebounce.Stop(); Preview(_cursor, null); };

            // ── Cue-Punkte ──
            var head = new TextBlock { Text = L.T("Cue-Punkte"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) };
            cuePage.Children.Add(head);
            foreach (var m in CueMark.All) cuePage.Children.Add(Row(m));
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0),
                Text = L.T("Marker in der Wellenform ziehen, klicken setzt die Position, Doppelklick spielt ab, Mausrad zoomt (Umschalt+Rad blättert). Tastatur: P spielt/pausiert, I setzt das Intro-Ende an der Vorhörposition, Strg+Leertaste hört ab dem gewählten Punkt vor, Strg+Punkt stoppt. Die Pfeilknöpfe verschieben um 0,1 s (Umschalt: 1 s, Strg: 0,01 s). Vorhören nur am Vorhörgerät.") };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            cuePage.Children.Add(hint);

            // ── Titelangaben ──
            _title = Field(L.T("_Titel"), new TextBox { Text = _t.Title ?? "" }, null, infoPage);
            _artist = Field(L.T("_Interpret"), new TextBox { Text = _t.Artist ?? "" }, null, infoPage);
            _album = Field("_Album", new TextBox { Text = _t.Album ?? "" }, L.T("Für die Albumprüfung bitte das ursprüngliche Album angeben."), infoPage);
            _type = Field(L.T("_Art"), new ComboBox(), null, infoPage);
            foreach (var kv in Fmt.Types) _type.Items.Add(new ComboBoxItem { Content = kv.Value, Tag = kv.Key });
            _type.SelectedIndex = Math.Max(0, Fmt.Types.Keys.ToList().IndexOf(_t.Type));
            _gain = Field(L.T("_Lautstärke-Korrektur (dB)"), new TextBox { Text = Fmt.Num(_t.Gain, "0.0").Replace("−", "-") }, L.T("Zwischen −20 und +12 dB."), infoPage);
            Hint((src.Lufs != null ? $"Lautheit: {Fmt.Num(src.Lufs.Value, "0.0")} LUFS" + (Math.Abs(src.Norm) > 0.05 ? L.F(" – wird um {0}{1} dB angeglichen", (src.Norm > 0 ? "+" : ""), Fmt.Num(src.Norm, "0.0")) : "") + ". " : L.T("Lautheit wird noch gemessen. "))
                + L.F("Länge der Datei: {0}. ", Fmt.Ms(Dur)) + L.T("Radiofrog merkt sich die Punkte für diese Datei. Datei: ") + _t.Path, infoPage);
            var re = UiKit.IconBtn(SymbolRegular.ArrowSync24, L.T("Neu analysieren"), L.T("Neu analysieren"), L.T("Cue-Punkte und Lautheit der Datei neu messen; der Editor wird geschlossen"), () => { _v.Send(new { type = "playlist.reanalyze", id = _it.Id }); _v.Toast(L.T("Wird neu analysiert …")); Close(); });
            re.HorizontalAlignment = HorizontalAlignment.Left; re.Margin = new Thickness(0, 8, 0, 0);
            infoPage.Children.Add(re);

            // ── Fußleiste ──
            var list = _v.Full?.Playlist.Where(x => x.T != null).ToList() ?? new List<PlItemDto>();
            int idx = list.FindIndex(x => x.Id == _it.Id);
            var prev = idx > 0 ? list[idx - 1] : null; var next = idx >= 0 && idx < list.Count - 1 ? list[idx + 1] : null;
            var bp = FootBtn(L.T("Vorheriger Titel"), () => SaveAndOpen(prev), left: true);
            AutomationProperties.SetName(bp, L.T("Speichern und vorherigen Titel bearbeiten")); AutomationProperties.SetAcceleratorKey(bp, L.T("Strg+Bild auf")); bp.IsEnabled = prev != null;
            var bn = FootBtn(L.T("Nächster Titel"), () => SaveAndOpen(next), left: true);
            AutomationProperties.SetName(bn, L.T("Speichern und nächsten Titel bearbeiten")); AutomationProperties.SetAcceleratorKey(bn, L.T("Strg+Bild ab")); bn.IsEnabled = next != null;
            FootBtn(L.T("Abbrechen"), Close, cancel: true);
            FootBtn("OK", () => { if (Save()) Close(); }, primary: true);

            _detailTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _detailTimer.Tick += (_, __) => { _detailTimer.Stop(); RequestDetail(); };
            SizeChanged += (_, __) => ViewChanged();

            PreviewKeyDown += (_, e) => Keys(e, prev, next);
            Loaded += (_, __) =>
            {
                if (!_v.AutoCues.ContainsKey(_t.Path)) _v.Send(new { type = "wave", path = _t.Path });
                Redraw(); ViewChanged(); _play.Focus();
            };
            Closed += (_, __) => { _detailTimer.Stop(); _posDebounce.Stop(); _v.Send(new { type = "preview.stop" }); if (Current == this) Current = null; };
            Current = this;
        }
        readonly DispatcherTimer _posDebounce;

        Border Row(CueMark m)
        {
            var k = m.Key;
            var g = new Grid();
            foreach (var w in new[] { 8.0, 190, -1, 52, 108, 108, 52, 112 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            var sw = new Border { Width = 8, CornerRadius = new CornerRadius(4), Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(m.Color), Margin = new Thickness(0, 2, 0, 2) };
            g.Children.Add(sw);
            var name = new TextBlock { Text = m.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), ToolTip = m.Help };
            Grid.SetColumn(name, 1); g.Children.Add(name);

            // ◀ Zeit ▶
            var mid = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            double Step() => (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1 : (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? .01 : .1;
            var left = Small(SymbolRegular.ChevronLeft20, null, m.Name + L.T(": früher"), () => Nudge(k, -Step()), L.T("0,1 s früher (Umschalt: 1 s, Strg: 0,01 s)"));
            var right = Small(SymbolRegular.ChevronRight20, null, m.Name + L.T(": später"), () => Nudge(k, Step()), L.T("0,1 s später (Umschalt: 1 s, Strg: 0,01 s)"));
            DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right);
            var tb = new TextBox { Text = Show(k), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 16, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), MinWidth = 120 };
            AutomationProperties.SetName(tb, m.Name + L.T(" (Zeit)"));
            AutomationProperties.SetHelpText(tb, m.Help + (m.Optional ? L.T(". Leer = nicht gesetzt. Entf bei markiertem Text entfernt den Punkt.") : ". ") + L.T(" Format Minuten:Sekunden, z. B. 0:12.5. Pfeil hoch/runter: 0,1 s."));
            tb.GotKeyboardFocus += (_, __) => Activate(k);
            tb.LostFocus += (_, __) => ApplyBox(k, tb, false);
            tb.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) ApplyBox(k, tb);
                else if ((e.Key == Key.Up || e.Key == Key.Down) && Keyboard.Modifiers != ModifierKeys.Alt)
                {
                    if (!ApplyBox(k, tb)) return;
                    double s = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1 : (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? .01 : .1;
                    Nudge(k, e.Key == Key.Up ? s : -s); tb.SelectAll(); e.Handled = true;
                }
                else if (e.Key == Key.Delete && m.Optional && tb.Text.Length > 0 && tb.SelectionLength == tb.Text.Length) { Clear(k); tb.SelectAll(); e.Handled = true; }
            };
            _boxes[k] = tb;
            mid.Children.Add(left); mid.Children.Add(right); mid.Children.Add(tb);
            Grid.SetColumn(mid, 2); g.Children.Add(mid);

            int col = 3;
            void Add(FrameworkElement e) { if (e != null) { Grid.SetColumn(e, col); g.Children.Add(e); } col++; }
            Add(Small(SymbolRegular.ArrowStepIn20, null, m.Name + L.T(": hinspringen"), () => { if (!IsSet(k)) { _v.Say(m.Name + L.T(" ist nicht gesetzt.")); return; } SetCursor(Get(k)); EnsureVisible(Get(k)); if (_playing) Preview(Get(k), null); }, L.T("Position auf diesen Punkt setzen")));
            Add(m.Auto ? Wide(SymbolRegular.Sparkle20, "AUTO", m.Name + L.T(": automatisch erkennen"), L.T("Wert aus der Pegelanalyse übernehmen"), () => AutoSet(k)) : null);
            var set = Wide(SymbolRegular.Target20, "SET", m.Name + L.T(": auf Abspielposition setzen"), L.T("Auf die aktuelle Vorhör- bzw. Cursorposition setzen"), () => Put(k, Here, m.Name + L.T(" gesetzt: ") + Fmt.Ms(Clamp(k, Here))));
            Add(set);
            Add(Small(SymbolRegular.Dismiss20, null, m.Optional ? m.Name + L.T(": entfernen") : m.Name + L.T(": zurücksetzen"), () => Clear(k), m.Optional ? L.T("Punkt entfernen") : (k == "cueIn" ? L.T("Auf den Dateianfang zurücksetzen") : L.T("Auf das Dateiende zurücksetzen"))));
            Add(Wide(SymbolRegular.Headphones20, "TEST", m.Name + L.T(": vorhören"), TestTip(k), () => Test(k)));

            var row = new Border { Child = g, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1) };
            row.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            row.PreviewMouseDown += (_, __) => Activate(k);
            row.GotKeyboardFocus += (_, __) => Activate(k);
            _rows[k] = row;
            return row;
        }

        Button Small(SymbolRegular icon, string text, string name, Action a, string tip = null)
        {
            var b = UiKit.IconBtn(icon, text, name, tip ?? name, a);
            b.MinWidth = 40; b.MinHeight = 36; b.Margin = new Thickness(4, 0, 4, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }
        Button Wide(SymbolRegular icon, string text, string name, string tip, Action a)
        {
            var b = UiKit.IconBtn(icon, text, name, tip, a);
            b.MinHeight = 36; b.Margin = new Thickness(4, 0, 4, 0); b.FontWeight = FontWeights.SemiBold; b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        static string TestTip(string k)
        {
            switch (k)
            {
                case "cueIn": return L.T("Ab Cue-In vorhören");
                case "intro": return L.T("Fünf Sekunden vor bis zwei Sekunden nach dem Intro-Ende (Strg+Alt+Leertaste)");
                case "fadeOut": return L.T("Ab zwei Sekunden vor dem Ausblenden bis Cue-Out");
                case "startNext": return L.T("Fünf Sekunden vor Start Next bis Cue-Out");
                default: return L.T("Die letzten fünf Sekunden vor Cue-Out");
            }
        }

        void Activate(string k)
        {
            if (_active == k) return;
            _active = k;
            foreach (var kv in _rows)
            {
                if (kv.Key == k) { kv.Value.BorderBrush = SystemParameters.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(M(k).Color); kv.Value.BorderThickness = new Thickness(1.5); }
                else { kv.Value.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); kv.Value.BorderThickness = new Thickness(1); }
            }
        }

        double Clamp(string k, double s)
        {
            s = Math.Max(0, Math.Min(Dur, s));
            switch (k)
            {
                case "cueIn": return Math.Min(s, _t.CueOut - .1);
                case "cueOut": return Math.Max(s, _t.CueIn + .1);
                default: return Math.Max(_t.CueIn, Math.Min(_t.CueOut, s));
            }
        }

        /// <summary>Punkt setzen; <paramref name="say"/> wird angesagt (null = still, z. B. beim Ziehen).</summary>
        void Put(string k, double s, string say)
        {
            var old = _t.CueOut;
            SetV(k, Clamp(k, s));
            // Start Next hängt am Cue-Out, solange es nicht eigens gesetzt ist
            if (k == "cueOut" && _t.StartNext >= old - 1e-3) _t.StartNext = _t.CueOut;
            if (_t.StartNext > _t.CueOut) _t.StartNext = _t.CueOut;
            Activate(k);
            Redraw();
            if (say != null) _v.Say(say);
        }

        void Nudge(string k, double d)
        {
            var baseV = IsSet(k) ? Get(k) : Here;
            Put(k, baseV + d, M(k).Name + " " + Fmt.Ms(Clamp(k, baseV + d)));
        }

        void Clear(string k)
        {
            switch (k)
            {
                case "cueIn": _t.CueIn = 0; break;
                case "cueOut": var was = _t.CueOut; _t.CueOut = Dur; if (_t.StartNext >= was - 1e-3) _t.StartNext = Dur; break;
                case "startNext": _t.StartNext = _t.CueOut; break;
                default: SetV(k, -1); break;
            }
            Redraw();
            _v.Say(M(k).Optional ? M(k).Name + L.T(" entfernt.") : M(k).Name + " " + Fmt.Ms(Get(k)));
        }

        void AutoSet(string k)
        {
            if (!_v.AutoCues.TryGetValue(_t.Path, out var a)) { _v.Send(new { type = "wave", path = _t.Path }); _v.Say(L.T("Analyse noch nicht fertig – bitte gleich noch einmal.")); return; }
            double s = k == "cueIn" ? a[0] : k == "cueOut" ? a[1] : a[2];
            Put(k, s, M(k).Name + L.T(" automatisch: ") + Fmt.Ms(Clamp(k, s)));
        }

        void SetCursor(double s, bool slider = true)
        {
            _cursor = Math.Max(0, Math.Min(Dur, s));
            _cursorMovedSincePause = true;
            _wave.CursorAt = _cursor;
            if (slider) { _syncPos = true; _pos.Value = _cursor; _syncPos = false; }
            UpdateDisplays();
            _wave.InvalidateVisual();
        }

        double ZoomCenter() => _wave.Play.HasValue && _wave.Play >= _wave.From && _wave.Play <= _wave.From + _wave.Span ? _wave.Play.Value
            : _cursor >= _wave.From && _cursor <= _wave.From + _wave.Span ? _cursor : _wave.From + _wave.Span / 2;

        void EnsureVisible(double s)
        {
            if (s < _wave.From || s > _wave.From + _wave.Span) _wave.SetView(s - _wave.Span * .2, _wave.Span);
        }

        void ViewChanged()
        {
            _scroll.Maximum = Math.Max(0, Dur - _wave.Span);
            _scroll.ViewportSize = _wave.Span;
            _scroll.LargeChange = _wave.Span * .9; _scroll.SmallChange = _wave.Span * .1;
            _scroll.Value = _wave.From;
            _scroll.Visibility = _wave.Span < Dur - 1e-3 ? Visibility.Visible : Visibility.Hidden;
            _detailTimer?.Stop(); _detailTimer?.Start();
        }

        void RequestDetail()
        {
            if (_wave.Span > 110 || _wave.ActualWidth <= 0) { _wave.Detail = null; _wave.InvalidateVisual(); return; }
            if (_wave.Detail != null && _wave.DetailFrom <= _wave.From && _wave.DetailFrom + _wave.DetailSpan >= _wave.From + _wave.Span && _wave.DetailSpan <= _wave.Span * 2.2) return;
            double seconds = Math.Min(120, _wave.Span * 1.6), from = Math.Max(0, _wave.From - (seconds - _wave.Span) / 2);
            seconds = Math.Min(seconds, Math.Max(1, Dur - from));
            int bins = (int)Math.Min(1600, Math.Max(200, _wave.ActualWidth * seconds / _wave.Span));
            _v.Send(new { type = "cue.wave", req = (++_req).ToString(), path = _t.Path, from, seconds, bins });
        }

        public void OnDetail(JObject m)
        {
            if ((string)m["req"] != _req.ToString() || m["peaks"] == null) return;
            _wave.Detail = m["peaks"].ToObject<float[]>();
            _wave.DetailFrom = (double?)m["from"] ?? 0; _wave.DetailSpan = (double?)m["seconds"] ?? 1;
            _wave.InvalidateVisual();
        }

        // ── Vorhören (nur Vorhörgerät) ──
        void Preview(double from, double? end)
        {
            _previewEnd = end ?? _t.CueOut;
            _paused = false; _cursorMovedSincePause = false;
            _v.Send(end.HasValue ? (object)new { type = "preview.start", id = _it.Id, seconds = Math.Max(0, from), end = end.Value } : new { type = "preview.start", id = _it.Id, seconds = Math.Max(0, from), end = _t.CueOut });
        }
        void PlayPause()
        {
            if (_playing) { _v.Send(new { type = "preview.pause", paused = true }); return; }
            if (_paused && !_cursorMovedSincePause && _wave.Play.HasValue) { _v.Send(new { type = "preview.pause", paused = false }); return; }
            Preview(_cursor, null);
        }
        void PreviewStop() => _v.Send(new { type = "preview.stop" });
        void PreviewEnd() { if (ApplyAll()) Preview(Math.Max(_t.CueIn, _t.CueOut - 5), _t.CueOut); }
        void Test(string k)
        {
            if (!ApplyAll()) return;
            Activate(k);
            switch (k)
            {
                case "cueIn": Preview(_t.CueIn, null); break;
                case "intro":
                    if (!IsSet("intro")) { _v.Say(L.T("Bitte zuerst Ramp / Intro-Ende setzen.")); _boxes["intro"].Focus(); return; }
                    Preview(Math.Max(_t.CueIn, _t.Intro - 5), Math.Min(_t.CueOut, _t.Intro + 2)); break;
                case "fadeOut":
                    if (!IsSet("fadeOut")) { _v.Say(L.T("Ausblenden ist nicht gesetzt.")); return; }
                    Preview(Math.Max(_t.CueIn, _t.FadeOut - 2), _t.CueOut); break;
                case "startNext": Preview(Math.Max(_t.CueIn, _t.StartNext - 5), _t.CueOut); break;
                default: PreviewEnd(); break;
            }
        }
        void MarkIntro()
        {
            var position = (Owner as MainWindow)?.EditorPreviewPosition(_t.Path);
            if (!position.HasValue) { _v.Say(L.T("Bitte zuerst mit P am Vorhörgerät starten."), true); return; }
            Put("intro", position.Value, L.F("Gesangseinsatz bei {0} gesetzt. Zum Übernehmen OK wählen.", Fmt.Ms(Clamp("intro", position.Value))));
        }

        public void PreviewPosition(PreviewTick state)
        {
            bool mine = state != null && state.Active && state.Path == _t.Path;
            double? p = mine ? (double?)state.Pos : null;
            bool playing = mine && !state.Paused && state.Pos < _previewEnd - .06;
            _paused = mine && state.Paused;
            if (playing != _playing)
            {
                _playing = playing;
                UiKit.SetIconText(_play, playing ? SymbolRegular.Pause24 : SymbolRegular.Play24, null);
                UiKit.Name(_play, playing ? L.T("Pause") : L.T("Abspielen"));
            }
            if (Nullable.Equals(p, _wave.Play)) return;
            _wave.Play = p;
            if (p.HasValue)
            {
                if (playing) { _cursor = p.Value; _wave.CursorAt = p.Value; _syncPos = true; _pos.Value = p.Value; _syncPos = false; }
                if (playing && _follow.IsChecked == true && (p.Value < _wave.From || p.Value > _wave.From + _wave.Span * .92)) _wave.SetView(p.Value - _wave.Span * .1, _wave.Span);
            }
            UpdateDisplays();
            _wave.InvalidateVisual();
        }

        void UpdateDisplays()
        {
            var at = _wave.Play ?? _cursor;
            UiKit.Text(_posText, Fmt.Ms(at));
            UiKit.Text(_restText, at <= _t.CueOut ? "−" + Fmt.Ms(_t.CueOut - at) : "+" + Fmt.Ms(at - _t.CueOut));
            UiKit.Text(_lenText, Fmt.Ms(Math.Max(0, _t.CueOut - _t.CueIn)));
        }

        public void Redraw()
        {
            if (_wave.Overview == null) _wave.Overview = _v.Peaks(_t.Path);
            foreach (var m in CueMark.All)
            {
                var tb = _boxes[m.Key];
                if (!tb.IsKeyboardFocused) { var s = Show(m.Key); if (tb.Text != s) tb.Text = s; }
            }
            UpdateDisplays();
            _wave.InvalidateVisual();
        }

        bool ApplyAll() { foreach (var kv in _boxes) if (!ApplyBox(kv.Key, kv.Value)) return false; return true; }

        bool ApplyBox(string k, TextBox tb, bool returnFocus = true)
        {
            var v = Fmt.ParseTime(tb.Text);
            if ((!string.IsNullOrWhiteSpace(tb.Text) && !v.HasValue) || (v.HasValue && (double.IsNaN(v.Value) || v.Value < 0 || v.Value > Dur + 0.05)))
            {
                bool newlyInvalid = AutomationProperties.GetItemStatus(tb) != L.T("ungültig");
                AutomationProperties.SetItemStatus(tb, L.T("ungültig"));
                tb.SetResourceReference(Control.BorderBrushProperty, "Rl.OnAir");
                if (newlyInvalid) _v.Say(L.T("Ungültige Zeit bei ") + M(k).Name + L.T(". Bitte eine Zeit innerhalb der Titellänge eingeben oder Escape zum Abbrechen drücken."), true);
                if (returnFocus && !tb.IsKeyboardFocused) tb.Focus();
                return false;
            }
            AutomationProperties.SetItemStatus(tb, "");
            tb.ClearValue(Control.BorderBrushProperty);
            if (!v.HasValue) { if (IsSet(k) && M(k).Optional) Clear(k); else if (!M(k).Optional) { tb.Text = Show(k); } return true; }
            if (Show(k) != Fmt.Ms(v.Value)) { var old = _t.CueOut; SetV(k, Clamp(k, v.Value)); if (k == "cueOut" && _t.StartNext >= old - 1e-3) _t.StartNext = _t.CueOut; if (_t.StartNext > _t.CueOut) _t.StartNext = _t.CueOut; }
            Redraw();
            return true;
        }

        bool Save()
        {
            if (!ApplyAll()) { (_boxes.Values.FirstOrDefault(b => AutomationProperties.GetItemStatus(b) == L.T("ungültig")))?.Focus(); return false; }
            double g = double.TryParse(_gain.Text.Replace("−", "-").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
            _v.Send(new
            {
                type = "playlist.edit", id = _it.Id,
                t = new { title = _title.Text, artist = _artist.Text, album = _album.Text, type = (string)((ComboBoxItem)_type.SelectedItem)?.Tag ?? "music", gain = Math.Max(-20, Math.Min(12, g)), cueIn = _t.CueIn, intro = IsSet("intro") ? _t.Intro : -1, fadeOut = IsSet("fadeOut") ? _t.FadeOut : -1, startNext = _t.StartNext, cueOut = _t.CueOut },
            });
            return true;
        }

        void SaveAndOpen(PlItemDto other)
        {
            if (other == null || !Save()) return;
            Close();
            var v = _v;
            v.Dispatcher.BeginInvoke(new Action(() => Show(v, other)), DispatcherPriority.Background);
        }

        void Keys(KeyEventArgs e, PlItemDto prev, PlItemDto next)
        {
            var mods = Keyboard.Modifiers;
            bool text = Keyboard.FocusedElement is TextBoxBase || (Keyboard.FocusedElement is ComboBox cb && cb.IsEditable);
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (mods == ModifierKeys.None && !text && (key == Key.P || key == Key.I))
            {
                e.Handled = true;
                if (!e.IsRepeat) { if (key == Key.P) PlayPause(); else MarkIntro(); }
                return;
            }
            if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.I) { e.Handled = true; if (!e.IsRepeat) MarkIntro(); return; }
            if ((mods & ModifierKeys.Control) == 0) return;
            if (key == Key.Space)
            {
                e.Handled = true;
                if ((mods & ModifierKeys.Alt) != 0) Test("intro");
                else if ((mods & ModifierKeys.Shift) != 0) PreviewEnd();
                else if (ApplyAll()) { if (IsSet(_active)) Preview(Get(_active), null); else _v.Say(M(_active).Name + L.T(" ist nicht gesetzt.")); }
            }
            else if (key == Key.OemPeriod) { e.Handled = true; PreviewStop(); }
            else if (key == Key.OemPlus || key == Key.Add) { e.Handled = true; _wave.Zoom(.5, ZoomCenter()); }
            else if (key == Key.OemMinus || key == Key.Subtract) { e.Handled = true; _wave.Zoom(2, ZoomCenter()); }
            else if ((key == Key.D0 || key == Key.NumPad0) && !text) { e.Handled = true; _wave.SetView(0, Dur); }
            else if (key == Key.PageUp && mods == ModifierKeys.Control) { e.Handled = true; SaveAndOpen(prev); }
            else if (key == Key.PageDown && mods == ModifierKeys.Control) { e.Handled = true; SaveAndOpen(next); }
        }

        public static void Show(NativeView v, PlItemDto it) { if (it?.T != null) new CueEditor(v, it).ShowDialog(); }
    }
}
