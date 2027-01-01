using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
using L = global::Radiofrog.Core.L;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;

namespace Radiofrog.Ui
{
    /// <summary>
    /// MIDI-Learn in zwei Schritten, für jeden Controller: 1. Taste, Regler oder Drehknopf am Gerät bedienen, Radiofrog erkennt ihn.
    /// 2. Aktion aus einer durchsuchbaren Liste in Klartext wählen. Fertig – ohne Statuszahlen, Tastencodes oder Befehlstext.
    /// </summary>
    public sealed class MidiLearnDialog : Dlg
    {
        readonly Action<Action<JObject>> _arm;
        readonly Action _disarm;
        readonly Action<string> _say;
        readonly Func<int, int, MidiMapping> _existing;
        readonly TextBox _found, _search, _label;
        readonly ListBox _list;
        readonly TextBlock _hint, _conflict;
        readonly Button _again, _save, _saveNext;
        readonly List<MidiAction> _items = new List<MidiAction>();
        int _status = -1, _data1, _value;
        bool _cc;

        public MidiMapping Result;
        public bool Next;
        public MidiMapping Replaced;

        MidiLearnDialog(Window owner, bool connected, string deviceStatus, Action<Action<JObject>> arm, Action disarm, Action<string> say, Func<int, int, MidiMapping> existing)
            : base(owner, L.T("Taste oder Regler per MIDI-Learn belegen"), 640)
        {
            _arm = arm; _disarm = disarm; _say = say; _existing = existing;
            SizeToContent = SizeToContent.Manual; Height = 720; MinHeight = 520;

            Heading(L.T("1. Bedienelement am Controller wählen"));
            _hint = Hint(connected
                ? L.T("Drücke jetzt eine Taste oder bewege einen Regler oder Drehknopf an deinem Controller. Radiofrog erkennt ihn automatisch, das funktioniert mit jedem MIDI-Gerät.")
                : L.F("Es ist noch kein MIDI-Gerät verbunden ({0}). Wähle in den Einstellungen unter „MIDI-Eingang“ dein Gerät und klicke auf „Übernehmen“. Danach kannst du hier lernen.", deviceStatus));
            _found = new TextBox { Text = connected ? L.T("Warte auf ein Signal vom Controller …") : L.T("Kein Gerät verbunden."), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 16, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(0) };
            AutomationProperties.SetName(_found, L.T("Erkanntes Bedienelement"));
            AutomationProperties.SetLiveSetting(_found, AutomationLiveSetting.Polite);
            Body.Children.Add(_found);
            _again = new Button { Content = L.T("Anderes Bedienelement lernen"), Margin = new Thickness(0, 6, 0, 6), Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = connected };
            _again.Click += (_, __) => Rearm(true);
            Body.Children.Add(_again);

            Heading(L.T("2. Aktion wählen"));
            Hint(L.T("Tippe einen Suchbegriff, zum Beispiel „Mikrofon“, „Cart 5“ oder „Player A“, und wähle mit den Pfeiltasten eine Aktion. Regler und Drehknöpfe können auch Tasten-Aktionen auslösen, Tasten dagegen keine Lautstärke-Aktionen.") );
            _search = new TextBox();
            Field(L.T("Aktion suchen"), _search, null);
            _search.TextChanged += (_, __) => Fill();
            _search.KeyDown += (_, e) => { if (e.Key == Key.Down && _list.Items.Count > 0) { e.Handled = true; _list.Focus(); if (_list.SelectedIndex < 0) _list.SelectedIndex = 0; (_list.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, _list.SelectedIndex)) as ListBoxItem)?.Focus(); } };
            _list = new ListBox { Height = 250, Margin = new Thickness(0, 4, 0, 6) };
            VirtualizingPanel_Set(_list);
            AutomationProperties.SetName(_list, L.T("Aktionen"));
            AutomationProperties.SetHelpText(_list, L.T("Pfeiltasten wählen eine Aktion, Eingabe speichert die Zuordnung."));
            _list.SelectionChanged += (_, __) => UpdateButtons();
            _list.KeyDown += (_, e) => { if (e.Key == Key.Enter && _save.IsEnabled) { e.Handled = true; Save(false); } };
            _list.MouseDoubleClick += (_, __) => { if (_save.IsEnabled) Save(false); };
            Body.Children.Add(_list);
            _label = new TextBox();
            Field(L.T("Bezeichnung (optional)"), _label, L.T("So heißt die Zeile in der Belegungsliste. Leer lassen für einen Vorschlag."));
            _conflict = Hint("");
            AutomationProperties.SetLiveSetting(_conflict, AutomationLiveSetting.Polite);

            FootBtn(L.T("Abbrechen"), () => { _disarm(); DialogResult = false; }, cancel: true);
            _save = FootBtn(L.T("Speichern"), () => Save(false), primary: true);
            _saveNext = FootBtn(L.T("Speichern und nächste lernen"), () => Save(true));
            Closed += (_, __) => _disarm();
            Loaded += (_, __) => { Fill(); UpdateButtons(); if (connected) Rearm(false); else _found.Focus(); };
        }

        static void VirtualizingPanel_Set(ListBox l) => System.Windows.Controls.VirtualizingPanel.SetIsVirtualizing(l, true);

        void Rearm(bool announce)
        {
            _status = -1; _again.IsEnabled = true;
            _found.Text = L.T("Warte auf ein Signal vom Controller …");
            _conflict.Text = "";
            Fill(); UpdateButtons();
            if (announce) _say(L.T("Jetzt eine Taste oder einen Regler am Controller bedienen"));
            _arm(OnLearned);
        }

        void OnLearned(JObject m)
        {
            _status = (int)m["status"]; _data1 = (int)m["data1"]; _value = (int)m["data2"];
            _cc = (_status & 0xF0) == 0xB0;
            int ch = (_status & 0x0F) + 1;
            _found.Text = _cc
                ? L.F("Regler oder Taste {0} erkannt (Kanal {1}). Jetzt eine Aktion wählen.", _data1, ch)
                : L.F("Taste {0} erkannt (Kanal {1}). Jetzt eine Aktion wählen.", _data1, ch);
            _label.Text = _cc ? L.F("Regler {0}", _data1) : L.F("Taste {0}", _data1);
            var old = _existing(NormStatus(), _data1);
            _conflict.Text = old == null ? "" : L.F("Dieses Bedienelement ist schon belegt mit: {0}. Beim Speichern wird die Zuordnung ersetzt.", MidiActions.Name(old.Command));
            Fill(); UpdateButtons();
            _search.Focus();
        }

        int NormStatus() => _cc ? _status : (_status & 0x0F) | 0x90;

        void Fill()
        {
            var words = (_search.Text ?? "").Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var keep = (_list.SelectedItem as ListBoxItem)?.Tag as MidiAction;
            _list.Items.Clear();
            _items.Clear();
            foreach (var a in MidiActions.All)
            {
                if (_status >= 0 && !_cc && a.Level) continue; // eine Taste liefert keinen Reglerwert
                var text = (a.Display + " " + (a.Level ? L.T("Regler") : L.T("Taste"))).ToLowerInvariant();
                if (words.Any(w => text.IndexOf(w, StringComparison.Ordinal) < 0)) continue;
                _items.Add(a);
                var it = new ListBoxItem { Content = a.Display + (a.Level ? "  ·  " + L.T("Regler") : ""), Tag = a };
                AutomationProperties.SetName(it, a.Display + (a.Level ? ", " + L.T("Regler") : ""));
                _list.Items.Add(it);
                if (keep != null && ReferenceEquals(keep, a)) _list.SelectedItem = it;
            }
            if (_list.SelectedIndex < 0 && words.Length > 0 && _list.Items.Count > 0) _list.SelectedIndex = 0;
        }

        void UpdateButtons()
        {
            bool ok = _status >= 0 && _list.SelectedItem is ListBoxItem;
            _save.IsEnabled = ok; _saveNext.IsEnabled = ok;
        }

        void Save(bool next)
        {
            if (_status < 0 || !(_list.SelectedItem is ListBoxItem li) || !(li.Tag is MidiAction a)) return;
            Replaced = _existing(NormStatus(), _data1);
            Result = new MidiMapping
            {
                Status = NormStatus(),
                Data1 = _data1,
                Condition = a.Level ? "Any" : "Greater",
                Data2 = 0,
                Command = a.Command,
                Enabled = true,
                Label = string.IsNullOrWhiteSpace(_label.Text) ? (_cc ? L.F("Regler {0}", _data1) : L.F("Taste {0}", _data1)) : _label.Text.Trim(),
            };
            Next = next;
            _disarm();
            DialogResult = true;
        }

        /// <summary>Öffnet den Dialog. Gibt die neue Zuordnung zurück (oder null) und ob gleich die nächste gelernt werden soll.</summary>
        public static MidiMapping Ask(Window owner, bool connected, string deviceStatus, Action<Action<JObject>> arm, Action disarm, Action<string> say, Func<int, int, MidiMapping> existing, out bool next, out MidiMapping replaced)
        {
            var d = new MidiLearnDialog(owner, connected, deviceStatus, arm, disarm, say, existing);
            var ok = d.ShowDialog() == true;
            next = ok && d.Next; replaced = ok ? d.Replaced : null;
            return ok ? d.Result : null;
        }
    }
}
