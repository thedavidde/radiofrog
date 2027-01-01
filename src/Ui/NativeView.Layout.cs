using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    /// <summary>„Fenster anpassen“: Bereiche per Maus oder Tastatur verschieben und in der Größe ändern, Anordnung wird gemerkt.</summary>
    public sealed partial class NativeView
    {
        bool _editing;
        string _editBackup;          // gespeicherte Anordnung beim Start (für Abbrechen)
        Dictionary<string, CellRect> _work;
        Border _editBar;

        static string PaneTitle(string k)
        {
            switch (k)
            {
                case "players": return "Player";
                case "playlist": return "Playlist";
                case "carts": return "Cartwall";
                case "library": return L.T("Bibliothek");
                default: return L.T("Mischpult");
            }
        }

        bool MixerOn => Full?.Settings.ShowMixer ?? true;

        /// <summary>Gespeicherte Anordnung anwenden (auch nach jedem „full“ der Engine); im Bearbeitungsmodus nicht stören.</summary>
        void ApplyLayout()
        {
            if (_editing || _host == null) return;
            var parsed = PaneLayout.Parse(Full?.Settings.UiLayout, MixerOn);
            _host.MixerVisible = MixerOn;
            if (parsed != null) { _host.Cells = parsed; _host.Custom = true; }
            else _host.Custom = false;
        }

        void EditLayout()
        {
            if (_editing) return;
            if (_simple) { Say(L.T("In der Einfachen Ansicht gibt es nur Playlist und laufenden Titel. Zum Anpassen zuerst die Einfache Ansicht beenden."), true); return; }
            if (Full == null) return;
            _editBackup = Full.Settings.UiLayout ?? "";
            bool mixer = MixerOn;
            // Ausgangslage: gespeicherte Anordnung, sonst die aktuell sichtbare Standardanordnung auf das Raster übertragen
            var start = PaneLayout.Parse(_editBackup, mixer);
            if (start == null)
            {
                var size = new Size(_host.ActualWidth, _host.ActualHeight);
                var def = PaneLayout.Default(mixer);
                var rects = _host.CurrentRects();
                var conv = new Dictionary<string, CellRect>(def);
                foreach (var k in PaneLayout.Keys) if (rects.TryGetValue(k, out var r)) conv[k] = _host.RectToCell(r, size);
                foreach (var k in PaneLayout.Keys) { var m = PaneLayout.Min(k); var c = conv[k]; if (c.W < m.W) c.W = m.W; if (c.H < m.H) c.H = m.H; conv[k] = c; }
                start = PaneLayout.Valid(conv, mixer) ? conv : def;
            }
            _work = start;
            _editing = true;
            _host.MixerVisible = mixer;
            _host.Cells = _work; _host.Custom = true;
            foreach (var k in PaneLayout.Keys)
            {
                var pane = _host.Pane(k);
                if (pane == null) continue;
                pane.IsEnabled = false; // kein Tab/Klick in die darunterliegenden Bedienelemente
                if (pane.Visibility == Visibility.Collapsed) continue;
                var key = k;
                var f = new EditFrame(_host, key, PaneTitle(key), kk => _work[kk], (kk, r) => SetCells(kk, r), t => Say(t, true));
                _host.Frames[key] = f; _host.Children.Add(f);
            }
            BuildEditBar();
            _host.Children.Add(_editBar); _host.Bar = _editBar;
            _host.InvalidateMeasure();
            Say(L.T("Fenster anpassen. Pfeiltasten verschieben den gewählten Bereich, Umschalt plus Pfeiltasten ändern seine Größe, Strg macht größere Schritte. Tab wechselt den Bereich. Enter speichert, Escape bricht ab."), true);
            Dispatcher.BeginInvoke((Action)(() => { var first = _host.Frames.Values.FirstOrDefault(); first?.Focus(); }), DispatcherPriority.Input);
        }

        void BuildEditBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = L.T("Fenster anpassen"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 14, 0), Foreground = Brushes.White });
            row.Children.Add(UiKit.Btn(L.T("Fertig"), null, L.T("Anordnung speichern"), () => EndEdit(true)));
            row.Children.Add(UiKit.Btn(L.T("Standard"), null, L.T("Standardanordnung wiederherstellen"), ResetLayout));
            row.Children.Add(UiKit.Btn(L.T("Abbrechen"), null, L.T("Änderungen verwerfen"), () => EndEdit(false)));
            foreach (var b in row.Children.OfType<Button>()) b.Margin = new Thickness(4, 0, 0, 0);
            _editBar = new Border { Child = row, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x18, 0x1E)), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)) };
            AutomationProperties.SetName(_editBar, L.T("Fenster anpassen"));
        }

        bool SetCells(string key, CellRect r)
        {
            var n = PaneLayout.TrySet(_work, key, r, MixerOn);
            if (n == null) return false;
            _work = n; _host.Cells = _work;
            foreach (var f in _host.Frames.Values) f.Refresh();
            return true;
        }

        void ResetLayout()
        {
            if (!_editing) return;
            _work = PaneLayout.Default(MixerOn); _host.Cells = _work;
            foreach (var f in _host.Frames.Values) f.Refresh();
            Say(L.T("Standardanordnung. Mit Fertig speichern."), true);
        }

        void EndEdit(bool save)
        {
            if (!_editing) return;
            _editing = false;
            foreach (var f in _host.Frames.Values) _host.Children.Remove(f);
            _host.Frames.Clear();
            if (_editBar != null) _host.Children.Remove(_editBar);
            _host.Bar = null; _editBar = null;
            foreach (var k in PaneLayout.Keys) { var p = _host.Pane(k); if (p != null) p.IsEnabled = true; }
            string json = "";
            if (save)
            {
                var def = PaneLayout.Default(MixerOn);
                bool isDefault = PaneLayout.Keys.All(k => _work[k].ToString() == def[k].ToString());
                json = isDefault ? "" : PaneLayout.ToJson(_work);
                if (Full != null) Full.Settings.UiLayout = json;
                Send(new { type = "ui.prefs", uiLayout = json });
            }
            else json = _editBackup ?? "";
            var parsed = PaneLayout.Parse(json, MixerOn);
            if (parsed != null) { _host.Cells = parsed; _host.Custom = true; } else _host.Custom = false;
            _host.InvalidateMeasure();
            Say(save ? L.T("Anordnung gespeichert.") : L.T("Abgebrochen. Anordnung unverändert."), true);
            Dispatcher.BeginInvoke((Action)(() => FocusArea("playlist")), DispatcherPriority.Input);
        }

        /// <summary>Tasten im Bearbeitungsmodus. true = verarbeitet.</summary>
        bool EditKey(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;
            if (alt) return false;
            if (key == Key.Escape) { e.Handled = true; EndEdit(false); return true; }
            var f = Keyboard.FocusedElement as EditFrame;
            if (f == null) { if (key == Key.Enter && !(Keyboard.FocusedElement is Button)) { e.Handled = true; EndEdit(true); return true; } return false; }
            if (key == Key.Enter) { e.Handled = true; EndEdit(true); return true; }
            int dx = 0, dy = 0;
            switch (key)
            {
                case Key.Left: dx = -1; break;
                case Key.Right: dx = 1; break;
                case Key.Up: dy = -1; break;
                case Key.Down: dy = 1; break;
                default: return false;
            }
            e.Handled = true;
            int step = ctrl ? 3 : 1;
            var cur = _work[f.Key];
            // Ziel mit der gewünschten Schrittweite, bei Hindernis kleinere Schritte versuchen
            for (int st = step; st >= 1; st--)
            {
                var n = shift ? new CellRect(cur.X, cur.Y, cur.W + dx * st, cur.H + dy * st) : new CellRect(cur.X + dx * st, cur.Y + dy * st, cur.W, cur.H);
                if (SetCells(f.Key, n))
                {
                    var cov = PaneLayout.Covered(_work, f.Key, MixerOn);
                    Say(PaneLayout.Describe(f.Title, n) + (cov.Count > 0 ? ". " + L.F("Überdeckt {0}", string.Join(", ", cov.Select(PaneTitle))) : ""), true);
                    return true;
                }
            }
            var target = shift ? new CellRect(cur.X, cur.Y, cur.W + dx, cur.H + dy) : new CellRect(cur.X + dx, cur.Y + dy, cur.W, cur.H);
            string why;
            var m = PaneLayout.Min(f.Key);
            if (shift && (target.W < m.W || target.H < m.H)) why = L.T("Kleiner geht nicht");
            else if (target.X < 0 || target.Y < 0 || target.Right > PaneLayout.Cols || target.Bottom > PaneLayout.Rows) why = L.T("Am Rand des Fensters");
            else why = L.T("Nicht möglich");
            Say(why, true);
            return true;
        }
    }
}
