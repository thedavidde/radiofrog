using System;
using System.Collections.Generic;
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
        TextBlock _station;
        Border _onAir;
        TextBlock _onAirText;
        ToggleButton _auto, _assist, _talk, _mon, _rec, _autoNext;
        MenuItem _miSimple, _miLevel, _miStatus, _miDuckTxt, _miHideBtn;

        Border _silence; TextBlock _silenceText;
        Button _next, _ad, _news, _midiChip;
        StackPanel _streamChips;
        QuietText _clock;
        Menu _menu;
        MenuItem _miPlMulti, _miMixer, _miCartFaders, _miRamp, _miNotes, _miStreams;
        string _chipIds = "";

        FrameworkElement BuildTop()
        {
            var g = new Grid { Margin = new Thickness(10, 2, 10, 4) };
            // linke Knöpfe dürfen umbrechen (zweite Zeile auf schmalen Bildschirmen statt abgeschnitten)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            AutomationProperties.SetName(g, global::Radiofrog.Core.L.T("Sendestatus"));

            var left = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _menu = BuildMenu();
            left.Children.Add(_menu);
            _station = new TextBlock { Text = "Radiofrog", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 14, 0) };
            _station.Visibility=Visibility.Collapsed;

            _onAirText = new TextBlock { Text = "ON AIR", FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            _onAir = new Border { Child = _onAirText, Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = global::Radiofrog.Core.L.T("Leuchtet, sobald ein Mikrofon offen ist") };
            _onAir.SetResourceReference(Border.BorderBrushProperty, "Rl.LineStrong");
            _onAirText.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg3");
            AutomationProperties.SetName(_onAir, global::Radiofrog.Core.L.T("On Air: aus"));
            left.Children.Add(_onAir);
            // Stille-Alarm: groß und rot, solange auf Sendung nichts zu hören ist (Ansage kommt zusätzlich als Fehlermeldung)
            _silenceText = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            _silenceText.SetResourceReference(TextBlock.ForegroundProperty, "Rl.OnAir");
            _silence = new Border { Child = _silenceText, Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            _silence.SetResourceReference(Border.BorderBrushProperty, "Rl.OnAir");
            _silence.SetResourceReference(Border.BackgroundProperty, "Rl.OnAirSoft");
            left.Children.Add(_silence);

            var seg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(seg, global::Radiofrog.Core.L.T("Betriebsart"));
            _auto = UiKit.Toggle("Automation", "Automation", global::Radiofrog.Core.L.T("Automation (F5): Titel laufen von selbst nacheinander"), () => Cmd("AUTOMATION 1 ON"), "F5");
            _assist = UiKit.Toggle("Assist", "Assist", global::Radiofrog.Core.L.T("Assist: Du startest jeden Titel selbst"), () => Cmd("AUTOMATION 1 OFF"));
            seg.Children.Add(_auto); seg.Children.Add(_assist);
            left.Children.Add(seg);

            _next = UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Next24, global::Radiofrog.Core.L.T("Weiter"), global::Radiofrog.Core.L.T("Weiter"), global::Radiofrog.Core.L.T("Nächsten Titel starten, laufenden ausblenden (Leertaste)"), () => Cmd("PLAYLIST 1 NEXT"), global::Radiofrog.Core.L.T("Leertaste"));
            _talk = UiKit.Toggle("Talkover", "Talkover", global::Radiofrog.Core.L.T("Musik absenken (F6)"), () => Cmd("TALKOVER ON/OFF"), "F6");
            _ad = UiKit.Btn(global::Radiofrog.Core.L.T("Werbung"), global::Radiofrog.Core.L.T("Werbung"), global::Radiofrog.Core.L.T("laut.fm-Werbung auslösen (Werbe-Trigger)"), AdClick);
            _news = UiKit.Btn(global::Radiofrog.Core.L.T("Nachrichten"), global::Radiofrog.Core.L.T("Nachrichten"), global::Radiofrog.Core.L.T("laut.fm-Nachrichten einplanen"), NewsClick);
            AutomationProperties.SetItemStatus(_news, global::Radiofrog.Core.L.T("öffnet ein Menü"));
            _autoNext = UiKit.Toggle(global::Radiofrog.Core.L.T("Auto-Weiter"), global::Radiofrog.Core.L.T("Auto-Weiter"), global::Radiofrog.Core.L.T("Nach dem laufenden Titel startet einmal der nächste – ohne Automation (Umschalt+F5)"), () => Cmd("AUTONEXT ON/OFF"), global::Radiofrog.Core.L.T("Umschalt+F5"));
            _mon = UiKit.Toggle("", global::Radiofrog.Core.L.T("Mithören an"), global::Radiofrog.Core.L.T("Lautsprecher/Kopfhörer stumm schalten – Stream und Aufnahme laufen weiter"), () => Cmd("MONITOR ON/OFF"));
            UiKit.SetIconText(_mon, Wpf.Ui.Controls.SymbolRegular.Speaker224, global::Radiofrog.Core.L.T("Mithören"));
            foreach (var b in new FrameworkElement[] { _next, _autoNext, _talk, _mon, _ad, _news }) { b.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(0, 2, 6, 2); left.Children.Add(b); }
            _ad.Visibility = Visibility.Collapsed;
            Grid.SetColumn(left, 0); g.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _streamChips = new StackPanel { Orientation = Orientation.Horizontal };
            AutomationProperties.SetName(_streamChips, "Streams");
            right.Children.Add(_streamChips);
            _rec = UiKit.Toggle("REC", global::Radiofrog.Core.L.T("Aufnahme starten"), global::Radiofrog.Core.L.T("Sendung mitschneiden"), () => Cmd("RECORD ON/OFF"));
            right.Children.Add(_rec);
            _midiChip = UiKit.Btn("MIDI", "MIDI-Controller", "MIDI-Controller", () => SettingsWindow.Open(this, "midi"));
            right.Children.Add(_midiChip);
            _clock = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Text = "00:00:00" };
            right.Children.Add(_clock);
            Grid.SetColumn(right, 2); g.Children.Add(right);
            return g;
        }

        // ── Menüleiste (Alt oder F10) ──
        Menu BuildMenu()
        {
            var m = new Menu { IsMainMenu = true, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            AutomationProperties.SetName(m, global::Radiofrog.Core.L.T("Menüleiste"));
            MenuItem I(string header, Action a, string gesture = null)
            {
                var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
                if(header.Contains("laut.fm")||header.Contains("Nachrichten")||header.Contains("Werbung"))mi.Tag="lautfmFeature";
                if (gesture != null) AutomationProperties.SetAcceleratorKey(mi, gesture);
                mi.Click += (_, __) => a();
                return mi;
            }
            MenuItem Top(string header, params object[] items)
            {
                var t = new MenuItem { Header = header, Margin=new Thickness(5,0,5,0),Padding=new Thickness(10,6,10,6) };
                foreach (var it in items) t.Items.Add(it is string ? (object)new Separator() : it);
                return t;
            }

            // Zugriffstasten so gewählt, dass sie nicht mit den Vorlese-Tasten (Alt+1/2/R/N/E/M/S/V/W/U/P/C/B/X) kollidieren
            m.Items.Add(Top(global::Radiofrog.Core.L.T("_Datei"),
                I(global::Radiofrog.Core.L.T("Sendung füllen …"), () => FillDialog.Show(this), global::Radiofrog.Core.L.T("Strg+L")),
                I(global::Radiofrog.Core.L.T("Musikdatenbank …"), () => MusicDbDialog.Show(this), global::Radiofrog.Core.L.T("Strg+Umschalt+M")),
                I(global::Radiofrog.Core.L.T("Dateien zur Playlist …"), () => Send(new { type = "playlist.addFiles" })),
                I(global::Radiofrog.Core.L.T("Playlist öffnen …"), () => Send(new { type = "playlist.open" }), global::Radiofrog.Core.L.T("Strg+O")),
                I(global::Radiofrog.Core.L.T("Playlist anhängen …"), () => Send(new { type = "playlist.open", mode = "append" })),
                I(global::Radiofrog.Core.L.T("Playlist speichern …"), () => Send(new { type = "playlist.save" }), global::Radiofrog.Core.L.T("Strg+S")),
                "-",
                I(global::Radiofrog.Core.L.T("Cartwall laden …"), () => Send(new { type = "cartset.open" })),
                I(global::Radiofrog.Core.L.T("Cartwall speichern …"), () => Send(new { type = "cartset.save" })),
                "-",
                I(global::Radiofrog.Core.L.T("Aufnahmen-Ordner öffnen"), () => Send(new { type = "record.open" })),
                I(global::Radiofrog.Core.L.T("Sendeprotokoll-Ordner öffnen"), () => Send(new { type = "log.open" })),
                "-",
                I(global::Radiofrog.Core.L.T("Systemsteuerung …"), () => SettingsWindow.Open(this, null), global::Radiofrog.Core.L.T("Strg+,")),
                I(global::Radiofrog.Core.L.T("VST3-Plugins …"), () => { if (_w.Plugins != null) PluginsDialog.Open(this, _w.Plugins); else Say(global::Radiofrog.Core.L.T("Plugin-Konfiguration konnte nicht geladen werden. Details stehen im Fehlerprotokoll.")); }, global::Radiofrog.Core.L.T("Strg+Umschalt+F12")),
                "-",
                I(global::Radiofrog.Core.L.T("Beenden"), () => Send(new { type = "app.exit" }), "Alt+F4")));

            _miStreams = new MenuItem { Header = "Streams" };
            _miStreams.SubmenuOpened += (_, __) => FillStreamMenu();
            _miStreams.Items.Add(new MenuItem { Header = "…" });
            m.Items.Add(Top("_Live",
                I(global::Radiofrog.Core.L.T("Weiter (nächster Titel)"), () => Cmd("PLAYLIST 1 NEXT"), global::Radiofrog.Core.L.T("Leertaste")),
                I(global::Radiofrog.Core.L.T("Automation an/aus"), () => Cmd("AUTOMATION 1 ON/OFF"), "F5"),
                I(global::Radiofrog.Core.L.T("Auto-Weiter (einmal den nächsten Titel automatisch)"), () => Cmd("AUTONEXT ON/OFF"), global::Radiofrog.Core.L.T("Umschalt+F5")),
                I(global::Radiofrog.Core.L.T("Talkover an/aus"), () => Cmd("TALKOVER ON/OFF"), "F6"),
                I(global::Radiofrog.Core.L.T("Mithören an/aus (Stream läuft weiter)"), () => Cmd("MONITOR ON/OFF")),
                I(global::Radiofrog.Core.L.T("Musik für den Gast an/aus (zweiter Abhörausgang, z. B. Discord)"), () => Cmd("GUESTMUSIC ON/OFF")),
                I(global::Radiofrog.Core.L.T("Hörerstatistik …"), () => ListenersDialog.Show(this)),
                I(global::Radiofrog.Core.L.T("Hörerzahl vorlesen"), () => Cmd("LISTENERS"), global::Radiofrog.Core.L.T("Strg+Umschalt+H")),
                I(global::Radiofrog.Core.L.T("Hörer-Überwachung an/aus"), () => Cmd("LISTENERS WATCH ON/OFF")),
                I(global::Radiofrog.Core.L.T("APC-Farbmodus an/aus"), () => Cmd("APC COLORMODE ON/OFF"), global::Radiofrog.Core.L.T("Shift + Taste rechts 8 am APC")),
                I(global::Radiofrog.Core.L.T("Alle Mikrofone aus"), () => Cmd("MIC ALL OFF")),
                I(global::Radiofrog.Core.L.T("Alle Carts ausblenden"), () => Cmd("CARTWALL FADEOUT ALL"), "Esc"),
                "-",
                I(global::Radiofrog.Core.L.T("Werbung auslösen"), AdClick),
                Top(global::Radiofrog.Core.L.T("Nachrichten"),
                    I(global::Radiofrog.Core.L.T("Nachrichten + Wetter als Nächstes"), () => News("NEWS 1 NEXT")),
                    I(global::Radiofrog.Core.L.T("Nachrichten + Wetter sofort"), () => News("NEWS 1 NOW")),
                    I(global::Radiofrog.Core.L.T("Nur Nachrichten als Nächstes"), () => News("NEWS 2 NEXT")),
                    I(global::Radiofrog.Core.L.T("Nur Wetter als Nächstes"), () => News("NEWS 3 NEXT")),
                    "-",
                    I(global::Radiofrog.Core.L.T("laut.fm-Einstellungen …"), () => SettingsWindow.Open(this, "lautfm"))),
                "-",
                I(global::Radiofrog.Core.L.T("Aufnahme an/aus"), () => Cmd("RECORD ON/OFF")),
                _miStreams));

            _miSimple = I(global::Radiofrog.Core.L.T("Einfache Ansicht"), () => SetView(!_simple), global::Radiofrog.Core.L.T("Strg+Umschalt+E"));
            _miSimple.IsCheckable = true;
            _miPlMulti = I(global::Radiofrog.Core.L.T("Playlist mehrspaltig"), () => TogglePlaylistMulti()); _miPlMulti.IsCheckable = true;
            _miMixer = I(global::Radiofrog.Core.L.T("Mischpult anzeigen"), () => Send(new { type = "app.toggleMixer" }));
            _miMixer.IsCheckable = true;
            _miCartFaders = I(global::Radiofrog.Core.L.T("Regler an den Cart-Tasten"), () => ShowCartFaders(!_cartFadersOn, true));
            _miCartFaders.IsCheckable = true;
            _miRamp = I(global::Radiofrog.Core.L.T("Intro-Countdown über der Playlist"), () => Send(new { type = "ui.prefs", showRamp = !(Full?.Settings.ShowRamp ?? true) }));
            _miRamp.IsCheckable = true;
            _miNotes = I(global::Radiofrog.Core.L.T("Notizen anzeigen"), () => { bool on = !(Full?.Settings.ShowNotes ?? true); Send(new { type = "ui.prefs", showNotes = on }); if (on) Dispatcher.BeginInvoke((Action)(() => { _tabs.SelectedItem = _tabNotes; _notes.Focus(); })); }, global::Radiofrog.Core.L.T("Strg+Umschalt+N"));
            _miNotes.IsCheckable = true;
            _miLevel = I(global::Radiofrog.Core.L.T("Sendepegel"), () => Send(new { type = "ui.prefs", showMixLevel = !(Full?.Settings.ShowMixLevel ?? true) })); _miLevel.IsCheckable = true;
            _miStatus = I(global::Radiofrog.Core.L.T("Status (Stream und Aufnahme)"), () => Send(new { type = "ui.prefs", showMixStatus = !(Full?.Settings.ShowMixStatus ?? true) })); _miStatus.IsCheckable = true;
            _miDuckTxt = I(global::Radiofrog.Core.L.T("Talkover-Hinweis"), () => Send(new { type = "ui.prefs", showMixDuck = !(Full?.Settings.ShowMixDuck ?? true) })); _miDuckTxt.IsCheckable = true;
            _miHideBtn = I(global::Radiofrog.Core.L.T("Knopf „Mischpult ausblenden“"), () => Send(new { type = "ui.prefs", showMixHide = !(Full?.Settings.ShowMixHide ?? true) })); _miHideBtn.IsCheckable = true;
            _miThird = I(global::Radiofrog.Core.L.T("Dritter Player (C)"), () => Send(new { type = "ui.prefs", thirdPlayer = !_threePlayers }), global::Radiofrog.Core.L.T("Strg+Umschalt+3"));
            _miThird.IsCheckable = true;
            var view = Top(global::Radiofrog.Core.L.T("_Ansicht"),
                _miSimple, _miMixer, Top(global::Radiofrog.Core.L.T("Mischpult-Anzeigen"), _miLevel, _miStatus, _miDuckTxt, _miHideBtn), _miThird, _miCartFaders, _miRamp, _miNotes,
                _miPlMulti,
                I(global::Radiofrog.Core.L.T("Playlist-Spalten …"), () => PlaylistColumnsDialog.Show(this)),
                I(global::Radiofrog.Core.L.T("Fenster anpassen …"), () => EditLayout(), global::Radiofrog.Core.L.T("Strg+Umschalt+L")),
                I(global::Radiofrog.Core.L.T("Encoder-Status"), () => { _tabs.SelectedItem = _tabEnc; _tabEnc.Focus(); }),
                "-",
                I(global::Radiofrog.Core.L.T("Größer"), () => SetZoom(_zoom.ScaleX + 0.1, true), global::Radiofrog.Core.L.T("Strg+Plus")),
                I(global::Radiofrog.Core.L.T("Kleiner"), () => SetZoom(_zoom.ScaleX - 0.1, true), global::Radiofrog.Core.L.T("Strg+Minus")),
                I(global::Radiofrog.Core.L.T("Normale Größe"), () => SetZoom(1, true), global::Radiofrog.Core.L.T("Strg+0")),
                "-",
                Top(global::Radiofrog.Core.L.T("Farbschema"),
                    I(global::Radiofrog.Core.L.T("Wie Windows"), () => Send(new { type = "app.theme", mode = "system" })),
                    I(global::Radiofrog.Core.L.T("Dunkel"), () => Send(new { type = "app.theme", mode = "dark" })),
                    I(global::Radiofrog.Core.L.T("Hell"), () => Send(new { type = "app.theme", mode = "light" })),
                    I(global::Radiofrog.Core.L.T("Dunkel, hoher Kontrast"), () => Send(new { type = "app.theme", mode = "darkHc" })),
                    I(global::Radiofrog.Core.L.T("Hell, hoher Kontrast"), () => Send(new { type = "app.theme", mode = "lightHc" }))));
            view.SubmenuOpened += (_, __) =>
            {
                _miSimple.IsChecked = _simple;
                _miMixer.IsChecked = Full?.Settings.ShowMixer ?? true;
                _miThird.IsChecked = _threePlayers;
                _miLevel.IsChecked = Full?.Settings.ShowMixLevel ?? true; _miStatus.IsChecked = Full?.Settings.ShowMixStatus ?? true;
                _miDuckTxt.IsChecked = Full?.Settings.ShowMixDuck ?? true; _miHideBtn.IsChecked = Full?.Settings.ShowMixHide ?? true;
                _miCartFaders.IsChecked = _cartFadersOn;
                _miRamp.IsChecked = Full?.Settings.ShowRamp ?? true;
                _miNotes.IsChecked = Full?.Settings.ShowNotes ?? true;
                _miPlMulti.IsChecked = Full?.Settings.PlaylistMulti ?? false;
            };
            m.Items.Add(view);

            m.Items.Add(Top(global::Radiofrog.Core.L.T("_Hilfe"),
                I(global::Radiofrog.Core.L.T("Tastaturbedienung und Vorlesen"), () => KeyHelp.Show(this), global::Radiofrog.Core.L.T("Strg+F1")),
                I(global::Radiofrog.Core.L.T("Einführung"), () => Tour.Show(this)),
                I(global::Radiofrog.Core.L.T("Automatische laut.fm-Warnungen …"), () => RotationDialog.Show(this)),
                "-",
                I(global::Radiofrog.Core.L.T("Nach Updates suchen …"), () => SettingsWindow.Open(this, "about")),
                I(global::Radiofrog.Core.L.T("Über Radiofrog"), () => SettingsWindow.Open(this, "about"))));
            return m;
        }

        void FillStreamMenu()
        {
            _miStreams.Items.Clear();
            var list = Tick?.Streams ?? new List<StreamTick>();
            if (list.Count == 0)
            {
                var mi = new MenuItem { Header = global::Radiofrog.Core.L.T("Stream einrichten …") };
                mi.Click += (_, __) => SettingsWindow.Open(this, "stream");
                _miStreams.Items.Add(mi);
                return;
            }
            foreach (var s in list)
            {
                var id = s.Id;
                var mi = new MenuItem { Header = s.Name + (s.Status == "online" ? " trennen" : s.Running ? " (" + s.Status + ") trennen" : " verbinden") };
                mi.Click += (_, __) => StreamToggle(id);
                _miStreams.Items.Add(mi);
            }
        }

        void News(string cmd) => Cmd(cmd);

        void NewsClick()
        {
            if (Tick != null && !Tick.News.Configured) { SettingsWindow.Open(this, "lautfm"); return; }
            var cm = new ContextMenu { PlacementTarget = _news, Placement = PlacementMode.Bottom };
            void Add(string h, Action a) { var mi = new MenuItem { Header = h }; mi.Click += (_, __) => a(); cm.Items.Add(mi); }
            Add(global::Radiofrog.Core.L.T("Nachrichten + Wetter als Nächstes"), () => Cmd("NEWS 1 NEXT"));
            Add(global::Radiofrog.Core.L.T("Nachrichten + Wetter sofort"), () => Cmd("NEWS 1 NOW"));
            cm.Items.Add(new Separator());
            Add(global::Radiofrog.Core.L.T("Nur Nachrichten als Nächstes"), () => Cmd("NEWS 2 NEXT"));
            Add(global::Radiofrog.Core.L.T("Nur Wetter als Nächstes"), () => Cmd("NEWS 3 NEXT"));
            cm.Items.Add(new Separator());
            Add(global::Radiofrog.Core.L.T("laut.fm-Einstellungen …"), () => SettingsWindow.Open(this, "lautfm"));
            cm.IsOpen = true;
        }

        void AdClick()
        {
            var a = Tick?.Ad;
            if (a?.State == "blocked") { Toast(global::Radiofrog.Core.L.F("Zu früh: zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter {0}).",a.Last), "warn"); return; }
            if (a?.State == "done" && MessageBox.Show(_w, global::Radiofrog.Core.L.T("Werbung lief in dieser halben Stunde schon. Trotzdem noch einmal auslösen?"), "Radiofrog", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Cmd("ADBREAK");
        }

        void StreamToggle(string id)
        {
            var s = Tick?.Streams.FirstOrDefault(x => x.Id == id);
            if (s != null && s.Running && s.Status == "online"
                && MessageBox.Show(_w, $"Stream „{s.Name}“ wirklich beenden?", "Radiofrog", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Send(new { type = "stream.toggle", id });
        }

        void RenderTop(TickDto t)
        {
            _clock.SetText(t.Now);
            _onAir.SetResourceReference(Border.BackgroundProperty, t.OnAir ? "Rl.OnAirSoft" : "Rl.Layer");
            _onAir.SetResourceReference(Border.BorderBrushProperty, t.OnAir ? "Rl.OnAir" : "Rl.LineStrong");
            _onAirText.SetResourceReference(TextBlock.ForegroundProperty, t.OnAir ? "Rl.OnAir" : "Rl.Fg3");
            UiKit.Name(_onAir, t.OnAir ? global::Radiofrog.Core.L.T("On Air: Mikrofon offen") : global::Radiofrog.Core.L.T("On Air: aus"));
            UiKit.Check(_auto, t.Automation);
            UiKit.Check(_assist, !t.Automation);
            UiKit.Check(_talk, t.Talkover);
            UiKit.Check(_autoNext, t.AutoNext);
            UiKit.Name(_autoNext, t.AutoNext ? global::Radiofrog.Core.L.T("Auto-Weiter an: nach diesem Titel startet einmal der nächste") : global::Radiofrog.Core.L.T("Auto-Weiter"));
            UiKit.Vis(_silence, t.Silence > 0);
            if (t.Silence > 0) { UiKit.Text(_silenceText, global::Radiofrog.Core.L.F("STILLE {0} s", t.Silence)); UiKit.Name(_silence, global::Radiofrog.Core.L.F("Stille auf Sendung seit {0} Sekunden", t.Silence)); }
            UiKit.Check(_mon, t.MonitorMute);
            UiKit.SetIconText(_mon, t.MonitorMute ? Wpf.Ui.Controls.SymbolRegular.SpeakerMute24 : Wpf.Ui.Controls.SymbolRegular.Speaker224, t.MonitorMute ? global::Radiofrog.Core.L.T("Mithören aus") : global::Radiofrog.Core.L.T("Mithören"));
            UiKit.Name(_mon, t.MonitorMute ? global::Radiofrog.Core.L.T("Mithören aus, Stream läuft weiter. Einschalten") : global::Radiofrog.Core.L.T("Mithören an"));
            UiKit.Check(_rec, t.Rec.On);
            UiKit.SetIconText(_rec, Wpf.Ui.Controls.SymbolRegular.Record24, t.Rec.On ? "REC " + Fmt.Time(t.Rec.Secs, false) : "REC");
            UiKit.Name(_rec, t.Rec.On ? global::Radiofrog.Core.L.T("Aufnahme läuft, beenden") : global::Radiofrog.Core.L.T("Aufnahme starten"));
            UiKit.Tip(_rec, t.Rec.On ? global::Radiofrog.Core.L.T("Aufnahme läuft: ") + t.Rec.File : t.Rec.Error != null ? global::Radiofrog.Core.L.T("Aufnahme-Fehler: ") + t.Rec.Error : global::Radiofrog.Core.L.T("Sendung mitschneiden"));
            if (t.Rec.On) _rec.SetResourceReference(Control.ForegroundProperty, "Rl.OnAir"); else _rec.ClearValue(Control.ForegroundProperty);

            // Stream-Knöpfe
            var ids = string.Join("|", t.Streams.Select(s => s.Id + s.Name));
            if (ids != _chipIds)
            {
                _chipIds = ids;
                _streamChips.Children.Clear();
                if (t.Streams.Count == 0) _streamChips.Children.Add(UiKit.Btn(global::Radiofrog.Core.L.T("Kein Stream"), global::Radiofrog.Core.L.T("Kein Stream eingerichtet. Einrichten"), global::Radiofrog.Core.L.T("Stream einrichten"), () => SettingsWindow.Open(this, "stream")));
                foreach (var s in t.Streams)
                {
                    var id = s.Id;
                    var b = UiKit.Btn(s.Name, s.Name, "", () => StreamToggle(id));
                    b.Tag = id;
                    _streamChips.Children.Add(b);
                }
            }
            foreach (var b in _streamChips.Children.OfType<Button>())
            {
                var s = t.Streams.FirstOrDefault(x => x.Id == (string)b.Tag);
                if (s == null) continue;
                bool online = s.Status == "online";
                var label = online ? $"{s.Name} · {s.Kbps}k" : s.Running ? $"{s.Name} · {s.Status}" : s.Name;
                UiKit.SetIconText(b, online ? Wpf.Ui.Controls.SymbolRegular.Live24 : Wpf.Ui.Controls.SymbolRegular.PlugDisconnected24, label);
                if (online) b.SetResourceReference(Control.ForegroundProperty, "Rl.Go");
                else if (s.Running && s.Error != null) b.SetResourceReference(Control.ForegroundProperty, "Rl.OnAir");
                else if (s.Running) b.SetResourceReference(Control.ForegroundProperty, "Rl.Pfl");
                else b.ClearValue(Control.ForegroundProperty);
                UiKit.Name(b, $"Stream {s.Name}: " + (online ? global::Radiofrog.Core.L.T("verbunden, klicken zum Beenden") : s.Running ? s.Status + (s.Error != null ? global::Radiofrog.Core.L.T(", Fehler ") + s.Error : "") + global::Radiofrog.Core.L.T(", klicken zum Beenden") : global::Radiofrog.Core.L.T("aus, klicken zum Verbinden")));
                UiKit.Tip(b, online ? global::Radiofrog.Core.L.F("Sendet seit {0} ({1} {2} kbit/s, {3} MB). Klicken zum Beenden.",s.Since,(s.Format ?? "").ToUpperInvariant(),s.Kbps,s.Kb / 1024) : (s.Error != null ? global::Radiofrog.Core.L.T("Fehler: ") + s.Error + ". " : "") + (s.Running ? global::Radiofrog.Core.L.T("Klicken zum Beenden.") : global::Radiofrog.Core.L.T("Klicken zum Verbinden.")));
            }

            bool colorMode = t.Midi.ColorMode != null;
            UiKit.SetIconText(_midiChip, colorMode ? Wpf.Ui.Controls.SymbolRegular.Color24 : t.Midi.Connected ? Wpf.Ui.Controls.SymbolRegular.PlugConnected24 : Wpf.Ui.Controls.SymbolRegular.PlugDisconnected24,
                colorMode ? global::Radiofrog.Core.L.F("Farbmodus: {0}", t.Midi.ColorMode) : t.Midi.Connected ? "MIDI" : global::Radiofrog.Core.L.T("MIDI aus"));
            if (colorMode) _midiChip.SetResourceReference(Control.ForegroundProperty, "Rl.Pfl"); else if (t.Midi.Connected) _midiChip.SetResourceReference(Control.ForegroundProperty, "Rl.Go"); else _midiChip.ClearValue(Control.ForegroundProperty);
            UiKit.Tip(_midiChip, t.Midi.Status);
            if (colorMode) UiKit.Name(_midiChip, global::Radiofrog.Core.L.F("APC-Farbmodus an, Pinsel {0}. Einstellungen öffnen", t.Midi.ColorMode)); else UiKit.Name(_midiChip, global::Radiofrog.Core.L.T("MIDI-Controller: ") + (t.Midi.Connected ? t.Midi.Status : global::Radiofrog.Core.L.T("nicht verbunden")) + global::Radiofrog.Core.L.T(". Einstellungen öffnen"));

            SetLautfmMenuVisibility(_menu.Items,t.LautfmActive);
            RenderAd(t);
            UiKit.Vis(_ad,t.LautfmActive&&t.Ad.Enabled&&!_simple);
            UiKit.Vis(_news,t.LautfmActive&&!_simple);
            UiKit.Tip(_news, t.News.Configured ? $"laut.fm-{new[] { "", "Nachrichten + Wetter", "Nachrichten", "Wetter" }[Math.Max(0, Math.Min(3, t.News.Kind))]} einplanen" + (string.IsNullOrEmpty(t.News.Status) ? "" : " · " + t.News.Status) : global::Radiofrog.Core.L.T("laut.fm-Nachrichten einrichten (Station + API-Schlüssel)"));
            _news.Content = t.News.Loading ? global::Radiofrog.Core.L.T("Nachrichten …") : global::Radiofrog.Core.L.T("Nachrichten");
            UiKit.Vis(_cartMode, t.Carts.Mode == "pfl");
        }

        static void SetLautfmMenuVisibility(ItemCollection items,bool active)
        {
            foreach(var item in items)if(item is MenuItem mi){if((mi.Tag as string)=="lautfmFeature")mi.Visibility=active?Visibility.Visible:Visibility.Collapsed;if(mi.HasItems)SetLautfmMenuVisibility(mi.Items,active);}
        }
        void RenderAd(TickDto t)
        {
            var a = t.Ad;
            UiKit.Vis(_ad, a.Enabled);
            if (!a.Enabled) return;
            string Until(int s) => DateTime.Now.AddSeconds(s).ToString("HH:mm");
            string Mm(int s) => Fmt.Time(Math.Max(0, s));
            string txt;
            switch (a.State)
            {
                case "allowed": txt = global::Radiofrog.Core.L.T("Werbung · bis ") + Until(a.Remain); break;
                case "due": txt = global::Radiofrog.Core.L.T("Werbung fällig · ") + Mm(a.Remain); break;
                case "urgent": txt = global::Radiofrog.Core.L.T("Werbung jetzt! ") + Mm(a.Remain); break;
                case "armed": txt = global::Radiofrog.Core.L.T("Werbung vorgemerkt"); break;
                case "done": txt = global::Radiofrog.Core.L.T("Werbung erledigt · ") + a.Last; break;
                case "blocked": txt = global::Radiofrog.Core.L.T("Werbung ab ") + Until(a.AllowedIn); break;
                default: txt = global::Radiofrog.Core.L.T("Werbung"); break;
            }
            if (!Equals(_ad.Content, txt)) _ad.Content = txt;
            string tip;
            switch (a.State)
            {
                case "off": tip = global::Radiofrog.Core.L.T("Nicht live – Werbung zählt nur, wenn ein Stream verbunden ist. Klick löst trotzdem aus."); break;
                case "allowed": tip = global::Radiofrog.Core.L.T("Werbe-Trigger möglich. laut.fm verlangt einen pro halber Stunde (mindestens 15 Minuten Abstand). Klick löst jetzt aus."); break;
                case "due": tip = global::Radiofrog.Core.L.T("Werbung in dieser halben Stunde noch offen.") + (a.Auto ? global::Radiofrog.Core.L.T(" Radiofrog merkt sie für den nächsten Titelwechsel vor.") : "") + global::Radiofrog.Core.L.T(" Klick löst jetzt aus."); break;
                case "urgent": tip = global::Radiofrog.Core.L.T("Nur noch wenige Minuten in dieser halben Stunde – jetzt Werbung auslösen!"); break;
                case "armed": tip = global::Radiofrog.Core.L.T("Bei laut.fm für den nächsten Titelwechsel vorgemerkt. Klick löst sofort aus."); break;
                case "done": tip = global::Radiofrog.Core.L.F("Werbung in dieser halben Stunde gelaufen ({0}).",a.Last); break;
                case "blocked": tip = global::Radiofrog.Core.L.F("Zwischen zwei Werbe-Triggern müssen 15 Minuten liegen (letzter: {0}).",a.Last); break;
                default: tip = ""; break;
            }
            if (a.Missed > 0) tip += $" Heute verpasst: {a.Missed}.";
            UiKit.Tip(_ad, tip);
            // Name nur mit Zustand, ohne Sekunden – sonst liest der Screenreader den fokussierten Knopf dauernd neu vor
            var name = a.State == "due" ? global::Radiofrog.Core.L.T("Werbung fällig") : a.State == "urgent" ? global::Radiofrog.Core.L.T("Werbung jetzt senden") : a.State == "done" ? global::Radiofrog.Core.L.T("Werbung erledigt um ") + a.Last : a.State == "armed" ? global::Radiofrog.Core.L.T("Werbung vorgemerkt") : a.State == "blocked" ? global::Radiofrog.Core.L.T("Werbung gesperrt bis ") + Until(a.AllowedIn) : global::Radiofrog.Core.L.T("Werbung auslösen");
            UiKit.Name(_ad, name);
            AutomationProperties.SetHelpText(_ad, tip);
            if (a.State == "urgent") _ad.SetResourceReference(Control.ForegroundProperty, "Rl.OnAir");
            else if (a.State == "due" || a.State == "armed") _ad.SetResourceReference(Control.ForegroundProperty, "Rl.Pfl");
            else if (a.State == "done") _ad.SetResourceReference(Control.ForegroundProperty, "Rl.Go");
            else _ad.ClearValue(Control.ForegroundProperty);
        }
    }
}
