using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Radiofrog.Ui
{
    public sealed partial class NativeView
    {
        readonly ObservableCollection<PlaylistRow> _rows = new ObservableCollection<PlaylistRow>();
        ListView _plList;
        string _plColsApplied;
        bool? _plMultiApplied;
        TextBlock _plInfo, _plEmpty, _rotationInfo;
        Button _playlistActions;
        string _rotationAnnouncement="";
        Border _ramp;
        TextBlock _rampTime, _rampTitle;
        Border _rampBar;
        Grid _rampTrack;
        string _rampHidden, _rampItem;
        Pane _plPane;

        void ClearPlaylist()
        {
            if(MessageBox.Show(_w,Radiofrog.Core.L.T("Die ganze Playlist leeren und laufende Playlist-Titel stoppen? Nicht gespeicherte Einträge werden entfernt."),"Radiofrog",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Send(new{type="playlist.clear",keepPlaying=false});
        }

        Button _voiceButton;
        TextBlock _voiceTime;
        MenuItem _voiceAction;
        bool _voiceRed;
        void RenderVoice(TickDto tick)
        {
            string title = Core.L.T(tick.Voice.On ? "Moderation beenden" : "Moderation aufnehmen");
            if (!Equals(_voiceButton.Content, title)) { _voiceButton.Content = title; AutomationProperties.SetName(_voiceButton, title); }
            if (_voiceRed != tick.Voice.On)
            {
                _voiceRed = tick.Voice.On;
                if (_voiceRed)
                {
                    _voiceButton.Background = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                    _voiceButton.BorderBrush = _voiceButton.Background;
                    _voiceButton.Foreground = Brushes.White;
                }
                else
                {
                    _voiceButton.ClearValue(Control.BackgroundProperty);
                    _voiceButton.ClearValue(Control.BorderBrushProperty);
                    _voiceButton.ClearValue(Control.ForegroundProperty);
                }
            }
            _voiceAction.Header = title;
            string time = tick.Voice.On ? Fmt.Time(tick.Voice.Secs) : "";
            UiKit.Text(_voiceTime, time);
            string timeName = Core.L.T("Dauer der Moderationsaufnahme") + (time.Length > 0 ? ": " + time : "");
            if (AutomationProperties.GetName(_voiceTime) != timeName) AutomationProperties.SetName(_voiceTime, timeName);
        }

        FrameworkElement BuildPlaylist()
        {
            _plPane = new Pane("Playlist");
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var h = new TextBlock { Text = "Playlist", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(h);
            _plInfo = new TextBlock { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            _plInfo.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            head.Children.Add(_plInfo);
            var actions = new ContextMenu();
            actions.Opened += (_,__) => actions.Dispatcher.BeginInvoke((Action)(() => { if (actions.IsOpen && actions.Items.Count > 0) ((MenuItem)actions.Items[0]).Focus(); }));
            void ActionItem(string title, Action execute, string keys = null)
            {
                var item=new MenuItem { Header=title,InputGestureText=keys??"" };
                item.Click+=(_,__)=>execute();actions.Items.Add(item);
            }
            ActionItem(Core.L.T("Moderation aufnehmen"),()=>Cmd("VOICETRACK RECORD"),Core.L.T("Strg+Umschalt+F9"));
            _voiceAction = (MenuItem)actions.Items[actions.Items.Count - 1];
            ActionItem(global::Radiofrog.Core.L.T("Sendungs-Studio …"),OpenProduction,global::Radiofrog.Core.L.T("Strg+Umschalt+F2"));
            ActionItem(global::Radiofrog.Core.L.T("Sendung füllen …"),()=>FillDialog.Show(this),global::Radiofrog.Core.L.T("Strg+L"));
            ActionItem(global::Radiofrog.Core.L.T("Dateien hinzufügen …"),()=>Send(new{type="playlist.addFiles"}));
            ActionItem(global::Radiofrog.Core.L.T("Soundpaket anlegen …"),()=>Send(new{type="package.new"}));
            ActionItem(global::Radiofrog.Core.L.T("Zeitversetzte Sender aufholen lassen"),()=>Send(new{type="package.catchup"}));
            actions.Items.Add(new Separator());
            ActionItem(global::Radiofrog.Core.L.T("Playlist öffnen …"),()=>Send(new{type="playlist.open"}),global::Radiofrog.Core.L.T("Strg+O"));
            ActionItem(global::Radiofrog.Core.L.T("Playlist speichern …"),()=>Send(new{type="playlist.save"}),global::Radiofrog.Core.L.T("Strg+S"));
            ActionItem(Radiofrog.Core.L.T("Alle Titel wieder einplanen"),()=>Send(new{type="playlist.replan"}));
            ActionItem(Radiofrog.Core.L.T("Playlist leeren"),ClearPlaylist,Radiofrog.Core.L.T("Umschalt+L"));
            ActionItem(global::Radiofrog.Core.L.T("Gespielte Titel entfernen"),()=>Send(new{type="playlist.removePlayed"}));

            var tools=UiKit.Btn("Aktionen ▾",global::Radiofrog.Core.L.T("Playlist-Aktionen"),global::Radiofrog.Core.L.T("Öffnet Füllen, Dateien hinzufügen, Öffnen, Speichern, Gespielte entfernen "),null);
            _playlistActions=tools;
            AutomationProperties.SetHelpText(tools,global::Radiofrog.Core.L.T("Strg+Umschalt+P öffnet dieses Menü. Pfeiltasten wählen, Eingabe führt aus, Escape schließt."));
            tools.ContextMenu=actions;actions.PlacementTarget=tools;actions.Placement=PlacementMode.Bottom;
            tools.Click+=(_,__)=>actions.IsOpen=true;
            DockPanel.SetDock(tools,Dock.Right);head.Children.Add(tools);
            var clear=UiKit.Btn(Radiofrog.Core.L.T("Playlist leeren"),Radiofrog.Core.L.T("Playlist leeren"),Radiofrog.Core.L.T("Leert sofort die gesamte Playlist und stoppt laufende Playlist-Titel sowie die Automation."),()=>Send(new{type="playlist.clear",keepPlaying=false}));
            DockPanel.SetDock(clear,Dock.Right);head.Children.Add(clear);

            _voiceButton = UiKit.Btn(Core.L.T("Moderation aufnehmen"),Core.L.T("Moderation aufnehmen"),Core.L.T("Strg+Umschalt+F9: Moderation starten oder beenden und direkt in die Playlist einfügen. Das Mikrofon wird dadurch nicht auf Sendung geschaltet."),()=>Cmd("VOICETRACK RECORD"));
            DockPanel.SetDock(_voiceButton,Dock.Right);head.Children.Add(_voiceButton);
            _voiceTime = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,4,0), Focusable = true };
            AutomationProperties.SetName(_voiceTime,Core.L.T("Dauer der Moderationsaufnahme"));
            DockPanel.SetDock(_voiceTime,Dock.Right);head.Children.Add(_voiceTime);
            _rotationInfo=new TextBlock { FontSize=11.5,MaxWidth=150,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,8,0) };
            _rotationInfo.SetResourceReference(TextBlock.ForegroundProperty,"Rl.Fg2");
            AutomationProperties.SetName(_rotationInfo,global::Radiofrog.Core.L.T("Status der automatischen laut.fm-Prüfung"));
            DockPanel.SetDock(_rotationInfo,Dock.Right);head.Children.Add(_rotationInfo);
            g.Children.Add(head);

            // Mehrspaltige Liste (wie die Detailansicht im Explorer): jede Zeile ist ein Listeneintrag, dessen Name aus den gewählten Spalten besteht.
            _plList = new ListView
            {
                ItemsSource = _rows,
                SelectionMode = SelectionMode.Extended,
                ItemTemplate = (DataTemplate)_tpl["PlaylistRowTemplate"],
                ItemContainerStyle = (Style)_tpl["PlaylistItemClassic"],
                AllowDrop = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_plList, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(_plList, true);
            VirtualizingPanel.SetVirtualizationMode(_plList, VirtualizationMode.Recycling);
            _plList.SizeChanged += (_, __) => FitPlaylistColumns();
            _plList.Named("Playlist", global::Radiofrog.Core.L.T("Hoch und runter wählen den Titel, Eingabe lädt als Nächstes, F2 bearbeitet, Strg+Pfeil verschiebt, Entf entfernt, Kontextmenü-Taste zeigt alle Aktionen. Mehrspaltige Ansicht mit eigenen Spalten: Ansicht, Playlist-Spalten."));
            ApplyPlaylistColumns();
            // Doppelklick öffnet den Cue-Editor; „als Nächstes laden“ bleibt auf der Eingabetaste
            _plList.MouseDoubleClick += (_, e) => { if (RowAt(e.OriginalSource) is PlaylistRow r && r.Item?.T != null) { e.Handled = true; CueEditor.Show(this, r.Item); } };
            _plList.PreviewKeyDown += PlaylistKeys;
            _plList.ContextMenuOpening += (_, e) => { _plList.ContextMenu = PlaylistMenu(); };
            _plList.ContextMenu = new ContextMenu();
            // Die Liste endet immer nach einer ganzen Zeile: keine angeschnittene letzte Zeile am unteren Rand
            _plHost = new Grid { ClipToBounds = true };
            _plHost.Children.Add(_plList);
            Grid.SetRow(_plHost, 1); g.Children.Add(_plHost);
            _plHost.SizeChanged += (_, __) => SnapPlaylist();
            _rows.CollectionChanged += (_, __) => SnapPlaylist();
            _plList.Loaded += (_, __) => { if (FindScroll(_plList) is ScrollViewer sv) sv.ScrollChanged += (_s, e) => { if (e.VerticalChange != 0 || e.ExtentHeightChange != 0) SnapPlaylist(); }; SnapPlaylist(); };

            _plEmpty = new TextBlock
            {
                Text = global::Radiofrog.Core.L.T("Die Playlist ist leer.\nTitel aus der Bibliothek hierher ziehen, Dateien aus dem Explorer ablegen\noder oben „+ Dateien“ wählen."),
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            };
            _plEmpty.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            Grid.SetRow(_plEmpty, 1); g.Children.Add(_plEmpty);

            // Ziehen: verschieben, aus Bibliothek/Cartwall/Explorer einfügen
            _plList.PreviewMouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(null); _dragRow = RowAt(e.OriginalSource) as PlaylistRow; };
            _plList.PreviewMouseMove += (_, e) =>
            {
                if (_dragRow == null || e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(null) - _dragStart;
                if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                var row = _dragRow; _dragRow = null;
                DragDrop.DoDragDrop(_plList, new DataObject("radiolist/pl", row.Id), DragDropEffects.Move | DragDropEffects.Copy);
                ClearDropMark();
            };
            _plList.DragOver += (_, e) =>
            {
                e.Effects = DropKind(e) == null ? DragDropEffects.None : DropKind(e) == "pl" ? DragDropEffects.Move : DragDropEffects.Copy;
                MarkDrop(e);
                AutoScroll(e);
                e.Handled = true;
            };
            _plList.DragLeave += (_, __) => ClearDropMark();
            _plList.Drop += (_, e) =>
            {
                var target = RowAt(e.OriginalSource) as PlaylistRow;
                ClearDropMark();
                DropOnPlaylist(e, target == null ? -1 : _rows.IndexOf(target));
                e.Handled = true;
            };

            // Intro-Countdown groß über der Playlist
            _ramp = BuildRamp();
            Grid.SetRow(_ramp, 1); g.Children.Add(_ramp);
            _plPane.Child = g;
            return _plPane;
        }

        /// <summary>Spaltenköpfe sind nur Anzeige: kein Tabulatorstopp, kein Fokus.</summary>
        static Style HeaderStyle()
        {
            var st = new Style(typeof(GridViewColumnHeader));
            st.Setters.Add(new Setter(UIElement.FocusableProperty, false));
            st.Setters.Add(new Setter(KeyboardNavigation.IsTabStopProperty, false));
            st.Setters.Add(new Setter(AutomationProperties.AutomationIdProperty, "PlaylistSpaltenkopf"));
            st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
            st.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("Rl.Layer2")));
            st.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("Rl.Fg")));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("Rl.Fg3")));
            return st;
        }

        /// <summary>Spalten, Reihenfolge und Überschriften der Playlist-Tabelle (Ansicht › Playlist-Spalten).</summary>
        static string PlaylistColumnTitle(string id)
        {
            switch (id)
            {
                case "time": return Core.L.T("Start");
                case "status": return Core.L.T("Status");
                case "num": return Core.L.T("Nr.");
                case "title": return Core.L.T("Titel");
                case "artist": return Core.L.T("Interpret");
                case "album": return Core.L.T("Album");
                case "type": return Core.L.T("Art");
                case "len": return Core.L.T("Dauer");
                case "flags": return Core.L.T("Markierungen");
                case "warning": return Core.L.T("Warnung");
                case "path": return Core.L.T("Pfad");
                default: return id;
            }
        }
        internal static string PlaylistColumnName(string id) => PlaylistColumnTitle(id);

        internal void SetPlaylistColumns(string spec, bool multi)
        {
            Send(new { type = "ui.prefs", playlistColumns = spec, playlistMulti = multi });
            if (Full != null) { Full.Settings.PlaylistColumns = spec; Full.Settings.PlaylistMulti = multi; }
            ApplyPlaylistColumns();
            Say(multi ? Core.L.T("Mehrspaltige Playlist. Spalten: ") + string.Join(", ", Radiofrog.Core.PlaylistColumnIds.Parse(spec).Select(PlaylistColumnTitle)) : Core.L.T("Playlist als Liste wie bisher. Die Spalten sind gespeichert."), true);
        }

        internal void TogglePlaylistMulti()
        {
            bool on = !(Full?.Settings.PlaylistMulti ?? false);
            SetPlaylistColumns(Full?.Settings.PlaylistColumns ?? "", on);
        }

        readonly List<(GridViewColumn col, double w, double star, double min)> _plCols = new List<(GridViewColumn, double, double, double)>();

        void ApplyPlaylistColumns()
        {
            bool multi = Full?.Settings.PlaylistMulti ?? false;
            var spec = Full?.Settings.PlaylistColumns ?? "";
            if (_plMultiApplied != multi)
            {
                _plMultiApplied = multi; _plColsApplied = null; _plCols.Clear();
                bool focusInside = _plList.IsKeyboardFocusWithin; var sel = _plList.SelectedItem as PlaylistRow;
                if (multi)
                {
                    _plList.ItemTemplate = null;
                    _plList.ItemContainerStyle = (Style)_tpl["PlaylistItem"];
                    _plList.View = new GridView { AllowsColumnReorder = false, ColumnHeaderContainerStyle = HeaderStyle() };
                }
                else
                {
                    _plList.View = null;
                    _plList.ItemTemplate = (DataTemplate)_tpl["PlaylistRowTemplate"];
                    _plList.ItemContainerStyle = (Style)_tpl["PlaylistItemClassic"];
                    PlaylistRow.Spoken = null;
                    foreach (var r in _rows) r.RefreshSpeak();
                }
                if (focusInside && sel != null) Dispatcher.BeginInvoke((Action)(() => FocusPlaylistRow(sel)), System.Windows.Threading.DispatcherPriority.Background);
            }
            if (!multi) return;
            if (_plColsApplied == spec && _plCols.Count > 0) return;
            _plColsApplied = spec;
            var ids = Radiofrog.Core.PlaylistColumnIds.Parse(spec);
            var gv = (GridView)_plList.View;
            gv.Columns.Clear(); _plCols.Clear();
            foreach (var id in ids)
            {
                string bind; double w = 0, star = 0, min = 40; bool mono = false, right = false, bold = false;
                switch (id)
                {
                    case "time": bind = "Time"; w = 82; mono = true; break;
                    case "status": bind = "StatusText"; w = 140; break;
                    case "num": bind = "Num"; w = 56; right = true; break;
                    case "title": bind = "Title"; star = 2; bold = true; min = 120; break;
                    case "artist": bind = "Artist"; star = 1.3; min = 90; break;
                    case "album": bind = "Album"; star = 1; min = 80; break;
                    case "type": bind = "TypeLabel"; w = 100; break;
                    case "len": bind = "LenText"; w = 72; mono = true; right = true; break;
                    case "flags": bind = "FlagsText"; w = 120; break;
                    case "warning": bind = "WarnText"; star = 1; min = 80; break;
                    default: bind = "Path"; star = 1.5; min = 90; break;
                }
                var tb = new FrameworkElementFactory(typeof(TextBlock));
                tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(bind) { Mode = System.Windows.Data.BindingMode.OneWay });
                tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                tb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
                if (right) tb.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
                if (mono) tb.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Cascadia Mono, Consolas"));
                if (bold) tb.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
                var col = new GridViewColumn { Header = PlaylistColumnTitle(id), CellTemplate = new DataTemplate { VisualTree = tb }, Width = w > 0 ? w : min };
                gv.Columns.Add(col);
                _plCols.Add((col, w, star, min));
            }
            Model_Spoken(ids);
            FitPlaylistColumns();
        }

        void Model_Spoken(List<string> ids)
        {
            PlaylistRow.Spoken = ids;
            foreach (var r in _rows) r.RefreshSpeak();
        }

        /// <summary>Feste Spalten behalten ihre Breite, der Rest verteilt sich auf Titel, Interpret, Album und Warnung.</summary>
        void FitPlaylistColumns()
        {
            if (_plCols.Count == 0 || _plList == null) return;
            double avail = _plList.ActualWidth - SystemParameters.VerticalScrollBarWidth - 26;
            double fixedSum = _plCols.Where(c => c.star == 0).Sum(c => c.w), starSum = _plCols.Sum(c => c.star);
            double rest = Math.Max(0, avail - fixedSum);
            foreach (var c in _plCols)
                if (c.star > 0) c.col.Width = Math.Max(c.min, starSum > 0 ? rest * c.star / starSum : c.min);
        }

        /// <summary>Fokus auf die Zeile setzen.</summary>
        void FocusPlaylistRow(PlaylistRow r)
        {
            if (r == null) { _plList.Focus(); return; }
            _plList.SelectedItem = r;
            _plList.ScrollIntoView(r);
            _plList.UpdateLayout();
            if (_plList.ItemContainerGenerator.ContainerFromItem(r) is ListViewItem li) li.Focus(); else _plList.Focus();
        }

        Border BuildRamp()
        {
            var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = "I N T R O", FontSize = 22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Go");
            _rampTime = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 120, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Text = "0:00.0" };
            _rampTitle = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 8) };
            _rampTrack = new Grid { Height = 10, Width = 520, HorizontalAlignment = HorizontalAlignment.Center };
            var bg = new Border { CornerRadius = new CornerRadius(5) };
            bg.SetResourceReference(Border.BackgroundProperty, "Rl.Layer2");
            _rampBar = new Border { CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _rampTrack.Children.Add(bg); _rampTrack.Children.Add(_rampBar);
            var hint = new TextBlock { Text = global::Radiofrog.Core.L.T("bis der Gesang einsetzt · Klick blendet aus"), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg3");
            st.Children.Add(label); st.Children.Add(_rampTime); st.Children.Add(_rampTitle); st.Children.Add(_rampTrack); st.Children.Add(hint);
            var b = new Border { Child = st, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, ToolTip = global::Radiofrog.Core.L.T("Klicken: für diesen Titel ausblenden") };
            b.SetResourceReference(Border.BackgroundProperty, "Rl.Solid");
            b.MouseLeftButtonDown += (_, __) => { _rampHidden = _rampItem; b.Visibility = Visibility.Collapsed; };
            // nur Anzeige – Screenreader bekommen „Intro noch 5 Sekunden“ und Alt+1/Alt+2
            AutomationProperties.SetName(b, "Intro-Countdown");
            return b;
        }

        void RenderRamp(TickDto t)
        {
            if (Full == null || !Full.Settings.ShowRamp) { UiKit.Vis(_ramp, false); return; }
            PlayerTick best = null; TrackDto bt = null;
            foreach (var pd in t.Players)
            {
                if (pd.State != "playing") continue;
                var tr = PlayerTrack(pd.Name);
                if (tr == null || !(tr.Intro > 0) || pd.Pos >= tr.Intro) continue;
                if (best == null || pd.Pos < best.Pos) { best = pd; bt = tr; }
            }
            if (best == null || _rampHidden == best.Item) { UiKit.Vis(_ramp, false); return; }
            _rampItem = best.Item;
            double left = bt.Intro - best.Pos, total = Math.Max(0.1, bt.Intro - bt.CueIn);
            UiKit.Vis(_ramp, true);
            var key = left <= 3 ? "Rl.OnAir" : left <= 10 ? "Rl.Pfl" : "Rl.Go";
            Res(_rampTime, TextBlock.ForegroundProperty, key);
            Res(_rampBar, Border.BackgroundProperty, key);
            ((QuietText)_rampTime).SetText(Fmt.Long(left));
            _rampTime.Opacity = left <= 3 && DateTime.Now.Millisecond > 500 ? 0.45 : 1;
            UiKit.Text(_rampTitle, string.IsNullOrEmpty(bt.Artist) ? bt.Title : bt.Artist + " – " + bt.Title);
            _rampBar.Width = Math.Max(0, Math.Min(1, 1 - left / total)) * _rampTrack.Width;
            _rampTime.FontSize = Math.Max(48, Math.Min(150, _plList.ActualHeight * 0.38));
            _rampTrack.Width = Math.Max(200, Math.Min(640, _plList.ActualWidth * 0.8));
        }

        // ── Playlist aktualisieren (Zeilen wiederverwenden: Auswahl und Fokus bleiben) ──
        Grid _plHost;
        bool _snapBusy, _snapAgain;

        static ScrollViewer FindScroll(DependencyObject o)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is ScrollViewer sv) return sv;
                var r = FindScroll(c); if (r != null) return r;
            }
            return null;
        }

        /// <summary>Unteren Rand der Playlist so setzen, dass die letzte sichtbare Zeile ganz zu sehen ist (statt halb abgeschnitten).</summary>
        void SnapPlaylist()
        {
            if (_snapBusy) { _snapAgain = true; return; }
            _snapBusy = true;
            Dispatcher.BeginInvoke((Action)(() =>
            {
                try
                {
                    var sv = FindScroll(_plList);
                    double avail = _plHost.ActualHeight;
                    if (sv == null || avail <= 0 || _rows.Count == 0) { _plList.Margin = new Thickness(0); return; }
                    _plList.Margin = new Thickness(0);
                    _plList.UpdateLayout();
                    int first = (int)Math.Floor(sv.VerticalOffset), i = first;
                    double sum = 0;
                    for (; i < _rows.Count; i++)
                    {
                        var c = _plList.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                        if (c == null) break;
                        if (sum + c.ActualHeight > avail + 0.5) break;
                        sum += c.ActualHeight;
                    }
                    double gap = i >= _rows.Count || sum <= 0 ? 0 : Math.Max(0, Math.Min(avail - sum, 60));
                    if (gap > 0.5) _plList.Margin = new Thickness(0, 0, 0, gap);
                }
                catch { _plList.Margin = new Thickness(0); }
                finally { _snapBusy = false; if (_snapAgain) { _snapAgain = false; SnapPlaylist(); } }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        void RenderPlaylist()
        {
            var items = Full.Playlist;
            ApplyPlaylistColumns();
            UiKit.Vis(_plEmpty, items.Count == 0);
            var byId = _rows.ToDictionary(r => r.Id);
            var keep = new HashSet<string>(items.Select(i => i.Id));
            for (int i = _rows.Count - 1; i >= 0; i--) if (!keep.Contains(_rows[i].Id)) _rows.RemoveAt(i);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (!byId.TryGetValue(it.Id, out var row)) { row = new PlaylistRow { Id = it.Id }; _rows.Insert(Math.Min(i, _rows.Count), row); }
                else
                {
                    int cur = _rows.IndexOf(row);
                    if (cur != i) _rows.Move(cur, i);
                }
                row.Item = it;
                row.Num = i + 1;
                row.Title = it.T?.Title ?? "";
                row.Artist = it.T?.Artist ?? "";
                row.Album = it.T?.Album ?? "";
                row.Type = it.T?.Type ?? "music";
                row.Len = it.T != null ? (it.T.Air > 0 ? it.T.Air : it.T.Len) : 0;
                row.State = it.State;
                row.Player = it.Player;
                row.StopAfter = it.StopAfter; row.EndStream = it.EndStream; row.EndRecording = it.EndRecording;
                row.Error = it.Error;
                row.RotationWarning = it.RotationWarning; row.RotationNote = it.RotationNote;
                row.Path = it.T?.Path ?? "";
                if (it.State == "played") row.Time = it.PlayedAt ?? "";
            }
            var signature=string.Join("|",items.Where(x=>!string.IsNullOrEmpty(x.RotationWarning)).Select(x=>x.Id+":"+x.RotationWarning));
            if(signature!=_rotationAnnouncement) {
                _rotationAnnouncement=signature;
                int count=items.Count(x=>!string.IsNullOrEmpty(x.RotationWarning));
                Say(count>0 ? "laut.fm: "+count+global::Radiofrog.Core.L.T(" Titel mit Warnungen in der Playlist. Alt+G liest den Prüfstatus und die Warnung des gewählten Titels. Strg+Umschalt+R öffnet alle Prüfdetails.") : global::Radiofrog.Core.L.T("laut.fm: Die bisherigen Playlist-Warnungen sind aufgehoben. Die Prüfung kann weiterhin unvollständig sein."));
            }
            UpdateSchedule();
        }

        void UpdateSchedule()
        {
            if (Full == null) return;
            var sched = Tick?.Schedule ?? new Dictionary<string, string>();
            foreach (var r in _rows)
            {
                if (r.Dim) { if (r.State == "played" && r.Item?.PlayedAt != null) r.Time = r.Item.PlayedAt; else if (r.State == "skipped") r.Time = ""; r.Sched = ""; continue; }
                sched.TryGetValue(r.Id, out var s);
                r.Time = s ?? ""; r.Sched = s ?? "";
            }
            var open = Full.Playlist.Where(i => i.State == "pending" || i.State == "loaded").ToList();
            string info = "";
            if (open.Count > 0)
            {
                info = $"{open.Count} offen · {Fmt.Time(open.Sum(i => i.T?.Air ?? 0))}";
                var last = open[open.Count - 1];
                if (sched.TryGetValue(last.Id, out var start) && Fmt.ParseClock(start) is TimeSpan ts)
                    info += global::Radiofrog.Core.L.T(" · Ende ") + DateTime.Today.Add(ts).AddSeconds(Math.Round(last.T?.Air ?? 0)).ToString("HH:mm:ss");
            }
            UiKit.Text(_plInfo, info);
        }

        // ── Tastatur in der Playlist ──
        void PlaylistKeys(object sender, KeyEventArgs e)
        {
            var row = _plList.SelectedItem as PlaylistRow ?? (Keyboard.FocusedElement as ListBoxItem)?.DataContext as PlaylistRow;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            // Leere Playlist: Pfeiltasten und Co. bleiben hier und sagen nur „Liste leer“, statt in die Menüs zu springen
            if (_rows.Count == 0 && !ctrl && !shift && (key == Key.Up || key == Key.Down || key == Key.Home || key == Key.End || key == Key.PageUp || key == Key.PageDown))
            { e.Handled = true; if (!e.IsRepeat) Say(global::Radiofrog.Core.L.T("Liste leer"), true); return; }
            switch (key)
            {
                case Key.Up when ctrl && row != null: e.Handled = true; MoveRow(row, _rows.IndexOf(row) - 1); return;
                case Key.Down when ctrl && row != null: e.Handled = true; MoveRow(row, _rows.IndexOf(row) + 1); return;
                case Key.Enter when row != null: e.Handled = true; Send(new { type = "playlist.cue", id = row.Id }); Say(global::Radiofrog.Core.L.T("Wird als Nächstes geladen")); return;
                case Key.F2 when row != null || (ctrl && shift): e.Handled = true; if((ctrl&&shift)||_plList.SelectedItems.Count>1)OpenProduction();else CueEditor.Show(this,row.Item); return;
                case Key.Delete:
                {
                    var ids = _plList.SelectedItems.OfType<PlaylistRow>().Select(r => r.Id).ToList();
                    if (ids.Count == 0 && row != null) ids.Add(row.Id);
                    if (ids.Count == 0) return;
                    e.Handled = true;
                    // nächsten Eintrag merken, damit der Fokus nicht an den Anfang springt
                    var idx = _rows.IndexOf(_rows.FirstOrDefault(r => ids.Contains(r.Id)));
                    TrashPlaylistItems(ids);
                    _pendingFocusIndex = idx;
                    return;
                }
                case Key.A when ctrl: e.Handled = true; _plList.SelectAll(); Say(global::Radiofrog.Core.L.T("Alle ausgewählt")); return;
            }
        }
        void OpenProduction()
        {
            var ids=_plList.SelectedItems.OfType<PlaylistRow>().Select(r=>r.Id).ToList();
            StudioDialog.Show(this,ids.Count>0,ids);
            _plList.Focus();
        }
        int _pendingFocusIndex = -1;

        void MoveRow(PlaylistRow row, int to)
        {
            if (to < 0 || to >= _rows.Count) return;
            Send(new { type = "playlist.move", id = row.Id, index = to });
            Say(global::Radiofrog.Core.L.T("Verschoben auf Position ") + (to + 1));
        }

        /// <summary>Nach Entfernen den Fokus auf die nächste Zeile setzen.</summary>
        void RestorePlaylistFocus()
        {
            if (_pendingFocusIndex < 0) return;
            var i = Math.Min(_pendingFocusIndex, _rows.Count - 1);
            _pendingFocusIndex = -1;
            if (i < 0) return;
            FocusPlaylistRow(_rows[i]);
        }

        ContextMenu PlaylistMenu()
        {
            var cm = new ContextMenu();
            void Add(string h, Action a, string g = null) { var mi = new MenuItem { Header = h, InputGestureText = g ?? "" }; mi.Click += (_, __) => a(); cm.Items.Add(mi); }
            var row = _plList.SelectedItem as PlaylistRow;
            if (row == null)
            {
                Add(global::Radiofrog.Core.L.T("Dateien hinzufügen …"), () => Send(new { type = "playlist.addFiles" }));
                Add(global::Radiofrog.Core.L.T("Soundpaket anlegen …"), () => Send(new { type = "package.new" }));
                Add(global::Radiofrog.Core.L.T("Playlist öffnen …"), () => Send(new { type = "playlist.open" }), global::Radiofrog.Core.L.T("Strg+O"));
                Add(global::Radiofrog.Core.L.T("Playlist anhängen …"), () => Send(new { type = "playlist.open", mode = "append" }));
                cm.Items.Add(new Separator());
                Add(global::Radiofrog.Core.L.T("Gespielte entfernen"), () => Send(new { type = "playlist.removePlayed" }));
                Add(Radiofrog.Core.L.T("Alle Titel wieder einplanen"),()=>Send(new{type="playlist.replan"}));
                Add(Radiofrog.Core.L.T("Playlist leeren"),ClearPlaylist,Radiofrog.Core.L.T("Umschalt+L"));
                return cm;
            }
            var it = row.Item;
            var ids = _plList.SelectedItems.OfType<PlaylistRow>().Select(r => r.Id).ToList();
            int idx = _rows.IndexOf(row);
            Add(global::Radiofrog.Core.L.T("Als Nächstes laden"), () => Send(new { type = "playlist.cue", id = row.Id }), global::Radiofrog.Core.L.T("Eingabe"));
            Add(ids.Count>1?global::Radiofrog.Core.L.T("Auswahl gemeinsam bearbeiten / ins Sendungs-Studio …"):global::Radiofrog.Core.L.T("Sendungs-Studio …"), OpenProduction, global::Radiofrog.Core.L.T("Strg+Umschalt+F2"));
            Add(global::Radiofrog.Core.L.T("Cue-Punkte und Titel bearbeiten …"), () => CueEditor.Show(this, it), global::Radiofrog.Core.L.T("F2 (ein Titel)"));
            Add(global::Radiofrog.Core.L.T("In O-Töne aufteilen …"), () => SoundBitesDialog.Show(this, it), global::Radiofrog.Core.L.T("Strg+Umschalt+O"));
            Add(row.StopAfter ? global::Radiofrog.Core.L.T("Stopp-Markierung entfernen") : global::Radiofrog.Core.L.T("Automation danach anhalten"), () => Send(new { type = "playlist.stopAfter", id = row.Id }));
            Add(row.EndStream ? global::Radiofrog.Core.L.T("Stream beim Start nicht mehr trennen") : global::Radiofrog.Core.L.T("Beim Start dieses Titels den Stream trennen"), () => Send(new { type = "playlist.itemAction", id = row.Id, action = "stream" }));
            Add(row.EndRecording ? global::Radiofrog.Core.L.T("Aufnahme beim Start nicht mehr beenden") : global::Radiofrog.Core.L.T("Beim Start dieses Titels die Aufnahme beenden"), () => Send(new { type = "playlist.itemAction", id = row.Id, action = "record" }));
            if (row.State == "played" || row.State == "skipped" || row.State == "error") Add(global::Radiofrog.Core.L.T("Erneut einplanen"), () => Send(new { type = "playlist.reset", id = row.Id }));
            cm.Items.Add(new Separator());
            Add(global::Radiofrog.Core.L.T("Nach oben schieben"), () => MoveRow(row, idx - 1), global::Radiofrog.Core.L.T("Strg+Pfeil hoch"));
            Add(global::Radiofrog.Core.L.T("Nach unten schieben"), () => MoveRow(row, idx + 1), global::Radiofrog.Core.L.T("Strg+Pfeil runter"));
            Add(global::Radiofrog.Core.L.T("Auf eine Cart-Taste legen …"), () => AskCart.Show(this, null, (page, index) => Send(new { type = "cart.assign", page, index, paths = new[] { it.T.Path }, cues = new[] { new[] { it.T.CueIn, it.T.CueOut } } })));
            cm.Items.Add(new Separator());
            Add(ids.Count > 1 ? ids.Count + global::Radiofrog.Core.L.T(" Einträge entfernen") : global::Radiofrog.Core.L.T("Entfernen"), () => TrashPlaylistItems(ids), global::Radiofrog.Core.L.T("Entf"));
            return cm;
        }

        static object RowAt(object source)
        {
            var d = source as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return (d as ListBoxItem)?.DataContext;
        }

        /// <summary>„Als Nächstes“: vor den ersten noch nicht laufenden Titel – auch vor einen bereits geladenen, der dann zurückgestellt wird.</summary>
        /// <summary>Datei als Nächstes einfügen.</summary>
        public void InsertNext(string path) => Send(new { type = "playlist.add", paths = new[] { path }, index = NextInsertIndex() });

        int NextInsertIndex() => Full?.Playlist.FindIndex(x => x.State == "pending" || x.State == "loaded") ?? -1;

        // ══════════════ Ziehen und Ablegen ══════════════
        Point _dragStart;
        PlaylistRow _dragRow;
        ListBoxItem _dropMarked;

        /// <summary>pl | lib | cart | files | null</summary>
        static string DropKind(DragEventArgs e)
        {
            if (e.Data.GetDataPresent("radiolist/pl")) return "pl";
            if (e.Data.GetDataPresent("radiolist/lib")) return "lib";
            if (e.Data.GetDataPresent("radiolist/cart")) return "cart";
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) return "files";
            return null;
        }

        void MarkDrop(DragEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            var li = d as ListBoxItem;
            if (li == _dropMarked) return;
            ClearDropMark();
            _dropMarked = li;
            if (li != null) { li.BorderThickness = new Thickness(0, 3, 0, 0); li.SetResourceReference(Control.BorderBrushProperty, "Rl.Accent"); }
        }
        void ClearDropMark()
        {
            if (_dropMarked != null) { _dropMarked.ClearValue(Control.BorderThicknessProperty); _dropMarked.ClearValue(Control.BorderBrushProperty); _dropMarked = null; }
        }

        void AutoScroll(DragEventArgs e)
        {
            var sv = FindChild<ScrollViewer>(_plList);
            if (sv == null) return;
            var y = e.GetPosition(_plList).Y;
            if (y < 30) sv.LineUp(); else if (y > _plList.ActualHeight - 30) sv.LineDown();
        }

        static T FindChild<T>(DependencyObject d) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is T t) return t;
                var r = FindChild<T>(c);
                if (r != null) return r;
            }
            return null;
        }

        void DropOnPlaylist(DragEventArgs e, int index)
        {
            switch (DropKind(e))
            {
                case "pl":
                {
                    var id = (string)e.Data.GetData("radiolist/pl");
                    int to = index < 0 ? _rows.Count : index;
                    int from = _rows.ToList().FindIndex(r => r.Id == id);
                    if (from < 0) return;
                    if (from < to) to--;
                    if (from != to) Send(new { type = "playlist.move", id, index = to });
                    break;
                }
                case "lib": Send(new { type = "playlist.add", paths = (string[])e.Data.GetData("radiolist/lib"), index }); break;
                case "cart":
                {
                    var c = (int[])e.Data.GetData("radiolist/cart");
                    var s = Full?.CartPages.ElementAtOrDefault(c[0])?.Slots.ElementAtOrDefault(c[1]);
                    if (s != null) Send(new { type = "playlist.add", paths = new[] { s.Path }, index });
                    break;
                }
                case "files":
                {
                    var files = MainWindow.ExpandFiles((string[])e.Data.GetData(DataFormats.FileDrop));
                    if (files.Count > 0) Send(new { type = "playlist.add", paths = files, index });
                    break;
                }
            }
        }
    }
}
