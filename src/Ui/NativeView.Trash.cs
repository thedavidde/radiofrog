using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Newtonsoft.Json;

namespace Radiofrog.Ui
{
    /// <summary>Papierkorb neben der Bibliothek: entfernte Playlist-Titel landen hier und lassen sich
    /// per Ziehen in Playlist, Player oder Cartwall zurückholen.</summary>
    public sealed partial class NativeView
    {
        readonly ObservableCollection<LibRow> _trashRows = new ObservableCollection<LibRow>();
        ListBox _trashList;
        TabItem _tabTrash;
        TextBlock _trashEmpty;
        static string TrashFile => global::Radiofrog.Core.Engine.TrashFile;

        FrameworkElement BuildTrashTab()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            bar.Children.Add(UiKit.Btn(global::Radiofrog.Core.L.T("Papierkorb leeren"), null, global::Radiofrog.Core.L.T("Alle Titel endgültig aus dem Papierkorb entfernen. Die Dateien selbst bleiben erhalten."), () =>
            {
                if (_trashRows.Count == 0) return;
                _trashRows.Clear(); SaveTrash(); UpdateTrashUi(); Say(global::Radiofrog.Core.L.T("Papierkorb geleert"));
            }));
            g.Children.Add(bar);
            _trashList = MakeList(_trashRows, global::Radiofrog.Core.L.T("Papierkorb"), global::Radiofrog.Core.L.T("Eingabe legt den Titel zurück in die Playlist, Entf entfernt ihn endgültig aus dem Papierkorb. Titel lassen sich auch in die Playlist, den Player oder auf eine Cart-Taste ziehen."));
            Grid.SetRow(_trashList, 1); g.Children.Add(_trashList);
            _trashEmpty = new TextBlock { Text = global::Radiofrog.Core.L.T("Der Papierkorb ist leer.\nTitel aus der Playlist hierher ziehen."), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _trashEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            Grid.SetRow(_trashEmpty, 1); g.Children.Add(_trashEmpty);
            _trashRows.CollectionChanged += (_, __) => UpdateTrashUi();

            _tabTrash = new TabItem { Header = global::Radiofrog.Core.L.T("Papierkorb"), Content = g, AllowDrop = true };
            _tabTrash.DragOver += (_, e) => { e.Effects = DropKind(e) == "pl" ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            _tabTrash.Drop += (_, e) =>
            {
                if (DropKind(e) == "pl") { var id = (string)e.Data.GetData("radiolist/pl"); TrashPlaylistItems(new List<string> { id }); }
                e.Handled = true;
            };
            LoadTrash();
            UpdateTrashUi();
            return _tabTrash;
        }

        void ApplyTrashVisibility()
        {
            if (_tabTrash == null || Full == null) return;
            bool on = Full.Settings.TrashEnabled;
            _tabTrash.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on && _tabs.SelectedItem == _tabTrash) _tabs.SelectedItem = _tabLib;
        }

        void UpdateTrashUi()
        {
            if (_trashEmpty != null) UiKit.Vis(_trashEmpty, _trashRows.Count == 0);
            if (_tabTrash != null) _tabTrash.Header = _trashRows.Count == 0 ? global::Radiofrog.Core.L.T("Papierkorb") : global::Radiofrog.Core.L.T("Papierkorb") + " (" + _trashRows.Count + ")";
        }

        /// <summary>Playlist-Einträge entfernen und im Papierkorb ablegen.</summary>
        void TrashPlaylistItems(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return;
            if (Full?.Settings.TrashEnabled == false)
            {
                Send(new { type = "playlist.remove", ids });
                Say(ids.Count == 1 ? global::Radiofrog.Core.L.T("Eintrag entfernt") : ids.Count + global::Radiofrog.Core.L.T(" Einträge entfernt"));
                return;
            }
            foreach (var id in ids)
            {
                var t = Full?.Playlist.FirstOrDefault(x => x.Id == id)?.T;
                if (t == null || string.IsNullOrEmpty(t.Path)) continue;
                var old = _trashRows.FirstOrDefault(r => string.Equals(r.Path, t.Path, StringComparison.OrdinalIgnoreCase));
                if (old != null) _trashRows.Remove(old);
                _trashRows.Insert(0, new LibRow { Path = t.Path, Title = t.Title, Artist = t.Artist, Type = t.Type ?? "music", Dur = t.Dur });
            }
            while (_trashRows.Count > 200) _trashRows.RemoveAt(_trashRows.Count - 1);
            SaveTrash();
            Send(new { type = "playlist.remove", ids });
            Say(ids.Count == 1 ? global::Radiofrog.Core.L.T("Eintrag in den Papierkorb gelegt") : ids.Count + global::Radiofrog.Core.L.T(" Einträge in den Papierkorb gelegt"));
        }

        void TrashKeys(KeyEventArgs e)
        {
            var rows = _trashList.SelectedItems.OfType<LibRow>().ToList();
            if (rows.Count == 0) return;
            if (e.Key == Key.Delete)
            {
                e.Handled = true;
                int i = _trashList.SelectedIndex;
                RemoveFromTrash(rows);
                if (_trashRows.Count > 0) { _trashList.SelectedIndex = Math.Min(i, _trashRows.Count - 1); FocusList(_trashList); }
                Say(global::Radiofrog.Core.L.T("Endgültig entfernt"));
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                Send(new { type = "playlist.add", paths = rows.Select(r => r.Path).ToList(), index = shift ? NextInsertIndex() : -1 });
                RemoveFromTrash(rows);
                Say(shift ? global::Radiofrog.Core.L.T("Als Nächstes eingefügt") : global::Radiofrog.Core.L.T("An die Playlist angehängt"));
            }
        }

        void RemoveFromTrash(IEnumerable<LibRow> rows)
        {
            foreach (var r in rows.ToList()) _trashRows.Remove(r);
            SaveTrash();
        }

        void SaveTrash()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TrashFile));
                File.WriteAllText(TrashFile, JsonConvert.SerializeObject(_trashRows.Select(r => new { r.Path, r.Title, r.Artist, r.Type, r.Dur })));
            }
            catch { }
        }

        void LoadTrash()
        {
            try
            {
                if (!File.Exists(TrashFile)) return;
                var list = JsonConvert.DeserializeObject<List<LibRow>>(File.ReadAllText(TrashFile));
                foreach (var r in list ?? new List<LibRow>()) if (!string.IsNullOrEmpty(r.Path)) _trashRows.Add(r);
            }
            catch { }
        }
    }
}
