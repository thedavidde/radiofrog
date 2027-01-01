using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using L = global::Radiofrog.Core.L;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Zeitleiste: ein Streifen je Baustein, Wellenform mit Cue In, F (Blende) und Cue Out,
    /// Zeitachse unten. Ziehen verschiebt (mit Einrasten an Nachbarn), die Ränder kürzen, die Griffe oben blenden.
    /// Nur Ansicht und Maus: alle Schritte gibt es auch über Liste, Felder und Tasten im Dialog.
    /// </summary>
    public sealed class StudioTimeline : FrameworkElement
    {
        public sealed class Clip
        {
            public string Id, Path, Title;
            public double Start, End, CueIn, CueOut, Duration, FadeIn, FadeOut;
        }
        const double TitleH = 22, LaneH = 96, RulerH = 28;
        public static readonly Dictionary<string, byte[]> Waves = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public List<Clip> Clips = new List<Clip>();
        public int Sel;
        public double Pps = 12, CursorT, Play = -1;
        public bool Fitted;
        public event Action<int> Picked;
        public event Action CursorMoved;
        public event Action<string, object> Edit;      // Op, anonymes Objekt mit Feldern
        sealed class Drag { public int Idx; public string Zone; public double X; public Clip Orig; public Clip Cur; }
        Drag _drag; double? _snapAt;

        public StudioTimeline() { Focusable = true; ClipToBounds = true; }

        public double Total => Math.Max(10, Clips.Count == 0 ? 0 : Clips.Max(c => c.End));
        public void UpdateSize() { Width = Total * Pps + 120; Height = TitleH + Math.Max(1, Clips.Count) * LaneH + RulerH; InvalidateVisual(); }
        public void Fit(double width) { Pps = Math.Max(2, (width - 100) / Total); UpdateSize(); }
        public void Zoom(double f) { Pps = Math.Max(1, Math.Min(400, Pps * f)); UpdateSize(); }

        Clip Shown(int i) => _drag != null && _drag.Idx == i ? _drag.Cur : Clips[i];

        static Brush B(byte r, byte g, byte b, byte a = 255) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }
        static readonly Brush Bg = B(0x1b, 0x24, 0x30), LaneBg = B(0x1f, 0x2b, 0x3b), Black = B(0, 0, 0), White = B(255, 255, 255), WaveG = B(0x2f, 0xb3, 0x6d), CueG = B(0x26, 0xe8, 0x4a), CueR = B(0xff, 0x2b, 0x2b), Fblue = B(0x8c, 0xbf, 0xff), Shade = B(0, 0, 0, 115), SelB = B(0xff, 0xd9, 0x33), Edge = B(0xe6, 0xed, 0xf5);
        static readonly Typeface Tf = new Typeface("Segoe UI"), TfB = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        FormattedText Txt(string s, double size, Brush b, bool bold = false) =>
            new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? TfB : Tf, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        public static string Hms(double t)
        {
            t = Math.Max(0, t); int m = (int)(t / 60); double s = t - m * 60; int h = m / 60; m %= 60;
            return h > 0 ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00.000}", h, m, s) : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00.000}", m, s);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight; int n = Clips.Count;
            dc.DrawRectangle(Bg, null, new Rect(0, 0, W, H));
            dc.DrawRectangle(Black, null, new Rect(0, 0, W, TitleH));
            for (int i = 0; i < n; i++)
            {
                var it = Shown(i); double x0 = it.Start * Pps, x1 = it.End * Pps, y = TitleH + i * LaneH;
                dc.DrawLine(new Pen(Black, 1), new Point(0, y + LaneH - .5), new Point(W, y + LaneH - .5));
                dc.PushClip(new RectangleGeometry(new Rect(x0, 0, Math.Max(0, x1 - x0), TitleH)));
                dc.DrawText(Txt(it.Title, 12, White), new Point(x0 + 4, 3));
                dc.Pop();
                DrawClip(dc, i, it, x0, x1, y);
            }
            double ry = TitleH + Math.Max(1, n) * LaneH;
            dc.DrawRectangle(Black, null, new Rect(0, ry, W, RulerH));
            double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 };
            double step = steps.FirstOrDefault(s => s * Pps >= 70); if (step == 0) step = 3600;
            for (double t = 0; t * Pps < W; t += step)
            {
                double x = t * Pps;
                dc.DrawLine(new Pen(Edge, 1), new Point(x + .5, ry), new Point(x + .5, ry + 6));
                dc.DrawText(Txt(((int)t / 60) + ":" + ((int)t % 60).ToString("00"), 11, Edge), new Point(x + 3, ry + 8));
            }
            if (_snapAt.HasValue) dc.DrawLine(new Pen(B(255, 230, 50), 1.5), new Point(_snapAt.Value * Pps, TitleH), new Point(_snapAt.Value * Pps, ry));
            dc.DrawLine(new Pen(B(100, 204, 255), 1), new Point(CursorT * Pps + .5, TitleH), new Point(CursorT * Pps + .5, ry));
            if (Play >= 0) dc.DrawLine(new Pen(B(255, 80, 80), 2), new Point(Play * Pps, 0), new Point(Play * Pps, ry));
        }

        void DrawClip(DrawingContext dc, int i, Clip it, double x0, double x1, double y)
        {
            double w = Math.Max(2, x1 - x0), h = LaneH; bool sel = i == Sel;
            dc.DrawRectangle(LaneBg, null, new Rect(x0, y + 1, w, h - 2));
            double mid = y + h / 2, half = h / 2 - 8;
            if (Waves.TryGetValue(it.Path ?? "", out var pk) && pk.Length > 0 && it.Duration > 0)
            {
                var top = new List<Point>(); int stp = Math.Max(1, (int)(w / 600));
                for (double px = 0; px <= w; px += stp)
                {
                    double t = it.CueIn + px / Pps; int k = Math.Min(pk.Length - 1, Math.Max(0, (int)(t / it.Duration * pk.Length)));
                    top.Add(new Point(x0 + px, pk[k] / 255.0));
                }
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(x0, mid), true, true);
                    foreach (var p in top) c.LineTo(new Point(p.X, mid - p.Y * half), true, false);
                    for (int k = top.Count - 1; k >= 0; k--) c.LineTo(new Point(top[k].X, mid + top[k].Y * half), true, false);
                }
                g.Freeze(); dc.DrawGeometry(WaveG, null, g);
            }
            else dc.DrawRectangle(B(0x2f, 0xb3, 0x6d, 90), null, new Rect(x0, mid - 1, w, 2));
            double fi = it.FadeIn * Pps, fo = it.FadeOut * Pps;
            if (fi > 1) DrawTri(dc, new Point(x0, y + 1), new Point(x0 + fi, y + 1), new Point(x0, y + h - 1));
            if (fo > 1) DrawTri(dc, new Point(x0 + w, y + 1), new Point(x0 + w - fo, y + 1), new Point(x0 + w, y + h - 1));
            dc.DrawRectangle(null, new Pen(sel ? SelB : Edge, sel ? 2 : 1), new Rect(x0 + .5, y + 1.5, Math.Max(1, w - 1), h - 3));
            if (w > 90)
            {
                dc.DrawText(Txt("Cue In", 12, CueG, true), new Point(x0 + 4, y + 3));
                dc.DrawText(Txt(Hms(it.CueIn), 12, CueG, true), new Point(x0 + 4, y + h - 20));
                var co = Txt(Hms(it.CueOut), 12, CueR, true); dc.DrawText(co, new Point(x0 + w - co.Width - 4, y + h - 20));
                dc.DrawText(Txt("Cue Out", 12, CueR, true), new Point(x0 + w - 58, y + 3));
                dc.DrawText(Txt("F", 12, Fblue, true), new Point(x0 + w - 72, y + 3));
            }
            dc.DrawRectangle(Fblue, null, new Rect(x0 + fi - 4, y + 3, 8, 8));
            dc.DrawRectangle(Fblue, null, new Rect(x0 + w - fo - 4, y + 3, 8, 8));
            dc.DrawRectangle(CueR, null, new Rect(x0 + w - 2, y + 1, 2, h - 2));
        }

        static void DrawTri(DrawingContext dc, Point a, Point b, Point c)
        {
            var g = new StreamGeometry(); using (var k = g.Open()) { k.BeginFigure(a, true, true); k.LineTo(b, true, false); k.LineTo(c, true, false); }
            g.Freeze(); dc.DrawGeometry(Shade, null, g);
        }

        (int, string) Hit(Point p)
        {
            int i = (int)Math.Floor((p.Y - TitleH) / LaneH);
            if (i < 0 || i >= Clips.Count) return (-1, null);
            var it = Shown(i); double x0 = it.Start * Pps, x1 = it.End * Pps, ly = TitleH + i * LaneH;
            if (p.X < x0 - 4 || p.X > x1 + 4) return (i, "empty");
            if (Math.Abs(p.X - (x0 + it.FadeIn * Pps)) <= 7 && Math.Abs(p.Y - (ly + 7)) <= 7) return (i, "fadein");
            if (Math.Abs(p.X - (x1 - it.FadeOut * Pps)) <= 7 && Math.Abs(p.Y - (ly + 7)) <= 7) return (i, "fadeout");
            if (p.X - x0 <= 7) return (i, "trimin");
            if (x1 - p.X <= 7) return (i, "trimout");
            return (i, "move");
        }

        static Clip Copy(Clip c) => (Clip)new Clip { Id = c.Id, Path = c.Path, Title = c.Title, Start = c.Start, End = c.End, CueIn = c.CueIn, CueOut = c.CueOut, Duration = c.Duration, FadeIn = c.FadeIn, FadeOut = c.FadeOut };

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus(); var p = e.GetPosition(this); var (i, zone) = Hit(p);
            if (i < 0 || zone == "empty")
            {
                CursorT = Math.Max(0, p.X / Pps); if (i >= 0) Picked?.Invoke(i);
                CursorMoved?.Invoke(); InvalidateVisual(); return;
            }
            Picked?.Invoke(i);
            _drag = new Drag { Idx = i, Zone = zone, X = p.X, Orig = Copy(Clips[i]), Cur = Copy(Clips[i]) };
            CaptureMouse(); e.Handled = true;
        }

        (double, double?) Snap(int idx, double start, double length)
        {
            double tol = 10 / Pps; var cands = new List<double> { 0 };
            for (int j = 0; j < Clips.Count; j++) if (j != idx) { cands.Add(Clips[j].Start); cands.Add(Clips[j].End); }
            double best = start, bd = tol; double? hit = null;
            foreach (var c in cands) foreach (var off in new[] { 0.0, length }) { double d = Math.Abs(start + off - c); if (d < bd) { bd = d; best = c - off; hit = c; } }
            return (Math.Max(0, best), hit);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_drag == null)
            {
                var (_, zone) = Hit(p);
                base.Cursor = zone == "trimin" ? Cursors.SizeWE : zone == "trimout" ? Cursors.SizeWE : zone == "fadein" || zone == "fadeout" ? Cursors.SizeWE : zone == "move" ? Cursors.Hand : Cursors.Arrow;
                return;
            }
            var o = _drag.Orig; double dt = (p.X - _drag.X) / Pps; var c = _drag.Cur;
            switch (_drag.Zone)
            {
                case "move": { double len = o.End - o.Start; var (st, hit) = Snap(_drag.Idx, o.Start + dt, len); _snapAt = hit; c.Start = st; c.End = st + len; break; }
                case "trimin": { double ci = Math.Min(Math.Max(0, o.CueIn + dt), o.CueOut - .2); c.CueIn = ci; c.Start = o.Start + (ci - o.CueIn); break; }
                case "trimout": { double co = Math.Max(o.CueIn + .2, Math.Min(o.Duration, o.CueOut + dt)); c.CueOut = co; c.End = o.Start + (co - o.CueIn); break; }
                case "fadein": c.FadeIn = Math.Max(0, Math.Min(o.End - o.Start, o.FadeIn + dt)); break;
                case "fadeout": c.FadeOut = Math.Max(0, Math.Min(o.End - o.Start, o.FadeOut - dt)); break;
            }
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            var d = _drag; _drag = null; _snapAt = null; ReleaseMouseCapture();
            if (d == null) return;
            var it = Clips[d.Idx]; var c = d.Cur;
            switch (d.Zone)
            {
                case "move": if (Math.Abs(c.Start - it.Start) > 0.0005) Edit?.Invoke("setStart", new { id = it.Id, start = Math.Round(c.Start, 3) }); break;
                case "trimin": Edit?.Invoke("trim", new { id = it.Id, cueIn = Math.Round(c.CueIn, 3), cueOut = it.CueOut, keep = true }); break;
                case "trimout": Edit?.Invoke("trim", new { id = it.Id, cueIn = it.CueIn, cueOut = Math.Round(c.CueOut, 3) }); break;
                case "fadein": Edit?.Invoke("fade", new { id = it.Id, @in = Math.Round(c.FadeIn, 2) }); break;
                case "fadeout": Edit?.Invoke("fade", new { id = it.Id, @out = Math.Round(c.FadeOut, 2) }); break;
            }
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { Zoom(e.Delta > 0 ? 1.25 : 0.8); e.Handled = true; }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Clips.Count == 0) return;
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1.0 : 0.1; var cur = Clips[Math.Max(0, Math.Min(Clips.Count - 1, Sel))];
            switch (e.Key)
            {
                case Key.Left: Edit?.Invoke("nudge", new { id = cur.Id, by = -step }); break;
                case Key.Right: Edit?.Invoke("nudge", new { id = cur.Id, by = step }); break;
                case Key.Up: Picked?.Invoke(Math.Max(0, Sel - 1)); break;
                case Key.Down: Picked?.Invoke(Math.Min(Clips.Count - 1, Sel + 1)); break;
                case Key.Delete: Edit?.Invoke("remove", new { id = cur.Id }); break;
                default: return;
            }
            e.Handled = true;
        }
    }

    /// <summary>
    /// Sendungs-Studio: Titel, Jingles und Moderationen auf der Zeitleiste anordnen, Übergänge hören,
    /// Moderation aufnehmen und die Sendung als MP3 erzeugen. Alle Schritte laufen als „studio“-Befehle in der Bridge.
    /// Neben der Zeitleiste gibt es Liste und Felder, damit alles auch per Tastatur und Screenreader geht.
    /// </summary>
    public sealed class StudioDialog : Dlg
    {
        public static StudioDialog Current;
        readonly NativeView _v;
        readonly StudioTimeline _tl;
        readonly ScrollViewer _tlScroll;
        readonly ListBox _list;
        readonly TextBlock _status, _summary, _pos, _tot;
        readonly ProgressBar _progress;
        readonly ComboBox _transition, _kind, _defaultTransition, _bitrate;
        readonly CheckBox _over, _norm;
        readonly TextBox _name, _fStart, _fIn, _fOut, _fFi, _fFo, _fOv;
        readonly Button _record, _export, _undo, _redo;
        readonly DispatcherTimer _playTimer;
        JArray _items = new JArray();
        bool _refreshing, _recording, _busy, _fitted;
        DateTime _playStart; double _playFrom = -1;

        StudioDialog(NativeView v) : base(Window.GetWindow(v), L.T("Sendungs-Studio"), 1180)
        {
            _v = v; Current = this;
            SizeToContent = SizeToContent.Manual; Height = 900; MinHeight = 640; MinWidth = 820;
            Hint(L.T("So geht es: Titel, Jingles und Moderationen hinzufügen. Dann auf der Zeitleiste ziehen: Ein Baustein lässt sich verschieben (er rastet an den Nachbarn ein), an den Rändern kürzen und mit den Griffen oben ein- und ausblenden. Wo sich zwei Bausteine überlappen, blenden sie automatisch ineinander. Mit Vorhören prüfst du den Übergang, und am Ende erzeugst du die Sendung als MP3."));

            var name = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var nl = new TextBlock { Text = L.T("Name der Sendung"), Width = 160, VerticalAlignment = VerticalAlignment.Center };
            _name = new TextBox { Text = "Meine Sendung" }; AutomationProperties.SetName(_name, L.T("Name der Sendung"));
            _name.LostFocus += (_, __) => Op(new { op = "title", title = _name.Text });
            DockPanel.SetDock(nl, Dock.Left); name.Children.Add(nl); name.Children.Add(_name); Body.Children.Add(name);

            var add = new WrapPanel(); Body.Children.Add(add);
            B(add, L.T("Titel hinzufügen …"), L.T("Musik oder andere Audiodateien wählen. Sie kommen hinter den ausgewählten Baustein."), () => Op(new { op = "add" }));
            B(add, L.T("Jingle hinzufügen …"), L.T("Jingle oder Sound-Effekt wählen"), () => Op(new { op = "add", kind = "jingle" }));
            B(add, L.T("Moderation hinzufügen …"), L.T("Fertig aufgenommene Moderation als Datei wählen"), () => Op(new { op = "add", kind = "voice" }));
            B(add, L.T("Aus der Playlist"), L.T("Alle noch nicht gespielten Titel der Playlist übernehmen"), () => Op(new { op = "addPlaylist" }));
            _record = B(add, L.T("● Moderation aufnehmen"), L.T("Startet und beendet die Aufnahme über das Mikrofon. Strg+R. Die Aufnahme wird als Moderation eingefügt."), () => Op(new { op = "record" }));
            B(add, L.T("Automatisch anordnen"), L.T("Setzt alle Bausteine hintereinander mit dem voreingestellten Übergang"), () => Op(new { op = "autoArrange" }));

            _tl = new StudioTimeline();
            AutomationProperties.SetName(_tl, L.T("Zeitleiste"));
            AutomationProperties.SetHelpText(_tl, L.T("Grafische Zeitleiste. Ziehen verschiebt einen Baustein, die Ränder kürzen ihn. Mit der Tastatur: Liste und Felder darunter."));
            _tl.Picked += i => { if (i != _tl.Sel) { _tl.Sel = i; Op(new { op = "select", index = i }); } _tl.InvalidateVisual(); };
            _tl.CursorMoved += () => _pos.Text = StudioTimeline.Hms(_tl.CursorT);
            _tl.Edit += (op, args) => { var j = JObject.FromObject(args); j["op"] = op; j["type"] = "studio"; _v.Send(j); };
            _tlScroll = new ScrollViewer { Content = _tl, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 300, Margin = new Thickness(0, 2, 0, 4), Focusable = false };
            Body.Children.Add(_tlScroll);

            var tr = new DockPanel { Margin = new Thickness(0, 2, 0, 4) }; Body.Children.Add(tr);
            var trl = new WrapPanel(); DockPanel.SetDock(trl, Dock.Left); tr.Children.Add(trl);
            B(trl, "▶ " + L.T("Ab Cursor"), L.T("Hört 30 Sekunden ab dem Cursor (Klick in die Zeitleiste) über das Vorhörgerät. Leertaste"), () => PreviewFrom(_tl.CursorT));
            B(trl, "⏮ " + L.T("Von Anfang"), L.T("Hört die Sendung ab Sekunde 0, höchstens 30 Sekunden"), () => PreviewFrom(0));
            B(trl, "■ " + L.T("Stopp"), "Strg+Punkt", () => Op(new { op = "previewStop" }));
            _pos = new TextBlock { Text = "0:00.000", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_pos, L.T("Cursor"));
            _tot = new TextBlock { Text = "/ 0:00", VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(_tot, L.T("Gesamtlänge"));
            trl.Children.Add(_pos); trl.Children.Add(_tot);
            var trr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; tr.Children.Add(trr);
            B(trr, "+", L.T("Vergrößern"), () => { _tl.Zoom(1.25); });
            B(trr, "−", L.T("Verkleinern"), () => { _tl.Zoom(0.8); });
            B(trr, "⤢", L.T("Ganze Sendung zeigen"), () => _tl.Fit(Math.Max(400, _tlScroll.ActualWidth)));
            _undo = B(trr, "↶", L.T("Rückgängig") + " (Strg+Z)", () => Op(new { op = "undo" }));
            _redo = B(trr, "↷", L.T("Wiederholen") + " (Strg+Y)", () => Op(new { op = "redo" }));

            _summary = Hint("");

            var cols = new Grid(); cols.ColumnDefinitions.Add(new ColumnDefinition()); cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) }); Body.Children.Add(cols);
            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; cols.Children.Add(left);
            Heading(L.T("Deine Sendung"), left);
            _list = new ListBox { MinHeight = 120, Height = 170, SelectionMode = SelectionMode.Single };
            AutomationProperties.SetName(_list, L.T("Sendungsfolge"));
            AutomationProperties.SetHelpText(_list, L.T("Pfeiltasten wählen einen Baustein. Alt+Pfeil hoch oder runter ordnet um, Entf entfernt, Leertaste hört den Übergang vor."));
            _list.SelectionChanged += (_, __) => { if (!_refreshing && _list.SelectedIndex >= 0 && _list.SelectedIndex != _tl.Sel) { _tl.Sel = _list.SelectedIndex; Op(new { op = "select", index = _list.SelectedIndex }); } };
            _list.KeyDown += ListKey;
            left.Children.Add(_list);
            var edit = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; left.Children.Add(edit);
            B(edit, L.T("Nach oben"), L.T("Baustein früher spielen. Alt+Pfeil hoch"), () => Op(new { op = "move", by = -1 }));
            B(edit, L.T("Nach unten"), L.T("Baustein später spielen. Alt+Pfeil runter"), () => Op(new { op = "move", by = 1 }));
            B(edit, L.T("Entfernen"), L.T("Baustein aus der Sendung nehmen. Entf"), () => Op(new { op = "remove" }));
            B(edit, L.T("Übergang vorhören"), L.T("Hört den Übergang zu diesem Baustein über das Vorhörgerät. Leertaste"), () => Op(new { op = "preview" }));

            var right = new StackPanel(); Grid.SetColumn(right, 1); cols.Children.Add(right);
            Heading(L.T("Gewählter Baustein"), right);
            _kind = Combo(right, L.T("Art"), new[] { ("music", L.T("Musik")), ("voice", L.T("Moderation")), ("jingle", "Jingle"), ("ad", L.T("Werbung")), ("other", L.T("Sonstiges")) }, k => Op(new { op = "kind", kind = k }));
            _fStart = Num(right, L.T("Start (Sekunden)"), v => Op(new { op = "setStart", start = v }), L.T("Wann der Baustein in der Sendung beginnt"));
            _fIn = Num(right, L.T("Cue In (Sekunden)"), v => Op(new { op = "trim", cueIn = v, cueOut = CurNum("cueOut", 1), keep = true }), L.T("Ab dieser Stelle der Datei wird gespielt"));
            _fOut = Num(right, L.T("Cue Out (Sekunden)"), v => Op(new { op = "trim", cueIn = CurNum("cueIn", 0), cueOut = v }), L.T("Bis zu dieser Stelle der Datei wird gespielt"));
            _fFi = Num(right, L.T("Einblenden (Sekunden)"), v => Op(new { op = "fade", @in = v }), L.T("Dauer der Einblendung. Automatisch aus der Überlappung, wenn nicht gesetzt"));
            _fFo = Num(right, L.T("Ausblenden (Sekunden)"), v => Op(new { op = "fade", @out = v }), L.T("Dauer der Ausblendung"));
            _fOv = Num(right, L.T("Überlappung mit dem Baustein davor (Sekunden)"), v => Op(new { op = "overlap", seconds = v }), L.T("Setzt den Start so, dass sich beide überlappen. 0 = direkt danach, negativ = Pause"));
            _transition = Combo(right, L.T("Übergang zum nächsten Baustein"), new[] { ("-1", L.T("Wie voreingestellt")), ("0", L.T("Hart (ohne Überblendung)")), ("1", L.T("Kurz (1 Sekunde)")), ("3", L.T("Normal (3 Sekunden)")), ("6", L.T("Weich (6 Sekunden)")), ("10", L.T("Lang (10 Sekunden)")) }, k => Op(new { op = "transition", seconds = double.Parse(k, CultureInfo.InvariantCulture) }));
            _over = Check(L.T("Über das Intro der Musik davor sprechen"), false, L.T("Nur bei einer Moderation hinter einem Musiktitel: Die Stimme spricht über den Anfang der Musik, die Musik wird währenddessen leiser."));
            _over.Click += (_, __) => { if (!_refreshing) Op(new { op = "overMusic", on = _over.IsChecked == true }); };
            right.Children.Add(_over);
            _defaultTransition = Combo(right, L.T("Voreingestellter Übergang"), new[] { ("0", L.T("Hart (ohne Überblendung)")), ("1", L.T("Kurz (1 Sekunde)")), ("3", L.T("Normal (3 Sekunden)")), ("6", L.T("Weich (6 Sekunden)")), ("10", L.T("Lang (10 Sekunden)")) }, k => Op(new { op = "defaultTransition", seconds = double.Parse(k, CultureInfo.InvariantCulture) }));
            _norm = Check(L.T("Alle Titel auf gleiche Lautstärke bringen"), true, L.T("Gleicht Titel mit unterschiedlicher Lautheit an, so wie auf Sendung."));
            _norm.Click += (_, __) => { if (!_refreshing) Op(new { op = "normalize", on = _norm.IsChecked == true }); };
            right.Children.Add(_norm);
            _bitrate = Combo(right, L.T("MP3-Qualität"), new[] { ("128", "128 kbit/s"), ("192", L.T("192 kbit/s (Standard)")), ("256", "256 kbit/s"), ("320", "320 kbit/s") }, null);
            _bitrate.SelectedIndex = 1;

            _progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, Margin = new Thickness(0, 10, 0, 4), Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(_progress, L.T("Fortschritt"));
            Body.Children.Add(_progress);
            _status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 4), Text = L.T("Bereit.") };
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite); AutomationProperties.SetName(_status, L.T("Status"));
            Body.Children.Add(_status);

            FootBtn(L.T("Schließen"), Close, cancel: true);
            _export = FootBtn(L.T("Sendung als MP3 erzeugen …"), () => Op(new { op = "export", kbps = int.Parse(((ComboBoxItem)_bitrate.SelectedItem).Tag.ToString()) }), primary: true);
            FootBtn(L.T("Musikfolge …"), () => Op(new { op = "tracklist" }), left: true);
            FootBtn(L.T("Speichern …"), () => Op(new { op = "save" }), left: true);
            FootBtn(L.T("Öffnen …"), () => Op(new { op = "load" }), left: true);
            FootBtn(L.T("Neu"), () => { if (MessageBox.Show(this, L.T("Aktuelle Sendung verwerfen und neu beginnen?"), L.T("Sendungs-Studio"), MessageBoxButton.YesNo) == MessageBoxResult.Yes) Op(new { op = "new" }); }, left: true);

            _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            _playTimer.Tick += (_, __) =>
            {
                if (_playFrom < 0) { _playTimer.Stop(); _tl.Play = -1; _tl.InvalidateVisual(); return; }
                double t = _playFrom + (DateTime.Now - _playStart).TotalSeconds - 0.6; if (t < _playFrom) t = _playFrom;
                _tl.Play = t; if (t > _playFrom + 30 || t > _tl.Total) _playFrom = -1; _tl.InvalidateVisual();
            };
            PreviewKeyDown += (_, e) =>
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0; bool typing = Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox;
                if (ctrl && e.Key == Key.R) { e.Handled = true; Op(new { op = "record" }); }
                else if (ctrl && e.Key == Key.Z && !typing) { e.Handled = true; Op(new { op = "undo" }); }
                else if (ctrl && e.Key == Key.Y && !typing) { e.Handled = true; Op(new { op = "redo" }); }
                else if (ctrl && e.Key == Key.OemPeriod) { e.Handled = true; Op(new { op = "previewStop" }); }
                else if (e.Key == Key.Space && !typing && !(Keyboard.FocusedElement is Button) && !(Keyboard.FocusedElement is ListBoxItem)) { e.Handled = true; PreviewFrom(_tl.CursorT); }
            };
            Loaded += (_, __) => { Op(new { op = "state" }); _tl.Focus(); };
            Closed += (_, __) => { if (Current == this) Current = null; _playTimer.Stop(); Op(new { op = "previewStop" }); };
        }

        double CurNum(string key, double def) { var c = Cur(); return c == null ? def : (double?)c[key] ?? def; }
        JObject Cur() => _tl.Sel >= 0 && _tl.Sel < _items.Count ? (JObject)_items[_tl.Sel] : null;

        void PreviewFrom(double t)
        {
            Op(new { op = "preview", from = t, length = 30 });
            _playFrom = t; _playStart = DateTime.Now; _playTimer.Start();
        }

        void ListKey(object s, KeyEventArgs e)
        {
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0; var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (alt && k == Key.Up) { e.Handled = true; Op(new { op = "move", by = -1 }); }
            else if (alt && k == Key.Down) { e.Handled = true; Op(new { op = "move", by = 1 }); }
            else if (k == Key.Delete) { e.Handled = true; Op(new { op = "remove" }); }
            else if (k == Key.Space) { e.Handled = true; Op(new { op = "preview" }); }
        }

        void Op(object cmd) { var j = JObject.FromObject(cmd); j["type"] = "studio"; _v.Send(j); }

        Button B(Panel into, string text, string tip, Action click)
        {
            var b = new Wpf.Ui.Controls.Button { Content = text, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(12, 6, 12, 6) };
            AutomationProperties.SetHelpText(b, tip); b.ToolTip = tip; AutomationProperties.SetName(b, text);
            b.Click += (_, __) => click();
            into.Children.Add(b); return b;
        }

        ComboBox Combo(Panel into, string label, (string Key, string Text)[] options, Action<string> changed)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var l = new TextBlock { Text = label, Width = 200, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var c = new ComboBox { MinWidth = 200 };
            foreach (var o in options) c.Items.Add(new ComboBoxItem { Content = o.Text, Tag = o.Key });
            AutomationProperties.SetName(c, label);
            if (changed != null) c.SelectionChanged += (_, __) => { if (!_refreshing && c.SelectedItem is ComboBoxItem it) changed((string)it.Tag); };
            DockPanel.SetDock(l, Dock.Left); row.Children.Add(l); row.Children.Add(c);
            into.Children.Add(row);
            return c;
        }

        TextBox Num(Panel into, string label, Action<double> send, string help)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var l = new TextBlock { Text = label, Width = 260, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var t = new TextBox { MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Right };
            AutomationProperties.SetName(t, label); AutomationProperties.SetHelpText(t, help); t.ToolTip = help;
            string last = null;
            void Apply()
            {
                if (_refreshing || t.Text == last) return;
                if (double.TryParse(t.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) { last = t.Text; send(v); }
                else _v.Say(L.T("Bitte eine Zahl eingeben."), true);
            }
            t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); } else if (e.Key == Key.Up || e.Key == Key.Down) { if (double.TryParse(t.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) { e.Handled = true; t.Text = (v + (e.Key == Key.Up ? 0.1 : -0.1)).ToString("0.00", CultureInfo.InvariantCulture); Apply(); } } };
            t.LostFocus += (_, __) => Apply();
            t.Tag = new Action<string>(s => { last = s; });
            DockPanel.SetDock(l, Dock.Left); row.Children.Add(l); row.Children.Add(t);
            into.Children.Add(row);
            return t;
        }

        void SetNum(TextBox t, double v) { var s = v.ToString("0.00", CultureInfo.InvariantCulture); t.Text = s; ((Action<string>)t.Tag)(s); }

        static void Pick(ComboBox c, string key) { for (int i = 0; i < c.Items.Count; i++) if ((string)((ComboBoxItem)c.Items[i]).Tag == key) { c.SelectedIndex = i; return; } c.SelectedIndex = -1; }
        static string Number(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

        public void OnMessage(JObject m)
        {
            switch ((string)m["type"])
            {
                case "studio": Render(m); break;
                case "studio.wave": OnWave(m); _tl.InvalidateVisual(); break;
                case "studio.status": Set((string)m["text"], (bool?)m["error"] ?? false); break;
                case "studio.progress": _progress.Visibility = Visibility.Visible; _progress.Value = (double?)m["percent"] ?? 0; _status.Text = (string)m["text"]; break;
                case "studio.busy": _busy = (bool?)m["busy"] ?? false; _progress.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed; _export.IsEnabled = !_busy; break;
                case "studio.done": _progress.Visibility = Visibility.Collapsed; Set((string)m["text"], false); break;
            }
        }

        /// <summary>Wellenformen kommen oft vor dem Öffnen des Fensters an – deshalb global merken.</summary>
        public static void OnWave(JObject m)
        {
            try { StudioTimeline.Waves[(string)m["path"]] = Convert.FromBase64String((string)m["peaks"]); } catch { }
            Current?._tl.InvalidateVisual();
        }

        void Set(string text, bool error) { if (string.IsNullOrEmpty(text)) return; _status.Text = text; if (error) _v.Say(text, true); }

        void Render(JObject m)
        {
            _refreshing = true;
            try
            {
                _items = (JArray)m["items"] ?? new JArray();
                int sel = _items.Count == 0 ? 0 : Math.Max(0, Math.Min(_items.Count - 1, (int?)m["selected"] ?? 0));
                _recording = (bool?)m["recording"] ?? false; _busy = (bool?)m["busy"] ?? false;
                if (!_name.IsKeyboardFocused) _name.Text = (string)m["title"] ?? "";
                _tl.Clips = _items.Select(x => new StudioTimeline.Clip
                {
                    Id = (string)x["id"], Path = (string)x["path"], Title = (string)x["title"], Start = (double)x["start"], End = (double)x["end"], CueIn = (double)x["cueIn"], CueOut = (double)x["cueOut"],
                    Duration = (double)x["duration"], FadeIn = (double)x["fadeIn"], FadeOut = (double)x["fadeOut"],
                }).ToList();
                _tl.Sel = sel; _tl.UpdateSize();
                if (!_fitted && _items.Count > 0) { _fitted = true; Dispatcher.BeginInvoke((Action)(() => _tl.Fit(Math.Max(400, _tlScroll.ActualWidth))), DispatcherPriority.Loaded); }
                _list.Items.Clear();
                for (int i = 0; i < _items.Count; i++)
                {
                    var it = (JObject)_items[i]; var tr = (string)it["transitionText"];
                    var li = new ListBoxItem { Content = L.F("{0}.  {1} · {2} · {3}", i + 1, it["kind"], it["title"], it["lengthText"]) + (string.IsNullOrEmpty(tr) ? "" : "   →  " + tr) };
                    AutomationProperties.SetName(li, (string)it["describe"]);
                    _list.Items.Add(li);
                }
                var cur = _items.Count > 0 ? (JObject)_items[sel] : null;
                if (cur != null) _list.SelectedIndex = sel;
                _kind.IsEnabled = _fStart.IsEnabled = _fIn.IsEnabled = _fOut.IsEnabled = _fFi.IsEnabled = _fFo.IsEnabled = cur != null;
                _transition.IsEnabled = cur != null && sel + 1 < _items.Count; _fOv.IsEnabled = cur != null && sel > 0;
                if (cur != null)
                {
                    Pick(_kind, (string)cur["type"]); Pick(_transition, Number((double)cur["transition"]));
                    _over.IsEnabled = (string)cur["type"] == "voice" && sel > 0 && (string)((JObject)_items[sel - 1])["type"] == "music" && !(bool)cur["manual"];
                    _over.IsChecked = (bool)cur["overMusic"];
                    SetNum(_fStart, (double)cur["start"]); SetNum(_fIn, (double)cur["cueIn"]); SetNum(_fOut, (double)cur["cueOut"]); SetNum(_fFi, (double)cur["fadeIn"]); SetNum(_fFo, (double)cur["fadeOut"]);
                    SetNum(_fOv, sel > 0 ? (double)((JObject)_items[sel - 1])["end"] - (double)cur["start"] : 0);
                }
                else _over.IsEnabled = false;
                Pick(_defaultTransition, Number((double)m["defaultTransition"]));
                _norm.IsChecked = (bool?)m["normalize"] ?? true;
                _record.Content = _recording ? L.T("■ Aufnahme beenden") : L.T("● Moderation aufnehmen");
                _undo.IsEnabled = ((int?)m["undo"] ?? 0) > 0; _redo.IsEnabled = ((int?)m["redo"] ?? 0) > 0;
                _export.IsEnabled = !_busy && _items.Count > 0;
                _tot.Text = "/ " + (string)m["totalText"];
                var warn = string.Join(" ", (m["warnings"] as JArray)?.Select(x => (string)x) ?? Enumerable.Empty<string>());
                _summary.Text = _items.Count == 0 ? L.T("Noch leer. Füge Titel hinzu oder nimm eine Moderation auf.") : L.F("{0} Bausteine · Gesamtlänge {1}", _items.Count, m["totalText"]) + (string.IsNullOrEmpty(warn) ? "" : " · " + warn);
                var msg = (string)m["message"]; if (!string.IsNullOrEmpty(msg)) { _status.Text = msg; _v.Say(msg); }
            }
            finally { _refreshing = false; }
        }

        public static void Show(NativeView v, bool addPlaylistSelection, IEnumerable<string> ids = null)
        {
            if (Current != null) Current.Activate(); else { var d = new StudioDialog(v); d.Show(); }
            if (addPlaylistSelection && ids != null) { var list = ids.ToList(); if (list.Count > 0) Current?.Op(new { op = "addPlaylist", ids = list }); }
        }
    }
}
