using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using L = global::Radiofrog.Core.L;

namespace Radiofrog.Ui
{
    /// <summary>
    /// Musikdatenbank: suchen, filtern, Angaben bearbeiten, Titel in die Playlist legen.
    /// Die Treffer stehen in einer Tabelle mit Spaltenüberschriften – Screenreader lesen Zelle für Zelle.
    /// </summary>
    public sealed class MusicDbDialog : Dlg
    {
        public static MusicDbDialog Current;

        public sealed class Choice
        {
            public string Id { get; set; }
            public string Text { get; set; }
            public override string ToString() => Text;
        }

        public sealed class Row
        {
            public JObject Src;
            public string Path => (string)Src["path"];
            public string Artist => (string)Src["artist"] ?? "";
            public string Title => (string)Src["title"] ?? "";
            public string Album => (string)Src["album"] ?? "";
            public string Genre => (string)Src["genre"] ?? "";
            public string Year => Num("year");
            public string Bpm => Num("bpm");
            public string Dur => Fmt.Time((double?)Src["dur"] ?? 0);
            public string Mood => (string)Src["mood"] ?? "";
            public string Rating => ((int?)Src["rating"] ?? 0).ToString();
            public string Plays => ((int?)Src["plays"] ?? 0).ToString();
            public string Last => (string)Src["last"] ?? "";
            string Num(string k) { var v = (double?)Src[k] ?? 0; return v > 0 ? ((int)v).ToString() : ""; }
            /// <summary>Zeilenname für Screenreader.</summary>
            public override string ToString() => (Artist.Length > 0 ? Artist + " – " : "") + Title + (Album.Length > 0 ? ", " + Album : "") + (Genre.Length > 0 ? ", " + Genre : "");
        }

        static List<Choice> Kinds() => new List<Choice>
        {
            new Choice { Id = "", Text = L.T("Alle Arten") }, new Choice { Id = "music", Text = L.T("Musik") }, new Choice { Id = "jingle", Text = "Jingle" },
            new Choice { Id = "ad", Text = L.T("Werbung") }, new Choice { Id = "news", Text = L.T("Nachrichten") }, new Choice { Id = "voice", Text = L.T("Wort") },
        };
        static List<Choice> Sorts() => new List<Choice>
        {
            new Choice { Id = "artist", Text = L.T("Interpret") }, new Choice { Id = "title", Text = L.T("Titel") }, new Choice { Id = "album", Text = L.T("Album") }, new Choice { Id = "genre", Text = L.T("Genre") },
            new Choice { Id = "year", Text = L.T("Jahr") }, new Choice { Id = "bpm", Text = L.T("Tempo (BPM)") }, new Choice { Id = "duration", Text = L.T("Dauer") },
            new Choice { Id = "plays", Text = L.T("Anzahl Spielungen") }, new Choice { Id = "last", Text = L.T("Zuletzt gespielt") }, new Choice { Id = "rating", Text = L.T("Bewertung") },
        };

        readonly NativeView _v;
        readonly TextBox _q, _yFrom, _yTo, _rest, _rating;
        readonly ComboBox _kind, _genre, _mood, _sort;
        readonly CheckBox _never, _desc;
        readonly TextBlock _status;
        readonly DataGrid _grid;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        List<string> _fields = new List<string>();
        bool _loading = true;
        string _sortKey = "artist";

        MusicDbDialog(NativeView v) : base(Window.GetWindow(v), L.T("Musikdatenbank"), 1100)
        {
            _v = v; Current = this;
            SizeToContent = SizeToContent.Manual; Height = 760; MinHeight = 520;
            Hint(L.T("Durchsucht alle Titel deiner Bibliothek. Die Suche schaut in Interpret, Titel, Album, Genre, Jahr, Stimmung, Kommentar und eigenen Feldern. Enter in der Liste legt die markierten Titel in die Playlist, F2 bearbeitet sie."));
            _q = Field(L.T("_Suche"), new TextBox());
            _q.TextChanged += (_, __) => Later();
            _q.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(true); } else if (e.Key == Key.Down && _grid.Items.Count > 0) { e.Handled = true; FocusGrid(); } };

            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            Body.Children.Add(g);
            _kind = Combo(L.T("_Art"), Kinds(), g, 0, 0);
            _genre = Combo(L.T("_Genre"), new List<Choice> { new Choice { Id = "", Text = L.T("Alle Genres") } }, g, 1, 0);
            _mood = Combo(L.T("Stimmu_ng"), new List<Choice> { new Choice { Id = "", Text = L.T("Alle Stimmungen") } }, g, 2, 0);
            _yFrom = Small(L.T("Jahr _von (0 = egal)"), g, 3, 0);
            _yTo = Small(L.T("Jahr _bis (0 = egal)"), g, 0, 2);
            _rest = Small(L.T("Nicht gespielt seit … _Tagen (0 = egal)"), g, 1, 2);
            _rating = Small(L.T("Mindest-Bewertung (0–5)"), g, 2, 2);
            _sort = Combo(L.T("Sortieren _nach"), Sorts(), g, 3, 2);
            _sort.SelectionChanged += (_, __) => { if (_loading) return; _sortKey = (string)_sort.SelectedValue ?? "artist"; Later(); };
            var chk = new StackPanel { Orientation = Orientation.Horizontal };
            _never = Check(L.T("Nur noch nie gespielte Titel"), false); _never.Margin = new Thickness(0, 4, 20, 4); _never.Click += (_, __) => Later();
            _desc = Check(L.T("Absteigend sortieren"), false); _desc.Click += (_, __) => Later();
            chk.Children.Add(_never); chk.Children.Add(_desc);
            Body.Children.Add(chk);

            _status = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(_status, L.T("Ergebnis"));
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
            Body.Children.Add(_status);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, CanUserAddRows = false, CanUserDeleteRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None, Height = 330, CanUserSortColumns = true,
                SelectionUnit = DataGridSelectionUnit.FullRow, Margin = new Thickness(0, 0, 0, 6),
            };
            AutomationProperties.SetName(_grid, L.T("Treffer"));
            AutomationProperties.SetHelpText(_grid, L.T("Enter legt die markierten Titel in die Playlist, F2 öffnet die Angaben zum Bearbeiten."));
            void Col(string head, string bind, string sort, double w, bool right = false)
            {
                var c = new DataGridTextColumn { Header = head, Binding = new System.Windows.Data.Binding(bind), Width = w, SortMemberPath = sort };
                if (right) c.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right), new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0)) } };
                _grid.Columns.Add(c);
            }
            Col(L.T("Interpret"), "Artist", "artist", 170); Col(L.T("Titel"), "Title", "title", 200); Col(L.T("Album"), "Album", "album", 150); Col(L.T("Genre"), "Genre", "genre", 100);
            Col(L.T("Jahr"), "Year", "year", 60, true); Col(L.T("BPM"), "Bpm", "bpm", 60, true); Col(L.T("Dauer"), "Dur", "duration", 70, true); Col(L.T("Stimmung"), "Mood", null, 100);
            Col(L.T("Bewertung"), "Rating", "rating", 90, true); Col(L.T("Gespielt"), "Plays", "plays", 80, true); Col(L.T("Zuletzt gespielt"), "Last", "last", 140);
            _grid.Sorting += (_, e) =>
            {
                e.Handled = true;
                var key = e.Column.SortMemberPath; if (string.IsNullOrEmpty(key)) return;
                bool desc = key == _sortKey && !_desc.IsChecked.GetValueOrDefault();
                _loading = true; _sortKey = key; _sort.SelectedValue = key; _desc.IsChecked = desc; _loading = false;
                Search(true);
            };
            _grid.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject d && FindRow(d) != null) AddSelected(); };
            _grid.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; AddSelected(); }
                else if (e.Key == Key.F2) { e.Handled = true; EditSelected(); }
            };
            Body.Children.Add(_grid);

            var tools = new WrapPanel();
            Body.Children.Add(tools);
            Btn(tools, L.T("In Playlist einlegen"), L.T("Legt die markierten Titel ans Ende der Playlist. Enter"), AddSelected);
            Btn(tools, L.T("Bearbeiten …"), L.T("Ändert Titel, Interpret, Album, Genre, Jahr, Tempo, Stimmung, Bewertung und eigene Felder der markierten Titel. F2"), EditSelected);
            Btn(tools, L.T("Neu einlesen"), L.T("Liest alle Bibliotheksordner neu ein. Stimmung, Bewertung und Spielzähler bleiben erhalten."), () => { _v.Send(new { type = "library.rescan" }); _v.Toast(L.T("Bibliothek wird neu eingelesen …")); var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) }; t.Tick += (_, __) => { t.Stop(); Search(false); }; t.Start(); });
            Btn(tools, L.T("Filter zurücksetzen"), L.T("Setzt Suche und alle Filter zurück"), Reset);
            FootBtn(L.T("Schließen"), Close, cancel: true);

            _timer.Tick += (_, __) => { _timer.Stop(); Search(true); };
            _loading = false;
            Loaded += (_, __) => { Search(false); _q.Focus(); };
            Closed += (_, __) => { _timer.Stop(); if (Current == this) Current = null; };
        }

        ComboBox Combo(string label, List<Choice> items, Grid g, int col, int row)
        {
            var l = new Label { Content = label, Padding = new Thickness(0), Margin = new Thickness(0, 4, 8, 2) };
            var c = new ComboBox { ItemsSource = items, SelectedValuePath = "Id", DisplayMemberPath = "Text", SelectedIndex = 0, Margin = new Thickness(0, 0, 8, 4) };
            l.Target = c; AutomationProperties.SetName(c, label.Replace("_", "")); AutomationProperties.SetLabeledBy(c, l);
            Grid.SetColumn(l, col); Grid.SetRow(l, row); Grid.SetColumn(c, col); Grid.SetRow(c, row + 1);
            while (g.RowDefinitions.Count < row + 2) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(l); g.Children.Add(c);
            c.SelectionChanged += (_, __) => Later();
            return c;
        }

        TextBox Small(string label, Grid g, int col, int row)
        {
            var l = new Label { Content = label, Padding = new Thickness(0), Margin = new Thickness(0, 4, 8, 2) };
            var t = new TextBox { Text = "0", Margin = new Thickness(0, 0, 8, 4), HorizontalContentAlignment = HorizontalAlignment.Right };
            l.Target = t; AutomationProperties.SetName(t, label.Replace("_", "")); AutomationProperties.SetLabeledBy(t, l);
            Grid.SetColumn(l, col); Grid.SetRow(l, row); Grid.SetColumn(t, col); Grid.SetRow(t, row + 1);
            while (g.RowDefinitions.Count < row + 2) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(l); g.Children.Add(t);
            t.TextChanged += (_, __) => Later();
            return t;
        }

        void Btn(Panel into, string text, string tip, Action click)
        {
            var b = new Wpf.Ui.Controls.Button { Content = text, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(12, 6, 12, 6) };
            AutomationProperties.SetHelpText(b, tip); b.ToolTip = tip; b.Click += (_, __) => click(); into.Children.Add(b);
        }

        static DependencyObject FindRow(DependencyObject d)
        {
            while (d != null && !(d is DataGridRow)) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            return d;
        }

        void FocusGrid()
        {
            if (_grid.SelectedIndex < 0 && _grid.Items.Count > 0) _grid.SelectedIndex = 0;
            _grid.Focus();
            if (_grid.SelectedItem != null) { _grid.ScrollIntoView(_grid.SelectedItem); (_grid.ItemContainerGenerator.ContainerFromItem(_grid.SelectedItem) as DataGridRow)?.Focus(); }
        }

        void Later() { if (_loading) return; _timer.Stop(); _timer.Start(); }

        static int Int(TextBox t) => int.TryParse((t.Text ?? "").Trim(), out var n) ? Math.Max(0, n) : 0;

        void Reset()
        {
            _loading = true;
            _q.Text = ""; _kind.SelectedIndex = 0; _genre.SelectedIndex = 0; _mood.SelectedIndex = 0;
            _yFrom.Text = _yTo.Text = _rest.Text = _rating.Text = "0"; _never.IsChecked = false; _desc.IsChecked = false; _sort.SelectedValue = "artist"; _sortKey = "artist";
            _loading = false;
            Search(true); _q.Focus();
        }

        void Search(bool speak)
        {
            _sortKey = (string)_sort.SelectedValue ?? "artist";
            var msg = new JObject
            {
                ["type"] = "music.query", ["q"] = _q.Text ?? "", ["kind"] = (string)_kind.SelectedValue ?? "", ["genre"] = (string)_genre.SelectedValue ?? "", ["mood"] = (string)_mood.SelectedValue ?? "",
                ["yearFrom"] = Int(_yFrom), ["yearTo"] = Int(_yTo), ["restDays"] = Int(_rest), ["minRating"] = Math.Min(5, Int(_rating)), ["never"] = _never.IsChecked == true,
                ["sort"] = _sortKey, ["desc"] = _desc.IsChecked == true,
            };
            _v.Request(msg, m => Got(m, speak));
        }

        void Facet(ComboBox c, string first, JArray values)
        {
            var cur = (string)c.SelectedValue ?? "";
            var list = new List<Choice> { new Choice { Id = "", Text = first } };
            foreach (var x in values ?? new JArray()) list.Add(new Choice { Id = (string)x, Text = (string)x });
            _loading = true; c.ItemsSource = list; c.SelectedValue = list.Any(x => x.Id == cur) ? cur : ""; if (c.SelectedIndex < 0) c.SelectedIndex = 0; _loading = false;
        }

        void Got(JObject m, bool speak)
        {
            _fields = ((m["fields"] as JArray) ?? new JArray()).Select(x => (string)x).ToList();
            Facet(_genre, L.T("Alle Genres"), m["genres"] as JArray);
            Facet(_mood, L.T("Alle Stimmungen"), m["moods"] as JArray);
            var rows = ((m["items"] as JArray) ?? new JArray()).Select(x => new Row { Src = (JObject)x }).ToList();
            _grid.ItemsSource = rows;
            int total = (int?)m["total"] ?? 0, n = rows.Count;
            string text = total == 0 ? L.T("Die Bibliothek ist leer. Unter Einstellungen › Bibliothek Musikordner hinzufügen.")
                : (bool?)m["scanning"] == true ? L.F("{0} Treffer. Die Bibliothek wird noch eingelesen ({1}).", n, (string)m["status"])
                : n >= 1000 ? L.F("Mehr als {0} Treffer von {1} Titeln – Suche oder Filter eingrenzen.", n, total)
                : L.F("{0} Treffer von {1} Titeln", n, total);
            _status.Text = text;
            if (n > 0) _grid.SelectedIndex = 0;
            if (speak && _q.IsKeyboardFocusWithin) _v.Say(text);
        }

        List<Row> Selected() => _grid.SelectedItems.OfType<Row>().ToList();

        void AddSelected()
        {
            var sel = Selected();
            if (sel.Count == 0) { _v.Say(L.T("Nichts markiert")); return; }
            _v.Send(new { type = "playlist.add", paths = sel.Select(x => x.Path).ToList(), index = -1 });
            _v.Say(sel.Count > 1 ? L.F("{0} Titel in die Playlist gelegt", sel.Count) : L.F("{0} in die Playlist gelegt", sel[0].Title));
        }

        void EditSelected()
        {
            var sel = Selected();
            if (sel.Count == 0) { _v.Say(L.T("Nichts markiert")); return; }
            new MusicEditDialog(this, _v, sel, _fields, () => Search(false)).ShowDialog();
        }

        public static void Show(NativeView v)
        {
            if (Current != null) { Current.Activate(); return; }
            new MusicDbDialog(v).Show();
        }
    }

    /// <summary>Angaben eines oder mehrerer Titel ändern. Bei mehreren gilt: leer gelassene Felder bleiben unverändert.</summary>
    public sealed class MusicEditDialog : Dlg
    {
        readonly NativeView _v;
        readonly List<MusicDbDialog.Row> _sel;
        readonly bool _multi;
        readonly Dictionary<string, TextBox> _e = new Dictionary<string, TextBox>();
        readonly Dictionary<string, TextBox> _custom = new Dictionary<string, TextBox>();
        readonly ComboBox _rating;
        readonly CheckBox _write;
        readonly Action _done;

        public MusicEditDialog(Window owner, NativeView v, List<MusicDbDialog.Row> sel, List<string> fields, Action done)
            : base(owner, sel.Count == 1 ? L.T("Titel bearbeiten") : L.F("{0} Titel bearbeiten", sel.Count), 560)
        {
            _v = v; _sel = sel; _multi = sel.Count > 1; _done = done;
            var one = sel[0].Src;
            if (_multi) Hint(L.T("Nur ausgefüllte Felder werden bei allen markierten Titeln geändert. Leere Felder bleiben, wie sie sind."));
            string Val(string k) { var t = one[k]; if (t == null || t.Type == JTokenType.Null) return ""; if (k == "year" || k == "bpm") { var d = (double)t; return d > 0 ? ((int)d).ToString() : ""; } return (string)t ?? ""; }
            foreach (var (key, label) in new[] { ("title", L.T("_Titel")), ("artist", L.T("_Interpret")), ("album", L.T("_Album")), ("genre", L.T("_Genre")), ("year", L.T("_Jahr")), ("bpm", L.T("Tempo (_BPM)")), ("mood", L.T("_Stimmung")), ("comment", L.T("_Kommentar")) })
            {
                if (key == "title" && _multi) continue;
                _e[key] = Field(label, new TextBox { Text = _multi ? "" : Val(key) });
            }
            var items = new List<MusicDbDialog.Choice> { new MusicDbDialog.Choice { Id = "", Text = L.T("(unverändert)") } };
            for (int i = 0; i <= 5; i++) items.Add(new MusicDbDialog.Choice { Id = i.ToString(), Text = i.ToString() });
            _rating = Field(L.T("_Bewertung (0 bis 5)"), new ComboBox { ItemsSource = items, SelectedValuePath = "Id", DisplayMemberPath = "Text" });
            _rating.SelectedValue = _multi ? "" : (((int?)one["rating"]) ?? 0).ToString();
            foreach (var name in fields)
            {
                var cur = _multi ? "" : ((one["custom"] as JObject)?[name] != null ? (string)one["custom"][name] : "");
                _custom[name] = Field(name, new TextBox { Text = cur });
            }
            _write = Check(L.T("Änderungen auch in die Audiodatei schreiben (Titel, Interpret, Album, Genre, Jahr, Tempo, Kommentar)"), true, L.T("Stimmung, Bewertung und eigene Felder liegen immer nur in der Datenbank, nicht in der Datei."));
            Body.Children.Add(_write);
            Hint(L.T("Stimmung, Bewertung und eigene Felder liegen immer nur in der Datenbank, nicht in der Datei."));
            FootBtn(L.T("Speichern"), Save, primary: true);
            FootBtn(L.T("Abbrechen"), Close, cancel: true);
            Loaded += (_, __) => _e.Values.First().Focus();
        }

        void Save()
        {
            var patch = new Dictionary<string, string>();
            var one = _sel[0].Src;
            foreach (var kv in _e)
            {
                var v = kv.Value.Text.Trim();
                if (_multi) { if (v.Length > 0) patch[kv.Key] = v; continue; }
                var t = one[kv.Key]; string old = t == null || t.Type == JTokenType.Null ? "" : (kv.Key == "year" || kv.Key == "bpm") ? ((double)t > 0 ? ((int)(double)t).ToString() : "") : (string)t ?? "";
                if (v != old) patch[kv.Key] = v;
            }
            var r = (string)_rating.SelectedValue ?? "";
            if (r != "" && (_multi || r != (((int?)one["rating"]) ?? 0).ToString())) patch["rating"] = r;
            foreach (var kv in _custom)
            {
                var v = kv.Value.Text.Trim();
                if (_multi) { if (v.Length > 0) patch["c:" + kv.Key] = v; continue; }
                var old = (one["custom"] as JObject)?[kv.Key] != null ? (string)one["custom"][kv.Key] : "";
                if (v != old) patch["c:" + kv.Key] = v;
            }
            if (patch.Count == 0) { Close(); return; }
            var paths = _sel.Select(x => x.Path).ToList();
            var owner = Owner; bool write = _write.IsChecked == true;
            _v.Request(new JObject { ["type"] = "music.edit", ["paths"] = JArray.FromObject(paths), ["set"] = JObject.FromObject(patch), ["writeTags"] = write }, m =>
            {
                var errs = ((m["errors"] as JArray) ?? new JArray()).Select(x => (string)x).ToList();
                if (errs.Count > 0) MessageBox.Show(owner, L.T("Nicht alles konnte gespeichert werden:") + "\n" + string.Join("\n", errs.Take(6)), "Radiofrog");
                else _v.Say(L.F("{0} Titel gespeichert", (int?)m["changed"] ?? 0));
                _done();
            });
            Close();
        }
    }
}
