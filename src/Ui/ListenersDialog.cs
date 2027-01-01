using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using L = global::Radiofrog.Core.L;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Hörerstatistik des Icecast-Servers (oder laut.fm): aktuelle Zahl groß und als Text, Spitze, Mountpoints und ein Verlauf der Änderungen.
    /// Jede Aktualisierung ist ein Text, den Screenreader lesen; „Vorlesen“ sagt die Zahl sofort an.
    /// </summary>
    public sealed class ListenersDialog : Dlg
    {
        public static ListenersDialog Current;
        readonly NativeView _v;
        readonly TextBlock _big, _summary, _meta;
        readonly ListBox _mounts, _history;
        readonly CheckBox _watch;
        bool _refreshing;

        ListenersDialog(NativeView v) : base(Window.GetWindow(v), L.T("Hörerstatistik"), 700)
        {
            _v = v; Current = this;
            SizeToContent = SizeToContent.Manual; Height = 700; MinHeight = 480;
            Hint(L.T("Zeigt die Hörer deines Icecast-Servers oder von laut.fm. Server, Port und Admin-Zugang trägst du unter Einstellungen → Hörerstatistik ein. Mit der Überwachung prüft Radiofrog regelmäßig und sagt neue und gegangene Hörer an."));
            _big = new TextBlock { Text = "–", FontSize = 56, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetName(_big, L.T("Hörer jetzt"));
            Body.Children.Add(_big);
            _summary = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Text = L.T("Noch nicht abgefragt.") };
            AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite); AutomationProperties.SetName(_summary, L.T("Stand"));
            Body.Children.Add(_summary);
            _meta = Hint("");
            var tools = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) }; Body.Children.Add(tools);
            Btn(tools, L.T("Jetzt abfragen"), L.T("Fragt den Server sofort ab und aktualisiert die Anzeige"), () => _v.Send(new { type = "listeners.refresh" }));
            Btn(tools, L.T("Hörerzahl vorlesen"), L.T("Sagt die aktuelle Hörerzahl an. Strg+Umschalt+H"), () => _v.Send(new { type = "cmd", command = "LISTENERS" }));
            Btn(tools, L.T("Einstellungen …"), L.T("Öffnet die Einstellungen der Hörerstatistik"), () => SettingsWindow.Open(_v, "listeners"));
            _watch = Check(L.T("Hörer alle paar Sekunden prüfen und Änderungen ansagen"), false, L.T("Neue und gegangene Hörer werden angesagt. Das Intervall stellst du in den Einstellungen ein."));
            _watch.Click += (_, __) => { if (!_refreshing) _v.Send(new { type = "cmd", command = "LISTENERS WATCH " + (_watch.IsChecked == true ? "ON" : "OFF") }); };
            Body.Children.Add(_watch);
            Heading(L.T("Mountpoints"));
            _mounts = new ListBox { MinHeight = 70, Height = 110 }; AutomationProperties.SetName(_mounts, L.T("Mountpoints")); Body.Children.Add(_mounts);
            Heading(L.T("Verlauf der Änderungen"));
            _history = new ListBox { MinHeight = 90, Height = 170 }; AutomationProperties.SetName(_history, L.T("Verlauf der Änderungen")); Body.Children.Add(_history);
            FootBtn(L.T("Schließen"), Close, cancel: true);
            Loaded += (_, __) => { _v.Send(new { type = "listeners.state" }); _v.Send(new { type = "listeners.refresh" }); };
            Closed += (_, __) => { if (Current == this) Current = null; };
        }

        void Btn(Panel into, string text, string tip, Action click)
        {
            var b = new Wpf.Ui.Controls.Button { Content = text, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(12, 6, 12, 6) };
            AutomationProperties.SetHelpText(b, tip); b.ToolTip = tip; b.Click += (_, __) => click(); into.Children.Add(b);
        }

        public void OnState(JObject m)
        {
            _refreshing = true;
            try
            {
                bool configured = (bool?)m["configured"] ?? false; var err = (string)m["error"];
                _big.Text = err != null || !configured ? "–" : ((int)m["listeners"]).ToString();
                _summary.Text = !configured ? L.T("Noch nicht eingerichtet. Bitte unter Einstellungen → Hörerstatistik den Server eintragen.") : (string)m["summary"];
                var at = (string)m["at"];
                _meta.Text = (string)m["source"] == "lautfm" ? L.F("Quelle: laut.fm · zuletzt geprüft {0}", at ?? "–") : L.F("Quelle: Icecast · Mountpoint {0} · alle Mountpoints zusammen {1} · zuletzt geprüft {2}", string.IsNullOrEmpty((string)m["mount"]) ? L.T("alle") : (string)m["mount"], (int)m["total"], at ?? "–");
                _watch.IsChecked = (bool?)m["watching"] ?? false;
                _mounts.Items.Clear();
                foreach (var x in (m["mounts"] as JArray) ?? new JArray()) _mounts.Items.Add(new ListBoxItem { Content = L.F("{0}: {1} Hörer, Spitze {2}{3}", x["mount"], x["listeners"], x["peak"], string.IsNullOrEmpty((string)x["title"]) ? "" : " · " + x["title"]) });
                _history.Items.Clear();
                var hist = (m["history"] as JArray) ?? new JArray();
                foreach (var x in hist) _history.Items.Add(new ListBoxItem { Content = x["at"] + "  " + x["text"] });
                if (hist.Count == 0) _history.Items.Add(new ListBoxItem { Content = L.T("Noch keine Änderungen seit dem Start.") });
            }
            finally { _refreshing = false; }
        }

        public static void Show(NativeView v)
        {
            if (Current != null) { Current.Activate(); return; }
            new ListenersDialog(v).Show();
        }
    }
}
