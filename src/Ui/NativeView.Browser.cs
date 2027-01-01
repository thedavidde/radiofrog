using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Ui
{
    public sealed partial class NativeView
    {
        TabControl _tabs;
        Pane _browserPane;
        TabItem _tabLib, _tabDir, _tabLog, _tabEnc;
        TextBox _libQ;
        ListBox _libList, _dirList, _logList;
        TextBlock _libStatus, _libEmpty, _dirPath;
        StackPanel _encList;
        readonly ObservableCollection<LibRow> _libRows = new ObservableCollection<LibRow>();
        readonly ObservableCollection<LibRow> _dirRows = new ObservableCollection<LibRow>();
        readonly ObservableCollection<LogRow> _logRows = new ObservableCollection<LogRow>();
        DispatcherTimer _searchTimer;
        TextBox _notes; TabItem _tabNotes; System.Windows.Threading.DispatcherTimer _notesTimer; bool _notesLoading;
        /// <summary>Reiter „Notizen“ ein-/ausblenden und Text vom Speicherstand übernehmen (nicht während des Tippens).</summary>
        void ApplyNotes()
        {
            if (_tabNotes == null || Full == null) return;
            bool show = Full.Settings.ShowNotes;
            _tabNotes.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show && _tabs.SelectedItem == _tabNotes) _tabs.SelectedItem = _tabLib;
            if (!_notes.IsKeyboardFocused && _notes.Text != (Full.Settings.NotesText ?? "")) { _notesLoading = true; _notes.Text = Full.Settings.NotesText ?? ""; _notesLoading = false; }
        }
        bool _dirLoaded;
        string _dirCurrent = "";

        FrameworkElement BuildBrowser()
        {
            var pane = new Pane(global::Radiofrog.Core.L.T("Bibliothek, Ordner und Protokoll"));
            _browserPane = pane;
            var g = new Grid();
            _tabs = new TabControl { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            _tabs.Named(global::Radiofrog.Core.L.T("Ansicht"), global::Radiofrog.Core.L.T("Strg+Tab wechselt zwischen Bibliothek, Ordner, Protokoll und Encoder."));

            // ── Bibliothek ──
            var lib = new Grid();
            lib.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lib.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var qRow = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            _libStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            _libStatus.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            DockPanel.SetDock(_libStatus, Dock.Right);
            qRow.Children.Add(_libStatus);
            _libQ = new Wpf.Ui.Controls.TextBox { PlaceholderText = global::Radiofrog.Core.L.T("Interpret oder Titel suchen …") };
            _libQ.Named(global::Radiofrog.Core.L.T("Bibliothek durchsuchen"), global::Radiofrog.Core.L.T("Pfeil runter springt in die Treffer."));
            _libQ.TextChanged += (_, __) => { _searchTimer.Stop(); _searchTimer.Start(); };
            _libQ.PreviewKeyDown += (_, e) => { if (e.Key == Key.Down && _libRows.Count > 0) { e.Handled = true; FocusList(_libList); } };
            qRow.Children.Add(_libQ);
            lib.Children.Add(qRow);
            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _searchTimer.Tick += (_, __) => { _searchTimer.Stop(); Search(); };
            _libList = MakeList(_libRows, global::Radiofrog.Core.L.T("Suchergebnisse"), global::Radiofrog.Core.L.T("Eingabe hängt an die Playlist an, Umschalt+Eingabe fügt als Nächstes ein. Kontextmenü-Taste für weitere Aktionen."));
            Grid.SetRow(_libList, 1); lib.Children.Add(_libList);
            _libEmpty = new TextBlock { TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _libEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            Grid.SetRow(_libEmpty, 1); lib.Children.Add(_libEmpty);
            _tabLib = new TabItem { Header = global::Radiofrog.Core.L.T("Bibliothek"), Content = lib };

            // ── Ordner ──
            var dir = new Grid();
            dir.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            dir.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _dirPath = new TextBlock { Margin = new Thickness(2, 6, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis, Text = global::Radiofrog.Core.L.T("Orte") };
            _dirPath.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            dir.Children.Add(_dirPath);
            _dirList = MakeList(_dirRows, global::Radiofrog.Core.L.T("Ordnerinhalt"), global::Radiofrog.Core.L.T("Eingabe öffnet einen Ordner oder hängt einen Titel an. Rücktaste geht eine Ebene höher."));
            Grid.SetRow(_dirList, 1); dir.Children.Add(_dirList);
            _tabDir = new TabItem { Header = global::Radiofrog.Core.L.T("Ordner"), Content = dir };

            // ── Protokoll ──
            var log = new DockPanel();
            var logTools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            logTools.Children.Add(UiKit.Btn(global::Radiofrog.Core.L.T("Protokoll-Ordner öffnen"), null, global::Radiofrog.Core.L.T("Sendeprotokoll im Explorer zeigen"), () => Send(new { type = "log.open" })));
            DockPanel.SetDock(logTools, Dock.Top);
            log.Children.Add(logTools);
            _logList = new ListBox { ItemsSource = _logRows, ItemTemplate = (DataTemplate)_tpl["LogRowTemplate"], ItemContainerStyle = (Style)_tpl["SpeakItem"], Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            _logList.Named(global::Radiofrog.Core.L.T("Zuletzt gesendet"));
            log.Children.Add(_logList);
            _tabLog = new TabItem { Header = global::Radiofrog.Core.L.T("Protokoll"), Content = log };

            // ── Encoder ──
            _encList = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetName(_encList, global::Radiofrog.Core.L.T("Encoder-Status"));
            _tabEnc = new TabItem { Header = "Encoder", Content = new ScrollViewer { Content = _encList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };

            // ── Notizen ──
            _notes = new TextBox { AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0), MinHeight = 120, Background = Brushes.Transparent };
            AutomationProperties.SetName(_notes, global::Radiofrog.Core.L.T("Notizen für die Sendung"));
            AutomationProperties.SetHelpText(_notes, global::Radiofrog.Core.L.T("Freier Text für deine Live-Sendung, zum Beispiel Ablauf, Namen oder Hinweise. Wird beim Tippen gespeichert. Ausblenden unter Ansicht, Notizen anzeigen."));
            _notesTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _notesTimer.Tick += (_, __) => { _notesTimer.Stop(); Send(new { type = "notes.save", text = _notes.Text }); };
            _notes.TextChanged += (_, __) => { if (_notesLoading) return; _notesTimer.Stop(); _notesTimer.Start(); };
            _notes.LostKeyboardFocus += (_, __) => { if (_notesTimer.IsEnabled) { _notesTimer.Stop(); Send(new { type = "notes.save", text = _notes.Text }); } };
            var notesBar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 6, 0, 0) };
            var notesHost = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(notesBar, Dock.Top); notesHost.Children.Add(notesBar); notesHost.Children.Add(_notes);
            _tabNotes = new TabItem { Header = global::Radiofrog.Core.L.T("Notizen"), Content = notesHost };
            _tabs.Items.Add(_tabLib); _tabs.Items.Add(_tabDir); _tabs.Items.Add(_tabLog); _tabs.Items.Add(_tabEnc); _tabs.Items.Add(BuildTrashTab()); _tabs.Items.Add(_tabNotes);
            _tabs.SelectionChanged += (_, e) =>
            {
                if (e.OriginalSource != _tabs) return;
                if (_tabs.SelectedItem == _tabDir && !_dirLoaded) { _dirLoaded = true; LoadDir("", false); }
                if (_tabs.SelectedItem == _tabEnc) { _encIds = ""; if (Tick != null) RenderEncoders(Tick); }
            };
            g.Children.Add(_tabs);
            pane.Child = g;
            return pane;
        }

        ListBox MakeList(ObservableCollection<LibRow> rows, string name, string help)
        {
            var l = new ListBox
            {
                ItemsSource = rows, ItemTemplate = (DataTemplate)_tpl["LibRowTemplate"], ItemContainerStyle = (Style)_tpl["SpeakItem"],
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), SelectionMode = SelectionMode.Extended,
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(l, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(l, true);
            VirtualizingPanel.SetVirtualizationMode(l, VirtualizationMode.Recycling);
            l.Named(name, help);
            l.MouseDoubleClick += (_, e) =>
            {
                if (!(RowAt(e.OriginalSource) is LibRow r)) return;
                if (r.IsDir) { LoadDir(r.Path, false); return; }
                Send(new { type = "playlist.add", paths = new[] { r.Path }, index = -1 });
                Toast(global::Radiofrog.Core.L.T("An die Playlist angehängt."));
            };
            l.PreviewKeyDown += (_, e) => { if (l == _trashList) TrashKeys(e); else LibKeys(l, e); };
            l.ContextMenuOpening += (_, __) => l.ContextMenu = LibMenu(l);
            l.ContextMenu = new ContextMenu();
            // Ziehen in Playlist, Player oder Cartwall
            Point start = default; LibRow downRow = null;
            l.PreviewMouseLeftButtonDown += (_, e) => { start = e.GetPosition(null); downRow = RowAt(e.OriginalSource) as LibRow; };
            l.PreviewMouseMove += (_, e) =>
            {
                if (downRow == null || downRow.IsDir || e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(null) - start;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                var paths = l.SelectedItems.OfType<LibRow>().Where(x => !x.IsDir).Select(x => x.Path).ToList();
                if (!paths.Contains(downRow.Path)) paths = new List<string> { downRow.Path };
                downRow = null;
                var data = new DataObject("radiolist/lib", paths.ToArray());
                data.SetData(DataFormats.FileDrop, paths.ToArray()); // auch in andere Programme ziehbar
                var fromTrash = l == _trashList;
                var res = DragDrop.DoDragDrop(l, data, DragDropEffects.Copy);
                ClearDropMark();
                // aus dem Papierkorb herausgezogen und irgendwo abgelegt = wiederhergestellt
                if (fromTrash && res != DragDropEffects.None) RemoveFromTrash(l.SelectedItems.OfType<LibRow>().Where(x => paths.Contains(x.Path)));
            };
            return l;
        }

        void FocusList(ListBox l)
        {
            if (l.Items.Count == 0) { l.Focus(); return; }
            if (l.SelectedIndex < 0) l.SelectedIndex = 0;
            l.ScrollIntoView(l.SelectedItem);
            l.UpdateLayout();
            if (l.ItemContainerGenerator.ContainerFromItem(l.SelectedItem) is ListBoxItem li) li.Focus(); else l.Focus();
        }

        void LibKeys(ListBox l, KeyEventArgs e)
        {
            var r = l.SelectedItem as LibRow;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (e.Key)
            {
                case Key.Up when l == _libList && l.SelectedIndex <= 0: e.Handled = true; _libQ.Focus(); _libQ.SelectAll(); return;
                case Key.Back when l == _dirList: e.Handled = true; var up = _dirRows.FirstOrDefault(x => x.IsUp); if (up != null) LoadDir(up.Path, true); return;
                case Key.Enter when r != null:
                    e.Handled = true;
                    if (r.IsDir) { LoadDir(r.Path, true); return; }
                    var paths = l.SelectedItems.OfType<LibRow>().Where(x => !x.IsDir).Select(x => x.Path).ToList();
                    if (paths.Count == 0) paths.Add(r.Path);
                    Send(new { type = "playlist.add", paths, index = shift ? NextInsertIndex() : -1 });
                    Say(shift ? global::Radiofrog.Core.L.T("Als Nächstes eingefügt") : global::Radiofrog.Core.L.T("An die Playlist angehängt"));
                    return;
            }
        }

        ContextMenu LibMenu(ListBox l)
        {
            var cm = new ContextMenu();
            var paths = l.SelectedItems.OfType<LibRow>().Where(x => !x.IsDir).Select(x => x.Path).ToList();
            void Add(string h, Action a, string g = null) { var mi = new MenuItem { Header = h, InputGestureText = g ?? "" }; mi.Click += (_, __) => a(); cm.Items.Add(mi); }
            if (paths.Count == 0)
            {
                // Ordner (nicht „Eine Ebene höher“): nur daraus die Sendung füllen
                var sel = l.SelectedItems.OfType<LibRow>().ToList();
                if (sel.Count == 1 && sel[0].IsDir && !sel[0].IsUp && !string.IsNullOrEmpty(sel[0].Path))
                {
                    var dir = sel[0].Path;
                    Add(global::Radiofrog.Core.L.T("Sendung füllen aus diesem Ordner …"), () => FillDialog.Show(this, dir));
                }
                return cm;
            }
            Add(global::Radiofrog.Core.L.T("An die Playlist anhängen"), () => { Send(new { type = "playlist.add", paths, index = -1 }); Say(global::Radiofrog.Core.L.T("Angehängt")); }, global::Radiofrog.Core.L.T("Eingabe"));
            Add(global::Radiofrog.Core.L.T("Als Nächstes einfügen"), () => { Send(new { type = "playlist.add", paths, index = NextInsertIndex() }); Say(global::Radiofrog.Core.L.T("Als Nächstes eingefügt")); }, global::Radiofrog.Core.L.T("Umschalt+Eingabe"));
            Add(global::Radiofrog.Core.L.T("Auf eine Cart-Taste legen …"), () => AskCart.Show(this, null, (page, index) => Send(new { type = "cart.assign", page, index, paths })));
            return cm;
        }

        void Search()
        {
            var q = _libQ?.Text ?? "";
            Request(new JObject { ["type"] = "library.search", ["q"] = q }, m =>
            {
                var items = (m["items"] as JArray)?.Select(x => new LibRow { Path = (string)x["path"], Title = (string)x["title"], Artist = (string)x["artist"], Dur = (double?)x["dur"] ?? 0, Type = (string)x["type"] ?? "music" }).ToList() ?? new List<LibRow>();
                _libRows.Clear();
                foreach (var r in items) _libRows.Add(r);
                if (_libRows.Count > 0) _libList.SelectedIndex = 0;
                if (items.Count == 0)
                {
                    var hasFolders = Full?.Settings.Folders?.Count > 0;
                    _libEmpty.Text = hasFolders ? "Nichts gefunden – andere Schreibweise versuchen." : global::Radiofrog.Core.L.T("Noch keine Musikordner.\nUnter Datei › Systemsteuerung › Bibliothek Ordner hinzufügen.");
                    UiKit.Vis(_libEmpty, true);
                    if (q.Length > 0 && _libQ.IsKeyboardFocusWithin) Say(global::Radiofrog.Core.L.T("Keine Treffer"));
                }
                else
                {
                    UiKit.Vis(_libEmpty, false);
                    if (q.Length > 0 && _libQ.IsKeyboardFocusWithin) Say(items.Count >= 400 ? global::Radiofrog.Core.L.T("Mehr als 400 Treffer") : items.Count + global::Radiofrog.Core.L.T(" Treffer. Pfeil runter zur Liste"));
                }
            });
        }

        void LoadDir(string path, bool speak)
        {
            Request(new JObject { ["type"] = "folder.list", ["path"] = path }, m =>
            {
                _dirCurrent = (string)m["path"] ?? "";
                UiKit.Text(_dirPath, _dirCurrent.Length == 0 ? global::Radiofrog.Core.L.T("Orte") : _dirCurrent);
                _dirRows.Clear();
                if (_dirCurrent.Length > 0) _dirRows.Add(new LibRow { IsDir = true, IsUp = true, Title = global::Radiofrog.Core.L.T("Eine Ebene höher"), Path = (string)m["parent"] ?? "" });
                var err = (string)m["error"];
                if (err != null) Toast(err, "error");
                foreach (var x in (m["items"] as JArray) ?? new JArray())
                {
                    bool isDir = (bool?)x["dir"] ?? false;
                    _dirRows.Add(new LibRow { IsDir = isDir, Title = (string)x["name"], Path = (string)x["path"], Type = "music" });
                }
                UiKit.Name(_dirList, global::Radiofrog.Core.L.T("Ordnerinhalt ") + (_dirCurrent.Length == 0 ? global::Radiofrog.Core.L.T("Orte") : _dirCurrent));
                if (_dirRows.Count > 0) _dirList.SelectedIndex = 0;
                if (speak) { Say(global::Radiofrog.Core.L.F("{0}, {1} Einträge",(_dirCurrent.Length == 0 ? global::Radiofrog.Core.L.T("Orte") : System.IO.Path.GetFileName(_dirCurrent.TrimEnd('\\'))),_dirRows.Count(r => !r.IsUp))); FocusList(_dirList); }
            });
        }

        void RenderLog()
        {
            var rows = (Full?.Log ?? new List<LogDto>()).Select(l => new LogRow { Time = l.Time, Kind = l.Kind, Text = (string.IsNullOrEmpty(l.Artist) ? "" : l.Artist + " – ") + l.Title }).ToList();
            if (rows.Count == _logRows.Count && rows.Select(r => r.Speak).SequenceEqual(_logRows.Select(r => r.Speak))) return;
            _logRows.Clear();
            foreach (var r in rows) _logRows.Add(r);
        }

        // ══════════════ Encoder-Status ══════════════
        sealed class EncCard
        {
            public string Id;
            public Border Root;
            public TextBlock Status, Server, Format, Online, Sent, Buffer, Meta, Error, ErrorLabel;
            public Button Toggle;
            public Meter Meter;
            public long LastBytes; public DateTime LastT; public double Kbps;
        }
        readonly List<EncCard> _encCards = new List<EncCard>();
        EncCard _recCard;
        string _encIds = "";

        void RenderEncoders(TickDto t)
        {
            var ids = string.Join(",", t.Streams.Select(s => s.Id + s.Name)) + "|";
            if (ids != _encIds)
            {
                _encIds = ids;
                _encList.Children.Clear(); _encCards.Clear();
                foreach (var s in t.Streams)
                {
                    var c = EncCardFor(s.Name, true);
                    c.Id = s.Id;
                    var id = s.Id;
                    c.Toggle.Click += (_, __) => StreamToggle(id);
                    _encCards.Add(c);
                    _encList.Children.Add(c.Root);
                }
                _recCard = EncCardFor(global::Radiofrog.Core.L.T("Aufnahme"), false);
                _recCard.Toggle.Click += (_, __) => Cmd("RECORD ON/OFF");
                _encList.Children.Add(_recCard.Root);
                if (t.Streams.Count == 0)
                    _encList.Children.Insert(0, UiKit.Btn(global::Radiofrog.Core.L.T("Stream einrichten …"), global::Radiofrog.Core.L.T("Kein Stream eingerichtet. Stream einrichten"), global::Radiofrog.Core.L.T("Server-Zugang unter Systemsteuerung › Stream eintragen"), () => SettingsWindow.Open(this, "stream")));
            }
            var now = DateTime.UtcNow;
            foreach (var c in _encCards)
            {
                var s = t.Streams.FirstOrDefault(x => x.Id == c.Id);
                if (s == null) continue;
                bool online = s.Status == "online";
                UiKit.Text(c.Status, online ? global::Radiofrog.Core.L.T("sendet") : s.Running ? s.Status : global::Radiofrog.Core.L.T("aus"));
                Res(c.Status, TextBlock.ForegroundProperty, online ? "Rl.Go" : s.Error != null && s.Running ? "Rl.OnAir" : s.Running ? "Rl.Pfl" : "Rl.Fg2");
                c.Toggle.Content = s.Running ? global::Radiofrog.Core.L.T("Trennen") : global::Radiofrog.Core.L.T("Verbinden");
                UiKit.Name(c.Toggle, $"{s.Name} {(s.Running ? global::Radiofrog.Core.L.T("trennen") : global::Radiofrog.Core.L.T("verbinden"))}");
                c.Meter.Set(online ? s.Meter : new double[] { -90, -90 });
                if ((now - c.LastT).TotalSeconds >= 2) { if (c.LastT != default) c.Kbps = Math.Max(0, (s.Bytes - c.LastBytes) * 8 / 1000.0 / (now - c.LastT).TotalSeconds); c.LastBytes = s.Bytes; c.LastT = now; }
                UiKit.Text(c.Server, $"{(s.Server == "shoutcast" ? "Shoutcast" : "Icecast")} · {s.Host}:{s.Port}{(s.Server == "shoutcast" ? "" : s.Mount)}");
                UiKit.Text(c.Format, $"{(s.Format ?? "").ToUpperInvariant()} · {s.Kbps} kbit/s{(online && c.Kbps > 0 ? global::Radiofrog.Core.L.F(" (tatsächlich {0})",Math.Round(c.Kbps)) : "")}");
                UiKit.Text(c.Online, online ? $"seit {s.Since} · {Fmt.Time(s.Online)}" : "–");
                UiKit.Text(c.Sent, s.Bytes > 0 ? Fmt.Num(s.Bytes / 1048576.0, "0.0") + " MB" : "–");
                UiKit.Text(c.Buffer, online ? Fmt.Num(s.Buffer, "0.00") + " s" + (s.Buffer > 2 ? " – Server nimmt zu langsam ab" : "") + (s.Dropped ? " · Daten verworfen" : "") : "–");
                UiKit.Text(c.Meta, string.IsNullOrEmpty(s.Meta) ? "–" : s.Meta);
                UiKit.Text(c.Error, s.Error ?? "");
                UiKit.Vis(c.Error, s.Error != null); UiKit.Vis(c.ErrorLabel, s.Error != null);
                UiKit.Name(c.Root, $"Encoder {s.Name}: {(online ? global::Radiofrog.Core.L.T("sendet") : s.Running ? s.Status : global::Radiofrog.Core.L.T("aus"))}{(s.Error != null ? global::Radiofrog.Core.L.T(", Fehler ") + s.Error : "")}");
            }
            if (_recCard != null)
            {
                UiKit.Text(_recCard.Status, t.Rec.On ? global::Radiofrog.Core.L.T("nimmt auf") : global::Radiofrog.Core.L.T("aus"));
                Res(_recCard.Status, TextBlock.ForegroundProperty, t.Rec.On ? "Rl.OnAir" : "Rl.Fg2");
                _recCard.Toggle.Content = t.Rec.On ? global::Radiofrog.Core.L.T("Beenden") : global::Radiofrog.Core.L.T("Starten");
                UiKit.Name(_recCard.Toggle, t.Rec.On ? global::Radiofrog.Core.L.T("Aufnahme beenden") : global::Radiofrog.Core.L.T("Aufnahme starten"));
                UiKit.Text(_recCard.Server, string.IsNullOrEmpty(t.Rec.File) ? "–" : System.IO.Path.GetFileName(t.Rec.File));
                UiKit.Text(_recCard.Format, t.Rec.On ? Fmt.Time(t.Rec.Secs) : "–");
                UiKit.Text(_recCard.Error, t.Rec.Error ?? "");
                UiKit.Vis(_recCard.Error, t.Rec.Error != null); UiKit.Vis(_recCard.ErrorLabel, t.Rec.Error != null);
            }
        }

        EncCard EncCardFor(string name, bool stream)
        {
            var c = new EncCard();
            var b = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8) };
            b.SetResourceReference(Border.BorderBrushProperty, "Rl.Line");
            b.SetResourceReference(Border.BackgroundProperty, "Rl.Layer");
            AutomationProperties.SetName(b, (stream ? "Encoder " : "") + name);
            var st = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            c.Toggle = new Button { Padding = new Thickness(10, 3, 10, 3) };
            DockPanel.SetDock(c.Toggle, Dock.Right);
            head.Children.Add(c.Toggle);
            head.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            c.Status = new TextBlock { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(c.Status);
            st.Children.Add(head);
            if (stream)
            {
                c.Meter = new Meter { Horizontal = true, Height = 12, Margin = new Thickness(0, 0, 0, 6) };
                st.Children.Add(c.Meter);
            }
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int row = 0;
            TextBlock Line(string label)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = label, Margin = new Thickness(0, 1, 8, 1) };
                l.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
                var v = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
                AutomationProperties.SetLabeledBy(v, l);
                Grid.SetRow(l, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
                grid.Children.Add(l); grid.Children.Add(v);
                row++;
                return v;
            }
            if (stream)
            {
                c.Server = Line("Server"); c.Format = Line("Format"); c.Online = Line("Online"); c.Sent = Line(global::Radiofrog.Core.L.T("Gesendet")); c.Buffer = Line(global::Radiofrog.Core.L.T("Puffer")); c.Meta = Line(global::Radiofrog.Core.L.T("Titel"));
            }
            else { c.Server = Line(global::Radiofrog.Core.L.T("Datei")); c.Format = Line(global::Radiofrog.Core.L.T("Dauer")); }
            c.Error = Line(global::Radiofrog.Core.L.T("Fehler"));
            c.ErrorLabel = (TextBlock)grid.Children[grid.Children.Count - 2];
            c.Error.SetResourceReference(TextBlock.ForegroundProperty, "Rl.OnAir");
            st.Children.Add(grid);
            b.Child = st;
            c.Root = b;
            return c;
        }
    }
}
