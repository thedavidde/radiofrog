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
        sealed class PlayerUi
        {
            public string Name;
            public Pane Root;
            public TextBlock State, NextPill, TypePill, Title, Artist, Sr;
            public QuietText Remain, Elapsed, Intro;
            public WaveView Wave;
            public TextBlock Error;
            public ToggleButton Pfl;
            public DbSlider Fader;
            public Meter Meter;
            public QuietText Db;
            public Border Badge;
        }
        readonly Dictionary<string, PlayerUi> _players = new Dictionary<string, PlayerUi>();
        FrameworkElement _playersPanel;
        UniformGrid _playersGrid;
        Button _addPlayerBtn;
        MenuItem _miThird;
        bool _threePlayers, _viewReady2;

        /// <summary>Dritten Player zeigen oder verbergen, je nachdem, ob die Engine ihn hat.</summary>
        void ApplyPlayerCount(bool three)
        {
            if (three == _threePlayers) return;
            _threePlayers = three;
            _playersGrid.Columns = three ? 3 : 2;
            UiKit.Vis(_players["C"].Root, three);
            _addPlayerBtn.Content = three ? "\u2212" : "+";
            UiKit.Name(_addPlayerBtn, three ? global::Radiofrog.Core.L.T("Dritten Player entfernen") : global::Radiofrog.Core.L.T("Dritten Player hinzufügen"));
            UiKit.Tip(_addPlayerBtn, three ? global::Radiofrog.Core.L.T("Dritten Player entfernen (nur, wenn er nicht läuft)") : global::Radiofrog.Core.L.T("Dritten Player hinzufügen"));
            if (_viewReady2) Say(three ? global::Radiofrog.Core.L.T("Player C hinzugefügt.") : global::Radiofrog.Core.L.T("Player C entfernt."), true);
            _viewReady2 = true;
            _players["B"].Root.Margin = new Thickness(5, 0, three ? 5 : 0, 0);
            BuildStrips();
        }

        FrameworkElement BuildPlayers()
        {
            var g = new UniformGrid { Columns = 2, Rows = 1 };
            AutomationProperties.SetName(g, "Player");
            int n = 1;
            foreach (var name in new[] { "A", "B", "C" })
            {
                var p = BuildPlayer(name, n++);
                p.Root.Margin = new Thickness(name == "A" ? 0 : 5, 0, name == "C" ? 0 : 5, 0);
                if (name == "C") p.Root.Visibility = Visibility.Collapsed; // erst mit „Dritter Player“ (nach Neustart)
                g.Children.Add(p.Root);
                _players[name] = p;
            }
            _playersGrid = g;
            // Am rechten Rand erscheint beim Hinfahren (oder beim Tab-Fokus) ein Plus: dritten Player hinzufügen / mit Minus wieder entfernen
            var wrap = new Grid();
            wrap.Children.Add(g);
            _addPlayerBtn = UiKit.Btn("+", global::Radiofrog.Core.L.T("Dritten Player hinzufügen"), global::Radiofrog.Core.L.T("Dritten Player hinzufügen"), () => Send(new { type = "ui.prefs", thirdPlayer = !_threePlayers }));
            _addPlayerBtn.Width = 22; _addPlayerBtn.Height = 22; _addPlayerBtn.MinWidth = 0; _addPlayerBtn.MinHeight = 0; _addPlayerBtn.Padding = new Thickness(0);
            _addPlayerBtn.FontSize = 16; _addPlayerBtn.VerticalAlignment = VerticalAlignment.Center;
            var strip = new Border { Width = 26, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent, Child = _addPlayerBtn, Opacity = 0 };
            strip.MouseEnter += (_, __) => strip.Opacity = 1;
            strip.MouseLeave += (_, __) => { if (!_addPlayerBtn.IsKeyboardFocused) strip.Opacity = 0; };
            _addPlayerBtn.GotKeyboardFocus += (_, __) => strip.Opacity = 1;
            _addPlayerBtn.LostKeyboardFocus += (_, __) => { if (!strip.IsMouseOver) strip.Opacity = 0; };
            wrap.Children.Add(strip);
            _playersPanel = wrap;
            return wrap;
        }

        PlayerUi BuildPlayer(string name, int n)
        {
            var p = new PlayerUi { Name = name, Root = new Pane("Player " + name) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var main = new StackPanel();

            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            p.Badge = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0), Child = new TextBlock { Text = name, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            p.Badge.SetResourceReference(Border.BackgroundProperty, "Rl.Layer2");
            head.Children.Add(p.Badge);
            p.State = new TextBlock { Text = global::Radiofrog.Core.L.T("LEER"), FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            p.State.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            head.Children.Add(p.State);
            p.NextPill = new TextBlock { Text = global::Radiofrog.Core.L.T("als Nächstes"), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            p.NextPill.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Accent");
            head.Children.Add(p.NextPill);
            p.TypePill = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            head.Children.Add(p.TypePill);
            main.Children.Add(head);

            // Zusammenfassung für Screenreader (ändert sich nur bei Zustands-/Titelwechsel)
            p.Sr = new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false };
            main.Children.Add(p.Sr);
            p.Title = new TextBlock { Text = "–", FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            p.Artist = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            p.Artist.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            main.Children.Add(p.Title); main.Children.Add(p.Artist);

            var times = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            p.Remain = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 30, FontWeight = FontWeights.SemiBold, Text = "0:00.0" };
            var sub = new StackPanel { Margin = new Thickness(10, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            p.Elapsed = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5 };
            p.Elapsed.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            p.Intro = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            p.Intro.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Pfl");
            sub.Children.Add(p.Elapsed); sub.Children.Add(p.Intro);
            times.Children.Add(p.Remain); times.Children.Add(sub);
            main.Children.Add(times);

            p.Wave = new WaveView { Height = 42, Margin = new Thickness(0, 0, 0, 6), Peaks = Peaks, ToolTip = global::Radiofrog.Core.L.T("Klicken: Position setzen (nur wenn der Player nicht läuft; mit Umschalt auch auf Sendung)") };
            p.Wave.Clicked += (frac, shift) =>
            {
                var pd = Tick?.Players.FirstOrDefault(x => x.Name == name);
                var t = PlayerTrack(name);
                if (pd == null || t == null) return;
                if ((pd.State == "playing" || pd.State == "stopping") && !shift) { Toast(global::Radiofrog.Core.L.T("Player läuft – zum Springen Umschalt gedrückt halten."), "warn"); return; }
                Send(new { type = "player.seek", player = name, pos = frac * t.Dur });
            };
            main.Children.Add(p.Wave);
            p.Error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
            p.Error.SetResourceReference(TextBlock.ForegroundProperty, "Rl.OnAir");
            AutomationProperties.SetLiveSetting(p.Error, AutomationLiveSetting.Assertive);
            main.Children.Add(p.Error);

            var btns = new WrapPanel();
            var c = "PLAYER 1-" + n;
            btns.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Play24, "Start", global::Radiofrog.Core.L.F("Player {0} starten",name), $"Start (F{n})", () => Cmd(c + " START"), "F" + n));
            btns.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Stop24, global::Radiofrog.Core.L.T("Stopp"), global::Radiofrog.Core.L.F("Player {0} stoppen",name), global::Radiofrog.Core.L.F("Stopp (F{0})",n), () => Cmd(c + " STOP")));
            btns.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.ArrowTrendingDown24, global::Radiofrog.Core.L.T("Ausblenden"), $"Player {name} ausblenden", $"Ausblenden (F{n + 6})", () => Cmd(c + " FADEOUT"), "F" + (n + 6)));
            btns.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.Pause24, null, global::Radiofrog.Core.L.F("Player {0} Pause oder weiter",name), "Pause", () => Cmd(c + " PAUSE/RESUME")));
            p.Pfl = UiKit.Toggle("PFL", global::Radiofrog.Core.L.F("Player {0} vorhören",name), global::Radiofrog.Core.L.F("Vorhören (F{0})",n + 2), () => Cmd(c + " PFL ON/OFF"), "F" + (n + 2));
            btns.Children.Add(p.Pfl);
            btns.Children.Add(UiKit.IconBtn(Wpf.Ui.Controls.SymbolRegular.ArrowEject20, null, $"Player {name} auswerfen", global::Radiofrog.Core.L.T("Auswerfen"), () => Cmd(c + " EJECT")));
            main.Children.Add(btns);
            Grid.SetColumn(main, 0); grid.Children.Add(main);

            // Fader + Pegel direkt im Player (gekoppelt mit dem Mischpult)
            var side = BuildStripBody(global::Radiofrog.Core.L.F("Lautstärke Player {0}",name), c + " VOLUME", 1, out p.Fader, out p.Meter, out p.Db, 150);
            side.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(side, 1); grid.Children.Add(side);
            p.Root.Child = grid;

            // Titel aus Bibliothek/Explorer auf den Player ziehen › als Nächstes in die Playlist
            p.Root.AllowDrop = true;
            p.Root.DragOver += (_, e) => { e.Effects = DropKind(e) != null && DropKind(e) != "pl" ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            p.Root.Drop += (_, e) => { DropOnPlaylist(e, NextInsertIndex()); e.Handled = true; };
            return p;
        }

        TrackDto PlayerTrack(string name) => Full?.Players.FirstOrDefault(x => x.Name == name)?.T;

        void RenderPlayers(TickDto t)
        {
            foreach (var pd in t.Players)
            {
                if (!_players.TryGetValue(pd.Name, out var p)) continue;
                var tr = PlayerTrack(pd.Name);
                bool playing = pd.State == "playing" || pd.State == "stopping";
                double remain = tr != null ? Math.Max(0, tr.CueOut - pd.Pos) : 0;
                bool ending = playing && remain < 10;
                p.Root.SetResourceReference(Border.BorderBrushProperty, ending ? "Rl.OnAir" : playing ? "Rl.Go" : pd.Next ? "Rl.Accent" : "Rl.Line");
                p.Root.BorderThickness = new Thickness(playing || pd.Next ? 2 : 1);
                p.Badge.SetResourceReference(Border.BackgroundProperty, playing ? (ending ? "Rl.OnAirSoft" : "Rl.GoSoft") : "Rl.Layer2");
                var st = pd.Pfl && pd.State == "loaded" ? global::Radiofrog.Core.L.T("Vorhören") : Fmt.State(pd.State);
                UiKit.Text(p.State, st.ToUpperInvariant());
                UiKit.Vis(p.NextPill, pd.Next);
                UiKit.Vis(p.TypePill, tr != null && tr.Type != "music");
                if (tr != null) { UiKit.Text(p.TypePill, Fmt.Type(tr.Type)); p.TypePill.Foreground = Palette.ForType(tr.Type); }
                UiKit.Text(p.Title, tr?.Title ?? "–");
                UiKit.Text(p.Artist, tr?.Artist ?? "");
                p.Remain.SetText(tr != null ? "−" + Fmt.Long(remain) : "0:00.0");
                if (ending) p.Remain.SetResourceReference(TextBlock.ForegroundProperty, "Rl.OnAir"); else p.Remain.ClearValue(TextBlock.ForegroundProperty);
                p.Elapsed.SetText(tr != null ? $"{Fmt.Time(Math.Max(0, pd.Pos - tr.CueIn))} / {Fmt.Time(tr.Len)}" : "");
                string intro = "";
                if (tr != null && tr.Intro > 0 && pd.Pos < tr.Intro) intro = "Intro " + Fmt.Long(tr.Intro - pd.Pos);
                else if (tr != null && t.Automation && playing && tr.StartNext < tr.CueOut && pd.Pos < tr.StartNext) intro = global::Radiofrog.Core.L.T("Nächster in ") + Fmt.Time(tr.StartNext - pd.Pos);
                p.Intro.SetText(intro);
                UiKit.Check(p.Pfl, pd.Pfl);
                var sr = $"{Fmt.State(pd.State)}{(tr != null ? ": " + Fmt.Who(tr) + ", " + Fmt.Say(tr.Len) : "")}{(pd.Next ? global::Radiofrog.Core.L.T(", als Nächstes dran") : "")}{(pd.Pfl ? global::Radiofrog.Core.L.T(", im Vorhören") : "")}.";
                if (p.Sr.Text != sr) { p.Sr.Text = sr; UiKit.Name(p.Root, "Player " + pd.Name + ", " + sr); }
                UiKit.Vis(p.Error, !string.IsNullOrEmpty(pd.Error));
                if (!string.IsNullOrEmpty(pd.Error)) UiKit.Text(p.Error, pd.Error);
                p.Wave.Update(tr, tr != null ? pd.Pos : (double?)null);
                p.Fader.Sync(pd.Fader);
                UiKit.Text(p.Db, Fmt.FaderDb(p.Fader.Value));
                p.Meter.Set(pd.Name == "A" ? t.Meters.A : pd.Name == "C" ? t.Meters.C : t.Meters.B);
            }
        }

        /// <summary>Fader + Pegel + dB-Wert (für Player und Mischpult).</summary>
        Grid BuildStripBody(string name, string cmdPrefix, double def, out DbSlider fader, out Meter meter, out QuietText db, double height)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var body = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var f = new DbSlider { Default = def, Height = height, Value = def, ToolTip = name + " – Doppelklick: " + Fmt.FaderDb(def) };
            f.Named(name, global::Radiofrog.Core.L.T("Pfeil hoch und runter ändern die Lautstärke, mit Umschalt in größeren Schritten. Pos1 setzt auf ") + Fmt.FaderDb(def) + global::Radiofrog.Core.L.T(", Ende auf stumm."));
            var m = new Meter { Width = 12, Height = height, Margin = new Thickness(4, 0, 0, 0) };
            body.Children.Add(f); body.Children.Add(m);
            g.Children.Add(body);
            var v = new QuietText { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Text = Fmt.FaderDb(def) };
            v.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            Grid.SetRow(v, 1); g.Children.Add(v);
            DateTime last = DateTime.MinValue;
            var dbText = v;
            f.UserChanged += (val, final) =>
            {
                dbText.SetText(Fmt.FaderDb(val));
                var now = DateTime.UtcNow;
                if (final || (now - last).TotalMilliseconds > 33) { last = now; Cmd(cmdPrefix + " " + val.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)); }
            };
            fader = f; meter = m; db = v;
            return g;
        }
    }
}
