using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using L = global::Radiofrog.Core.L;

namespace Radiofrog.Ui
{
    /// <summary>Übersicht der gefundenen O-Töne über der Wellenform (nur Anzeige; die Liste im Dialog ist der Tastaturweg).</summary>
    public sealed class SoundBitesWave : FrameworkElement
    {
        public byte[] Peaks;
        public double Duration = 1;
        public List<(double In, double Out)> Segments = new List<(double, double)>();
        public int Selected = -1;
        public event Action<int> Picked;
        static readonly Color[] Colors = { Color.FromRgb(0x3d, 0xdc, 0x84), Color.FromRgb(0x7c, 0xc4, 0xff), Color.FromRgb(0xff, 0xd2, 0x3f), Color.FromRgb(0xff, 0x6b, 0xd6) };

        public SoundBitesWave() { Height = 150; Cursor = Cursors.Hand; }
        protected override AutomationPeer OnCreateAutomationPeer() => null;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            double t = e.GetPosition(this).X / Math.Max(1, ActualWidth) * Duration;
            int i = Segments.FindIndex(s => t >= s.In && t <= s.Out);
            if (i >= 0) Picked?.Invoke(i);
        }

        static Brush B(Color c, byte a = 255) { var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); b.Freeze(); return b; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            bool hc = SystemParameters.HighContrast;
            dc.DrawRoundedRectangle(hc ? SystemColors.WindowBrush : B(Color.FromRgb(0x10, 0x15, 0x1c)), null, new Rect(0, 0, w, h), 10, 10);
            if (w <= 0 || Duration <= 0) return;
            double X(double s) => s / Duration * w;
            double top = 26, bottom = h - 8, mid = (top + bottom) / 2, half = (bottom - top) / 2;
            for (int i = 0; i < Segments.Count; i++)
            {
                var c = Colors[i % Colors.Length]; var s = Segments[i];
                var r = new Rect(X(s.In), 4, Math.Max(2, X(s.Out) - X(s.In)), h - 8);
                dc.DrawRoundedRectangle(hc ? SystemColors.HighlightBrush : B(c, (byte)(i == Selected ? 0x55 : 0x26)), i == Selected ? new Pen(hc ? SystemColors.HighlightTextBrush : B(c), 2) : null, r, 6, 6);
                var ft = new FormattedText((i + 1).ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 12, hc ? SystemColors.HighlightTextBrush : B(c), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                if (r.Width > ft.Width + 6) dc.DrawText(ft, new Point(r.X + 5, 6));
            }
            var pk = Peaks;
            if (pk == null || pk.Length == 0) return;
            var g = new StreamGeometry();
            using (var k = g.Open())
                for (int x = 0; x < (int)w; x++)
                {
                    int a = (int)((double)x / w * pk.Length), b = Math.Max(a + 1, (int)((double)(x + 1) / w * pk.Length));
                    double v = 0; for (int j = a; j < Math.Min(b, pk.Length); j++) v = Math.Max(v, pk[j] / 255.0);
                    double bh = Math.Max(.5, v * half);
                    k.BeginFigure(new Point(x, mid - bh), true, true); k.LineTo(new Point(x + 1, mid - bh), false, false); k.LineTo(new Point(x + 1, mid + bh), false, false); k.LineTo(new Point(x, mid + bh), false, false);
                }
            g.Freeze();
            dc.DrawGeometry(hc ? SystemColors.WindowTextBrush : B(Color.FromRgb(0xc9, 0xd1, 0xdb), 0xcc), null, g);
        }
    }

    /// <summary>
    /// „In O-Töne aufteilen“: findet Pausen in einer Datei (Interview am Stück) und macht aus jedem Abschnitt einen
    /// eigenen Playlist-Eintrag. Schwelle und Mindestpause lassen sich einstellen, jeder O-Ton ist vorhörbar.
    /// </summary>
    public sealed class SoundBitesDialog : Dlg
    {
        public static SoundBitesDialog Current;
        readonly NativeView _v;
        readonly PlItemDto _it;
        readonly SoundBitesWave _wave;
        readonly Slider _th, _gap;
        readonly TextBlock _thVal, _gapVal, _status;
        readonly ListBox _list;
        readonly CheckBox _stop;
        readonly Button _apply;
        readonly DispatcherTimer _debounce;
        List<(double In, double Out)> _segs = new List<(double, double)>();
        int _lastCount = -1;

        SoundBitesDialog(NativeView v, PlItemDto it) : base(Window.GetWindow(v), L.T("In O-Töne aufteilen: ") + (it.T.Title ?? ""), 860)
        {
            _v = v; _it = it;
            Hint(L.T("Radiofrog sucht die Pausen zwischen den O-Tönen. Jeder O-Ton wird ein eigener Playlist-Eintrag; die Datei selbst bleibt unverändert. Mit der Schwelle bestimmst du, was als Pause zählt, mit der Mindestpause, wie lang sie sein muss."));
            _wave = new SoundBitesWave { Peaks = v.Peaks(it.T.Path), Duration = it.T.Dur > 0 ? it.T.Dur : 1, Margin = new Thickness(0, 4, 0, 10) };
            _wave.Picked += i => { _list.SelectedIndex = i; Preview(); };
            Body.Children.Add(_wave);

            Slider Sl(string label, double min, double max, double val, double step, out TextBlock valueText, string help)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var l = new TextBlock { Text = label, Width = 260, VerticalAlignment = VerticalAlignment.Center };
                valueText = new TextBlock { Width = 70, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
                var s = new Slider { Minimum = min, Maximum = max, Value = val, SmallChange = step, LargeChange = step * 5, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(s, label); AutomationProperties.SetHelpText(s, help);
                DockPanel.SetDock(l, Dock.Left); DockPanel.SetDock(valueText, Dock.Right);
                row.Children.Add(l); row.Children.Add(valueText); row.Children.Add(s);
                Body.Children.Add(row);
                return s;
            }
            _th = Sl(L.T("Pause, wenn leiser als"), -60, -20, -45, 1, out _thVal, L.T("In Dezibel. Höher (z. B. −35) erkennt Pausen auch bei Hintergrundgeräusch."));
            _gap = Sl(L.T("Mindestpause"), 0.3, 3, 0.8, 0.1, out _gapVal, L.T("In Sekunden. Kürzere Pausen (Atmer, Denkpausen) trennen nicht."));
            _th.ValueChanged += (_, __) => Changed();
            _gap.ValueChanged += (_, __) => Changed();

            _status = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4), Text = L.T("Suche O-Töne …") };
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            Body.Children.Add(_status);
            _list = new ListBox { MaxHeight = 220, MinHeight = 80 };
            AutomationProperties.SetName(_list, L.T("Gefundene O-Töne"));
            AutomationProperties.SetHelpText(_list, L.T("Eingabe oder Leertaste hört den O-Ton vor (nur Vorhörgerät)."));
            _list.KeyDown += (_, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Preview(); } };
            _list.MouseDoubleClick += (_, __) => Preview();
            _list.SelectionChanged += (_, __) => { _wave.Selected = _list.SelectedIndex; _wave.InvalidateVisual(); };
            Body.Children.Add(_list);
            var tools = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            tools.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Headphones24, L.T("Vorhören"), L.T("Ausgewählten O-Ton vorhören"), L.T("Nur am Vorhörgerät (Eingabe)"), Preview));
            tools.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Stop24, L.T("Stopp"), L.T("Vorhören stoppen"), L.T("Vorhören stoppen"), () => _v.Send(new { type = "preview.stop" })));
            Body.Children.Add(tools);
            _stop = Check(L.T("Nach jedem O-Ton die Automation anhalten"), true, L.T("Dann moderierst du zwischen den O-Tönen und startest den nächsten mit Weiter."));
            Body.Children.Add(_stop);

            FootBtn(L.T("Abbrechen"), Close, cancel: true);
            _apply = FootBtn(L.T("Aufteilen"), Apply, primary: true);
            _apply.IsEnabled = false;

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _debounce.Tick += (_, __) => { _debounce.Stop(); Detect(); };
            Loaded += (_, __) => { UpdateValues(); Detect(); _th.Focus(); };
            Closed += (_, __) => { _debounce.Stop(); _v.Send(new { type = "preview.stop" }); if (Current == this) Current = null; };
            Current = this;
        }

        void UpdateValues()
        {
            _thVal.Text = Fmt.Num(_th.Value, "0") + " dB";
            _gapVal.Text = Fmt.Num(_gap.Value, "0.0") + " s";
        }

        void Changed() { if (_thVal == null) return; UpdateValues(); _debounce.Stop(); _debounce.Start(); }

        void Detect() => _v.Send(new { type = "otone.detect", id = _it.Id, threshold = _th.Value, minGap = _gap.Value });

        public void OnResult(JObject m)
        {
            if ((string)m["id"] != _it.Id) return;
            if (m["error"] != null) { _status.Text = L.T("Analyse nicht möglich: ") + (string)m["error"]; _v.Say(_status.Text, true); return; }
            _segs = (m["segments"] as JArray)?.Select(x => ((double)x[0], (double)x[1])).ToList() ?? new List<(double, double)>();
            var dur = (double?)m["dur"] ?? 0; if (dur > 0) _wave.Duration = dur;
            if (_wave.Peaks == null) _wave.Peaks = _v.Peaks(_it.T.Path);
            int sel = Math.Max(0, _list.SelectedIndex);
            _list.Items.Clear();
            for (int i = 0; i < _segs.Count; i++)
            {
                var s = _segs[i];
                _list.Items.Add(new ListBoxItem { Content = L.F("O-Ton {0}: {1} bis {2} · {3} s", i + 1, Fmt.Ms(s.In), Fmt.Ms(s.Out), Fmt.Num(s.Out - s.In, "0.0")) });
            }
            if (_segs.Count > 0) _list.SelectedIndex = Math.Min(sel, _segs.Count - 1);
            _status.Text = _segs.Count == 0 ? L.T("Keine O-Töne gefunden – Schwelle erhöhen oder Mindestpause verkürzen.") : _segs.Count == 1 ? L.T("1 O-Ton gefunden – keine Pause lang genug.") : L.F("{0} O-Töne gefunden.", _segs.Count);
            _apply.IsEnabled = _segs.Count > 1;
            _apply.Content = _segs.Count > 1 ? L.F("In {0} O-Töne aufteilen", _segs.Count) : L.T("Aufteilen");
            if (_segs.Count != _lastCount) { _lastCount = _segs.Count; _v.Say(_status.Text); }
            _wave.Segments = _segs; _wave.Selected = _list.SelectedIndex; _wave.InvalidateVisual();
        }

        void Preview()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _segs.Count) return;
            _v.Send(new { type = "preview.start", id = _it.Id, seconds = _segs[i].In, end = _segs[i].Out });
        }

        void Apply()
        {
            if (_segs.Count < 2) return;
            _v.Send(new { type = "otone.apply", id = _it.Id, stopAfter = _stop.IsChecked == true, segments = _segs.Select(s => new[] { s.In, s.Out }) });
            Close();
        }

        public static void Show(NativeView v, PlItemDto it) { if (it?.T != null) new SoundBitesDialog(v, it).ShowDialog(); }
    }
}
