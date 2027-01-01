using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    /// <summary>Playlist-Spalten wählen und ordnen. Alles auch per Tastatur: Leertaste schaltet, Alt+Pfeil hoch/runter verschiebt.</summary>
    public sealed class PlaylistColumnsDialog : Dlg
    {
        sealed class Entry { public string Id; public bool On; }
        readonly List<Entry> _items = new List<Entry>();
        readonly ListBox _list = new ListBox { MinHeight = 240 };
        readonly CheckBox _multi = new CheckBox { Content = L.T("Playlist als mehrspaltige Liste mit Spaltenköpfen anzeigen"), Margin = new Thickness(0, 0, 0, 8) };
        readonly NativeView _v;

        PlaylistColumnsDialog(NativeView v) : base(Window.GetWindow(v), L.T("Playlist-Spalten"), 520)
        {
            _v = v;
            Hint(L.T("Die mehrspaltige Playlist ist eine Option; die bisherige Listenansicht bleibt Standard. Hier wählst du, welche Spalten sie zeigt und in welcher Reihenfolge. Genau diese Angaben liest der Screenreader pro Zeile vor, in dieser Reihenfolge. Leertaste schaltet die gewählte Spalte ein oder aus, Alt+Pfeil hoch und Alt+Pfeil runter verschieben sie. Steht „Status“ oder „Art“ ganz vorn, hörst du sofort, ob zum Beispiel eine Moderation folgt. Die Startzeit wird nicht automatisch vorgelesen, weil sie sich laufend ändert; sie steht in der Zeile und im Hilfetext."));
            _multi.IsChecked = v.Full?.Settings.PlaylistMulti ?? false;
            AutomationProperties.SetName(_multi, L.T("Playlist als mehrspaltige Liste anzeigen"));
            AutomationProperties.SetHelpText(_multi, L.T("Aus: die bisherige Listenansicht. Ein: Spaltenköpfe, und der Screenreader liest die gewählten Spalten in dieser Reihenfolge."));
            Body.Children.Add(_multi);
            var chosen = PlaylistColumnIds.Parse(v.Full?.Settings.PlaylistColumns);
            foreach (var id in chosen) _items.Add(new Entry { Id = id, On = true });
            foreach (var id in PlaylistColumnIds.All) if (!chosen.Contains(id)) _items.Add(new Entry { Id = id });
            _list.Named(L.T("Spalten"), L.T("Leertaste schaltet die Spalte ein oder aus, Alt+Pfeil hoch oder runter verschiebt sie."));
            _list.PreviewKeyDown += (_, e) =>
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
                if (key == Key.Space && !alt) { e.Handled = true; Toggle(); }
                else if (alt && key == Key.Up) { e.Handled = true; Move(-1); }
                else if (alt && key == Key.Down) { e.Handled = true; Move(1); }
            };
            _list.MouseDoubleClick += (_, __) => Toggle();
            Body.Children.Add(_list);

            var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(Small(L.T("Ein/aus"), L.T("Spalte ein- oder ausschalten"), Toggle));
            row.Children.Add(Small(L.T("Nach oben"), L.T("Spalte weiter nach vorn"), () => Move(-1)));
            row.Children.Add(Small(L.T("Nach unten"), L.T("Spalte weiter nach hinten"), () => Move(1)));
            row.Children.Add(Small(L.T("Standard"), L.T("Standardspalten und -reihenfolge wiederherstellen"), Reset));
            Body.Children.Add(row);

            FootBtn(L.T("Abbrechen"), Close, cancel: true);
            FootBtn(L.T("Übernehmen"), Apply, primary: true);
            Fill(0);
            Loaded += (_, __) => FocusItem(0);
        }

        static Button Small(string text, string tip, Action click)
        {
            var b = new Wpf.Ui.Controls.Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 5, 12, 5) };
            AutomationProperties.SetName(b, tip);
            b.Click += (_, __) => click();
            return b;
        }

        string NameOf(int i)
        {
            var e = _items[i];
            return NativeView.PlaylistColumnName(e.Id) + ", " + L.T(e.On ? "angezeigt" : "ausgeblendet") + L.F(", Position {0} von {1}", i + 1, _items.Count);
        }

        void Fill(int select)
        {
            _list.Items.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                var li = new ListBoxItem { Content = (_items[i].On ? "☑  " : "☐  ") + NativeView.PlaylistColumnName(_items[i].Id), Padding = new Thickness(8, 6, 8, 6) };
                AutomationProperties.SetName(li, NameOf(i));
                _list.Items.Add(li);
            }
            _list.SelectedIndex = Math.Max(0, Math.Min(select, _items.Count - 1));
        }

        void FocusItem(int i)
        {
            if (i < 0 || i >= _list.Items.Count) return;
            _list.SelectedIndex = i;
            _list.UpdateLayout();
            (_list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem)?.Focus();
        }

        void Toggle()
        {
            int i = _list.SelectedIndex; if (i < 0) return;
            if (_items[i].On && _items.Count(x => x.On) == 1) { _v.Say(L.T("Mindestens eine Spalte muss angezeigt bleiben."), true); return; }
            _items[i].On = !_items[i].On;
            Fill(i); FocusItem(i);
            _v.Say(NativeView.PlaylistColumnName(_items[i].Id) + ": " + L.T(_items[i].On ? "angezeigt" : "ausgeblendet"), true);
        }

        void Move(int d)
        {
            int i = _list.SelectedIndex, j = i + d;
            if (i < 0 || j < 0 || j >= _items.Count) { _v.Say(L.T(d < 0 ? "Schon ganz oben" : "Schon ganz unten"), true); return; }
            var t = _items[i]; _items[i] = _items[j]; _items[j] = t;
            Fill(j); FocusItem(j);
            _v.Say(L.F("{0}, Position {1} von {2}", NativeView.PlaylistColumnName(_items[j].Id), j + 1, _items.Count), true);
        }

        void Reset()
        {
            _items.Clear();
            foreach (var id in PlaylistColumnIds.Default) _items.Add(new Entry { Id = id, On = true });
            foreach (var id in PlaylistColumnIds.All) if (!PlaylistColumnIds.Default.Contains(id)) _items.Add(new Entry { Id = id });
            Fill(0); FocusItem(0);
            _v.Say(L.T("Standardspalten wiederhergestellt."), true);
        }

        void Apply()
        {
            var on = _items.Where(x => x.On).Select(x => x.Id).ToList();
            if (on.Count == 0) { _v.Say(L.T("Mindestens eine Spalte muss angezeigt bleiben."), true); return; }
            var spec = string.Join(",", on);
            _v.SetPlaylistColumns(string.Join(",", PlaylistColumnIds.Default) == spec ? "" : spec, _multi.IsChecked == true);
            Close();
        }

        public static void Show(NativeView v) => new PlaylistColumnsDialog(v).ShowDialog();
    }
}
