using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    public sealed partial class NativeView
    {
        // ══════════════ Farben je Zustand ohne Dauer-Neuzuweisung ══════════════
        readonly Dictionary<(DependencyObject, DependencyProperty), string> _res = new Dictionary<(DependencyObject, DependencyProperty), string>();
        /// <summary>Ressource nur bei Änderung neu setzen (20× pro Sekunde wäre sonst teuer). null = zurücksetzen.</summary>
        void Res(FrameworkElement o, DependencyProperty dp, string key)
        {
            var k = (o, dp);
            if (_res.TryGetValue(k, out var cur) && cur == key) return;
            _res[k] = key;
            if (key == null) o.ClearValue(dp); else o.SetResourceReference(dp, key);
        }

        // ══════════════ Tastatur ══════════════
        void InitKeys()
        {
            // Im Fenster, nicht im Bereich: auch wenn der Fokus noch in der Titelleiste steht
            _w.PreviewKeyDown += OnWindowKey;
            _windowsKeys=new WindowsHotkeys(_w,Cmd,()=>Set?.Settings?.Keys??Full?.Settings.Keys,text=>Say(text,true));
            // Nach Alt+Taste (Vorlesen/Springen) darf das Loslassen von Alt nicht die Menüleiste aktivieren –
            // sonst landet der Fokus im Menü und die nächsten Tasten gehen dorthin
            _w.PreviewKeyUp += (_, e) =>
            {
                var k = e.Key == Key.System ? e.SystemKey : e.Key;
                if ((k == Key.LeftAlt || k == Key.RightAlt) && _altUsed) { e.Handled = true; _altUsed = false; }
            };
            _w.PreviewKeyDown += (_, e) => { var k = e.Key == Key.System ? e.SystemKey : e.Key; if (k == Key.LeftAlt || k == Key.RightAlt) _altUsed = false; };
        }

        bool _altUsed;
        WindowsHotkeys _windowsKeys;

        static string KeyName(Key k)
        {
            if (k >= Key.F1 && k <= Key.F24) return k.ToString();
            if (k >= Key.A && k <= Key.Z) return k.ToString();
            if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return ((int)(k - Key.NumPad0)).ToString();
            switch (k)
            {
                case Key.Space: return "Space";
                case Key.Escape: return "Escape";
                case Key.Enter: return "Enter";
                case Key.Tab: return "Tab";
                case Key.Delete: return "Delete";
                case Key.Insert: return "Insert";
                case Key.Home: return "Home";
                case Key.End: return "End";
                case Key.PageUp: return "PageUp";
                case Key.PageDown: return "PageDown";
                case Key.Up: return "ArrowUp";
                case Key.Down: return "ArrowDown";
                case Key.Left: return "ArrowLeft";
                case Key.Right: return "ArrowRight";
                case Key.OemComma: return ",";
                case Key.OemPeriod: return ".";
                case Key.OemPlus: case Key.Add: return "+";
                case Key.OemMinus: case Key.Subtract: return "-";
                case Key.Pause: return "Pause";
                default: return k.ToString();
            }
        }

        /// <summary>Liegt der Fokus in einem Popup (Menü, Klappliste)? Dann gehören die Tasten dem Popup.</summary>
        bool FocusInPopup()
        {
            var f = Keyboard.FocusedElement as DependencyObject;
            if (f == null) return false;
            if (f is MenuItem || f is ComboBoxItem) return true;
            var root = f is Visual v ? PresentationSource.FromVisual(v)?.RootVisual : null;
            return root != null && root != _w;
        }

        void OnWindowKey(object sender, KeyEventArgs e)
        {
            if (Full == null || e.Handled || FocusInPopup()) return;
            if (_editing && EditKey(e)) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0, alt = (mods & ModifierKeys.Alt) != 0, shift = (mods & ModifierKeys.Shift) != 0;
            var focused = Keyboard.FocusedElement as DependencyObject;

            bool win=(mods&ModifierKeys.Windows)!=0;
            bool textFocus=focused is TextBoxBase || focused is PasswordBox || (focused is ComboBox textCombo&&textCombo.IsEditable);
            bool function=key>=Key.F1&&key<=Key.F24;
            bool editing=ctrl&&!alt&&(key==Key.A||key==Key.C||key==Key.V||key==Key.X||key==Key.Z||key==Key.Y||key==Key.Back||key==Key.Delete||key==Key.Left||key==Key.Right||key==Key.Home||key==Key.End);
            bool localF2=key==Key.F2&&!ctrl&&!alt&&!shift&&!win&&(IsInside(focused,_plList)||focused is CartTile);
            bool activateControl=(key==Key.Space||key==Key.Enter)&&(focused is ButtonBase||focused is Slider||focused is ComboBox||focused is TabItem||focused is ListBox||focused is ListBoxItem);
            // Einfache Ansicht: in der Playlist bleibt Tab (und Umschalt+Tab) wirkungslos, damit man sich nicht verirrt
            if (_simple && key == Key.Tab && !ctrl && !alt && !textFocus && IsInside(focused, _plPane)) { e.Handled = true; return; }
            var binding=(ctrl?"Ctrl+":"")+(alt?"Alt+":"")+(shift?"Shift+":"")+(win?"Win+":"")+KeyName(key);
            if(win)return; // Registered Windows combinations arrive exactly once via WM_HOTKEY.
            if(!localF2&&!activateControl&&(!textFocus||function||((ctrl||alt)&&!editing))&&Hotkeys.TryGet(Full.Settings.Keys,binding,out var custom)){
                e.Handled=true;if(alt)_altUsed=true;if(!e.IsRepeat)Cmd(custom);return;
            }
            if(!textFocus&&!ctrl&&!alt&&shift&&key==Key.L){e.Handled=true;if(!e.IsRepeat)ClearPlaylist();return;}
            // Vorlesen und Springen (Alt+Taste, nicht AltGr = Strg+Alt) – auch im Suchfeld
            if (alt && !ctrl && !shift)
            {
                var name = KeyName(key);
                var status = StatusText(name);
                if (status != null) { e.Handled = true; _altUsed = true; Say(status, true); return; }
                switch (name)
                {
                    case "P": e.Handled = true; _altUsed = true; FocusArea("playlist"); return;
                    case "C": e.Handled = true; _altUsed = true; FocusArea("carts"); return;
                    case "B": e.Handled = true; _altUsed = true; FocusArea("library"); return;
                    case "X": e.Handled = true; _altUsed = true; FocusArea("mixer"); return;
                }
            }
            // Bereichswechsel: Strg+F6 immer, F6 nur, wenn nicht als Sendungstaste belegt
            if (key == Key.F6 && (ctrl || !Full.Settings.Keys.ContainsKey(shift ? "Shift+F6" : "F6"))) { e.Handled = true; CycleArea(shift); return; }
            // Auto-Weiter: Umschalt+F5, solange die Taste nicht anders belegt ist
            if (key == Key.F5 && shift && !ctrl && !alt && !Full.Settings.Keys.ContainsKey("Shift+F5")) { e.Handled = true; if (!e.IsRepeat) Cmd("AUTONEXT ON/OFF"); return; }
            if (key == Key.F1 && ctrl) { e.Handled = true; KeyHelp.Show(this); return; }
            if(ctrl && shift && !alt && key==Key.N) {e.Handled=true;if(Full!=null&&!Full.Settings.ShowNotes)Send(new{type="ui.prefs",showNotes=true});Dispatcher.BeginInvoke((Action)(()=>{if(_tabNotes!=null){_tabNotes.Visibility=Visibility.Visible;_tabs.SelectedItem=_tabNotes;_notes.Focus();}}));return;}
            if(ctrl && shift && !alt && key==Key.L) {e.Handled=true;if(!e.IsRepeat)EditLayout();return;}
            if(ctrl && shift && !alt && (key==Key.D3||key==Key.NumPad3)) {e.Handled=true;if(!e.IsRepeat)Send(new{type="ui.prefs",thirdPlayer=!_threePlayers});return;}
            if(ctrl && shift && !alt && key==Key.E) {e.Handled=true;if(!e.IsRepeat)SetView(!_simple);return;}
            if(ctrl && shift && !alt && key==Key.M) {e.Handled=true;if(!e.IsRepeat)MusicDbDialog.Show(this);return;}
            if(ctrl && shift && !alt && key==Key.H) {e.Handled=true;if(!e.IsRepeat)Cmd("LISTENERS");return;}
            if(ctrl && shift && !alt && key==Key.F9) {e.Handled=true;if(!e.IsRepeat)Cmd("VOICETRACK RECORD");return;}
            if(ctrl && shift && !alt && key==Key.P) {e.Handled=true;if(_playlistActions!=null){_playlistActions.Focus();_playlistActions.ContextMenu.IsOpen=true;}return;}
            if(ctrl && shift && !alt && key==Key.F12) { e.Handled=true; if (!e.IsRepeat) { if (_w.Plugins != null) PluginsDialog.Open(this,_w.Plugins); else Say(global::Radiofrog.Core.L.T("Plugin-Konfiguration konnte nicht geladen werden. Details stehen im Fehlerprotokoll.")); } return; }
            if(ctrl && shift && !alt && key==Key.R) {e.Handled=true;RotationDialog.Show(this);return;}
            if(ctrl && shift && !alt && key==Key.O && _plList.SelectedItem is PlaylistRow bites && bites.Item?.T != null) {e.Handled=true;SoundBitesDialog.Show(this,bites.Item);return;}
            if (ctrl && !alt)
            {
                switch (key)
                {
                    case Key.OemComma: e.Handled = true; SettingsWindow.Open(this, null); return;
                    case Key.L: e.Handled = true; FillDialog.Show(this); return;
                    case Key.O: e.Handled = true; Send(new { type = "playlist.open" }); return;
                    case Key.S: e.Handled = true; Send(new { type = "playlist.save" }); return;
                    case Key.OemPlus: case Key.Add: e.Handled = true; SetZoom(_zoom.ScaleX + 0.1, true); return;
                    case Key.OemMinus: case Key.Subtract: e.Handled = true; SetZoom(_zoom.ScaleX - 0.1, true); return;
                    case Key.D0: case Key.NumPad0: e.Handled = true; SetZoom(1, true); return;
                }
            }

            // F2 = Bearbeiten in Playlist und Cartwall (wie im Explorer), nicht die Sendungstaste
            if (key == Key.F2 && !ctrl && !alt && !shift && focused != null && (IsInside(focused, _plList) || focused is CartTile)) return;
            bool inText = focused is TextBoxBase || focused is PasswordBox || (focused is ComboBox cb && cb.IsEditable);
            bool isFn = key >= Key.F1 && key <= Key.F24;
            // In Eingabefeldern nur Funktionstasten als Sendungstasten (Buchstaben/Leertaste gehören dem Feld)
            // Strg-/Alt-Kombinationen (z. B. Strg+T = Talkover) gelten auch dort – außer den Bearbeitungstasten
            bool editCombo = ctrl && (key == Key.A || key == Key.C || key == Key.V || key == Key.X || key == Key.Z || key == Key.Y || key == Key.Back || key == Key.Delete || key == Key.Left || key == Key.Right || key == Key.Home || key == Key.End);
            if (inText && !isFn && (!(ctrl || alt) || editCombo)) return;
            // Leertaste/Eingabe auf Knöpfen, Haken, Reglern: Windows-Verhalten (Knopf auslösen), nicht „Weiter“
            if ((key == Key.Space || key == Key.Enter) && (focused is ButtonBase || focused is Slider || focused is ComboBox || focused is TabItem)) return;
            if (key == Key.Enter && (focused is ListBoxItem || focused is ListBox)) return;

            var combo = binding;
            if (Full.Settings.Keys.TryGetValue(combo, out var cmd) && !string.IsNullOrWhiteSpace(cmd))
            {
                e.Handled = true;
                if (!e.IsRepeat) Cmd(cmd);
            }
        }

        // ── Bereiche (F6) ──
        static readonly string[] Areas = { "playlist", "players", "carts", "library", "mixer", "top" };
        static readonly Dictionary<string, string> AreaNames = new Dictionary<string, string>
        {
            ["playlist"] = "Playlist", ["players"] = "Player", ["carts"] = "Cartwall", ["library"] = global::Radiofrog.Core.L.T("Bibliothek"), ["mixer"] = global::Radiofrog.Core.L.T("Mischpult"), ["top"] = global::Radiofrog.Core.L.T("Kopfleiste"),
        };

        FrameworkElement AreaRoot(string a)
        {
            switch (a)
            {
                case "playlist": return _plPane;
                case "players": return _playersPanel;
                case "carts": return _cartPane;
                case "library": return _tabs;
                case "mixer": return _mixerPane;
                default: return (FrameworkElement)Children[0];
            }
        }

        void FocusArea(string a)
        {
            switch (a)
            {
                case "playlist":
                    if (_rows.Count == 0) { _plList.Focus(); break; }
                    if (_plList.SelectedItem == null) _plList.SelectedItem = _rows.FirstOrDefault(r => r.State == "pending" || r.State == "loaded" || r.State == "playing") ?? _rows[0];
                    FocusPlaylistRow(_plList.SelectedItem as PlaylistRow);
                    break;
                case "carts":
                    var focusTile = _tiles.FirstOrDefault(t => t.IsKeyboardFocused) ?? _tiles[0];
                    focusTile.Focus();
                    break;
                case "library":
                    _tabs.SelectedItem = _tabLib;
                    Dispatcher.BeginInvoke((Action)(() => { _libQ.Focus(); _libQ.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
                    break;
                case "mixer":
                    if (_mixerPane.Visibility != Visibility.Visible) { Say(global::Radiofrog.Core.L.T("Mischpult ist ausgeblendet")); return; }
                    _stripList.FirstOrDefault()?.Fader.Focus();
                    break;
                case "players":
                    AreaRoot(a).MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                    break;
                default:
                    _auto.Focus();
                    break;
            }
        }

        void CycleArea(bool back)
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            int cur = Array.FindIndex(Areas, a => focused != null && AreaRoot(a) is FrameworkElement r && IsInside(focused, r));
            int n = Areas.Length;
            int i = cur < 0 ? 0 : (cur + (back ? n - 1 : 1)) % n;
            for (int k = 0; k < n; k++, i = (i + (back ? n - 1 : 1)) % n)
            {
                var r = AreaRoot(Areas[i]);
                if (r != null && r.IsVisible) { FocusArea(Areas[i]); Say(AreaNames[Areas[i]]); return; }
            }
        }

        // ══════════════ Status vorlesen (Alt+…) ══════════════
        string PlayerInfo(string name)
        {
            var pd = Tick?.Players.FirstOrDefault(p => p.Name == name);
            var t = PlayerTrack(name);
            if (pd == null) return "";
            var s = $"Player {name} {StateWord(pd.State)}";
            if (pd.Pfl) s += global::Radiofrog.Core.L.T(", im Vorhören");
            if (t == null) return s + ".";
            s += ": " + Fmt.Who(t);
            if (t.Type != "music") s += $" ({Fmt.Type(t.Type)})";
            bool playing = pd.State == "playing" || pd.State == "stopping" || pd.State == "paused";
            if (playing)
            {
                s += global::Radiofrog.Core.L.T(". Noch ") + Fmt.Say(t.CueOut - pd.Pos);
                if (t.Intro > 0 && t.Intro - pd.Pos >= 0.5) s += global::Radiofrog.Core.L.T(", Intro noch ") + Fmt.Say(t.Intro - pd.Pos);
            }
            else s += global::Radiofrog.Core.L.T(". Länge ") + Fmt.Say(t.Len);
            if (pd.Next) s += global::Radiofrog.Core.L.T(". Ist als Nächstes dran");
            return s + ".";
        }

        static string StateWord(string st)
        {
            switch (st)
            {
                case "empty": return global::Radiofrog.Core.L.T("leer");
                case "loaded": return global::Radiofrog.Core.L.T("bereit");
                case "playing": return global::Radiofrog.Core.L.T("läuft");
                case "paused": return global::Radiofrog.Core.L.T("pausiert");
                case "stopping": return global::Radiofrog.Core.L.T("blendet aus");
                case "ended": return global::Radiofrog.Core.L.T("zu Ende");
                case "error": return global::Radiofrog.Core.L.T("Fehler");
                default: return st;
            }
        }

        string StatusText(string k)
        {
            var t = Tick;
            switch (k)
            {
                case "G":
                {
                    var selected=_plList?.SelectedItem as PlaylistRow;
                    string detail=selected==null ? global::Radiofrog.Core.L.T("Kein Playlist-Titel gewählt.") : selected.Title+". "+(selected.Conflict ? global::Radiofrog.Core.L.T("Warnung: ")+selected.RotationWarning : global::Radiofrog.Core.L.T("Keine Konflikte im bekannten Verlauf."))+(selected.HasRotationNote ? " "+selected.RotationNote : "");
                    return "laut.fm: "+(t?.RotationConflicts??0)+global::Radiofrog.Core.L.T(" Titel mit Warnungen. ")+(t?.RotationStatus??global::Radiofrog.Core.L.T("Verlauf wird geladen."))+" "+detail;
                }
                case "1": return PlayerInfo("A");
                case "2": return PlayerInfo("B");
                case "L": return Tick == null ? "" : MixLevelText(Tick) + ". " + MixStatusText(Tick) + ".";
                case "3": return _threePlayers ? PlayerInfo("C") : null;
                case "R":
                {
                    var on = (t?.Players ?? new List<PlayerTick>()).Where(p => p.State == "playing" || p.State == "stopping").ToList();
                    if (on.Count == 0) return global::Radiofrog.Core.L.T("Kein Player läuft.");
                    return string.Join(". ", on.Select(pd => { var tr = PlayerTrack(pd.Name); return tr != null ? global::Radiofrog.Core.L.F("Player {0}: noch {1}",pd.Name,Fmt.Say(tr.CueOut - pd.Pos)) : ""; })) + ".";
                }
                case "N":
                {
                    var pd = t?.Players.FirstOrDefault(p => p.Next);
                    if (pd == null) return global::Radiofrog.Core.L.T("Kein nächster Titel geladen.");
                    var tr = PlayerTrack(pd.Name);
                    return global::Radiofrog.Core.L.F("Als Nächstes auf Player {0}: {1}, {2}.",pd.Name,Fmt.Who(tr),Fmt.Say(tr?.Air > 0 ? tr.Air : tr?.Len ?? 0));
                }
                case "E":
                {
                    var open = (Full?.Playlist ?? new List<PlItemDto>()).Where(i => i.State == "pending" || i.State == "loaded").ToList();
                    if (open.Count == 0) return global::Radiofrog.Core.L.T("Keine offenen Titel in der Playlist.");
                    var total = open.Sum(i => i.T?.Air ?? 0);
                    var last = open[open.Count - 1];
                    var end = "";
                    if (t != null && t.Schedule.TryGetValue(last.Id, out var start) && Fmt.ParseClock(start) is TimeSpan ts)
                    {
                        var d = DateTime.Today.Add(ts).AddSeconds(Math.Round(last.T?.Air ?? 0));
                        end = global::Radiofrog.Core.L.F(", Ende um {0} Uhr {1}",d.Hour,d.Minute);
                    }
                    return global::Radiofrog.Core.L.F("{0} offene Titel, zusammen {1}{2}.",open.Count,Fmt.Say(total),end);
                }
                case "M":
                {
                    var ins = t?.Inputs ?? new List<InputTick>();
                    var on = ins.Where(i => i.On).Select(i => i.Name).ToList();
                    var missing = ins.Where(i => i.On && !i.Connected).Select(i => i.Name).ToList();
                    var s = on.Count > 0 ? global::Radiofrog.Core.L.T("An: ") + string.Join(", ", on) + "." : global::Radiofrog.Core.L.T("Alle Mikrofone aus.");
                    if (missing.Count > 0) s += global::Radiofrog.Core.L.T(" Ohne Gerät: ") + string.Join(", ", missing) + ".";
                    if ((t?.Duck ?? 0) < -0.5) s += global::Radiofrog.Core.L.F(" Musik abgesenkt um {0} dB.",Math.Round(-t.Duck));
                    return s;
                }
                case "S":
                {
                    if (t == null) return "";
                    var st = t.Streams.Count > 0 ? string.Join(". ", t.Streams.Select(s => $"Stream {s.Name}: {(s.Status == "online" ? global::Radiofrog.Core.L.T("verbunden seit ") + s.Since : s.Running ? s.Status : global::Radiofrog.Core.L.T("aus"))}{(s.Error != null && s.Status != "online" ? global::Radiofrog.Core.L.T(", Fehler: ") + s.Error : "")}")) : global::Radiofrog.Core.L.T("Kein Stream eingerichtet");
                    var rec = t.Rec.On ? global::Radiofrog.Core.L.T("Aufnahme läuft seit ") + Fmt.Say(t.Rec.Secs) : global::Radiofrog.Core.L.T("Keine Aufnahme");
                    return $"{st}. {rec}. Automation {(t.Automation ? global::Radiofrog.Core.L.T("an") : global::Radiofrog.Core.L.T("aus"))}.";
                }
                case "W":
                {
                    var a = t?.Ad;
                    if (a == null || !a.Enabled) return global::Radiofrog.Core.L.T("Werbe-Erinnerung ist aus.");
                    string s;
                    switch (a.State)
                    {
                        case "off": s = global::Radiofrog.Core.L.T("Nicht live, Werbung zählt erst mit verbundenem Stream."); break;
                        case "allowed": s = global::Radiofrog.Core.L.F("Werbung möglich, noch {0} in dieser halben Stunde.",Fmt.Say(a.Remain)); break;
                        case "due": s = global::Radiofrog.Core.L.F("Werbung fällig, noch {0}.",Fmt.Say(a.Remain)); break;
                        case "urgent": s = global::Radiofrog.Core.L.F("Werbung jetzt senden, nur noch {0}.",Fmt.Say(a.Remain)); break;
                        case "armed": s = global::Radiofrog.Core.L.T("Werbung für den nächsten Titelwechsel vorgemerkt."); break;
                        case "done": s = global::Radiofrog.Core.L.F("Werbung in dieser halben Stunde erledigt, um {0}.",a.Last); break;
                        case "blocked": s = global::Radiofrog.Core.L.F("Nächste Werbung erst in {0} erlaubt.",Fmt.Say(a.AllowedIn)); break;
                        default: s = ""; break;
                    }
                    return s + (a.Missed > 0 ? $" Heute verpasst: {a.Missed}." : "");
                }
                case "U": { var d = DateTime.Now; return global::Radiofrog.Core.L.F("{0} Uhr {1}, {2} Sekunden.",d.Hour,d.Minute,d.Second); }
                case "V":
                {
                    if (t == null) return "";
                    int Db(double[] lr) => lr == null ? -90 : (int)Math.Round(Math.Max(lr[0], lr[1]));
                    string Lvl(int v) => v < -59 ? "still" : v + " dB";
                    var m = t.Meters;
                    return $"Summe {Lvl(Db(m.Master))}. Player A {Lvl(Db(m.A))}, Player B {Lvl(Db(m.B))}, {(_threePlayers ? "Player C " + Lvl(Db(m.C)) + ", " : "")}Carts {Lvl(Db(m.Carts))}. "
                        + string.Join(", ", t.Inputs.Select((inp, k) => $"{inp.Name} {(inp.On ? global::Radiofrog.Core.L.T("an") : global::Radiofrog.Core.L.T("aus"))} {Lvl(Db(m.Inputs.ElementAtOrDefault(k)))}")) + ".";
                }
            }
            return null;
        }

        /// <summary>Befehl in Worten (für Tastenhilfe und Screenreader).</summary>
        public static string Describe(string cmd)
        {
            var c = (cmd ?? "").Trim().ToUpperInvariant();
            var m = System.Text.RegularExpressions.Regex.Match(c, @"^PLAYER \d+-(\d+) (.+)$");
            if (m.Success)
            {
                var p = m.Groups[1].Value == "1" ? "Player A" : m.Groups[1].Value == "2" ? "Player B" : m.Groups[1].Value == "3" ? "Player C" : "Player " + m.Groups[1].Value;
                switch (m.Groups[2].Value)
                {
                    case "START/STOP": return p + global::Radiofrog.Core.L.T(" starten/stoppen");
                    case "START": return p + global::Radiofrog.Core.L.T(" starten");
                    case "STOP": return p + global::Radiofrog.Core.L.T(" stoppen");
                    case "FADEOUT": return p + " ausblenden";
                    case "PAUSE/RESUME": return p + global::Radiofrog.Core.L.T(" Pause/weiter");
                    case "PFL ON/OFF": return p + global::Radiofrog.Core.L.T(" vorhören an/aus");
                    case "EJECT": return p + " auswerfen";
                }
            }
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^MIC (\d+) ON/OFF$")).Success) return global::Radiofrog.Core.L.T("Mikrofon ") + m.Groups[1].Value + global::Radiofrog.Core.L.T(" an/aus");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^CARTWALL (\d+) START/STOP$")).Success) return "Cart " + m.Groups[1].Value + global::Radiofrog.Core.L.T(" starten/stoppen");
            if ((m = System.Text.RegularExpressions.Regex.Match(c, @"^CARTWALL PAGE (\d+)$")).Success) return global::Radiofrog.Core.L.F("Cart-Seite {0} wählen", m.Groups[1].Value);
            switch (c)
            {
                case "PLAYLIST 1 NEXT": return global::Radiofrog.Core.L.T("Weiter (nächster Titel)");
                case "AUTOMATION 1 ON/OFF": return global::Radiofrog.Core.L.T("Automation an/aus");
                case "AUTONEXT ON/OFF": return global::Radiofrog.Core.L.T("Auto-Weiter an/aus");
                case "TALKOVER ON/OFF": return global::Radiofrog.Core.L.T("Talkover an/aus");
                case "MONITOR ON/OFF": return global::Radiofrog.Core.L.T("Mithören an/aus (Stream läuft weiter)");
                case "MONITORMUSIC ON/OFF": return global::Radiofrog.Core.L.T("Musik im Kopfhörer leiser an/aus (Stream läuft weiter)");
                case "MONITORMUSIC UP": return global::Radiofrog.Core.L.T("Musik im Kopfhörer lauter (3 dB)");
                case "MONITORMUSIC DOWN": return global::Radiofrog.Core.L.T("Musik im Kopfhörer leiser (3 dB)");
                case "GUESTMUSIC ON/OFF": return global::Radiofrog.Core.L.T("Musik für den Gast an/aus (zweiter Abhörausgang, z. B. Discord)");
                case "CARTWALL FADEOUT ALL": return global::Radiofrog.Core.L.T("Alle Carts ausblenden");
                case "CARTWALL STOP ALL": return global::Radiofrog.Core.L.T("Alle Carts stoppen");
                case "MIC ALL OFF": return global::Radiofrog.Core.L.T("Alle Mikrofone aus");
                case "AUX ON/OFF": return global::Radiofrog.Core.L.T("Gäste-Leitung an/aus");
                case "RECORD ON/OFF": return global::Radiofrog.Core.L.T("Aufnahme an/aus");
                case "STREAM ON/OFF": return global::Radiofrog.Core.L.T("Stream an/aus");
                case "ADBREAK": return global::Radiofrog.Core.L.T("Werbung auslösen");
                case "NEWS 1 NEXT": return global::Radiofrog.Core.L.T("Nachrichten als Nächstes");
                case "CARTWALL PAGE NEXT": return global::Radiofrog.Core.L.T("Nächste Cart-Seite");
                case "CARTWALL PAGE PREV": return global::Radiofrog.Core.L.T("Vorige Cart-Seite");
            }
            return cmd;
        }

        public static readonly string[][] StatusHelp =
        {
            new[] { "Alt+1 / Alt+2", global::Radiofrog.Core.L.T("Zustand von Player A / B vorlesen") },
            new[] { "Alt+R", global::Radiofrog.Core.L.T("Restzeit der laufenden Titel") },
            new[] { "Alt+N", global::Radiofrog.Core.L.T("Welcher Titel als Nächstes kommt") },
            new[] { "Alt+E", global::Radiofrog.Core.L.T("Offene Titel und Ende der Playlist") },
            new[] { "Alt+M", global::Radiofrog.Core.L.T("Welche Mikrofone an sind") },
            new[] { "Alt+S", global::Radiofrog.Core.L.T("Stream, Aufnahme und Automation") },
            new[] { "Alt+V", "Pegel (Summe, Player, Mikros)" },
            new[] { "Alt+W", global::Radiofrog.Core.L.T("Werbung: fällig, vorgemerkt oder erledigt") },
            new[] { "Alt+G", global::Radiofrog.Core.L.T("laut.fm-Prüfstatus und Warnung des gewählten Playlist-Titels") },
            new[] { Radiofrog.Core.L.T("Umschalt+L"),Radiofrog.Core.L.T("Playlist leeren, mit Bestätigung") },
            new[] { global::Radiofrog.Core.L.T("Strg+Umschalt+P"), global::Radiofrog.Core.L.T("Playlist-Aktionen öffnen") },
            new[] { global::Radiofrog.Core.L.T("Ansicht, Playlist-Spalten …"), global::Radiofrog.Core.L.T("Spalten der Playlist und die vorgelesene Reihenfolge festlegen, zum Beispiel Status zuerst") },
            new[] { global::Radiofrog.Core.L.T("Strg+Umschalt+R"), global::Radiofrog.Core.L.T("laut.fm-Prüfdetails öffnen") },
            new[] { "Alt+U", global::Radiofrog.Core.L.T("Uhrzeit") },
            new[] { "Alt+P / Alt+C / Alt+B / Alt+X", global::Radiofrog.Core.L.T("Zur Playlist / Cartwall / Bibliothek-Suche / zum Mischpult springen") },
            new[] { global::Radiofrog.Core.L.T("Strg+Umschalt+E"), global::Radiofrog.Core.L.T("Zwischen einfacher und erweiterter Ansicht wechseln (in der einfachen bleibt Tab in der Playlist)") },
            new[] { global::Radiofrog.Core.L.T("Strg+F6 / Strg+Umschalt+F6"), global::Radiofrog.Core.L.T("Nächster / vorheriger Bereich (F6 allein, wenn nicht als Talkover belegt)") },
            new[] { global::Radiofrog.Core.L.T("Alt oder F10"), global::Radiofrog.Core.L.T("Menüleiste (Datei, Live, Ansicht, Hilfe)") },
            new[] { global::Radiofrog.Core.L.T("Strg+Plus / Strg+Minus / Strg+0"), global::Radiofrog.Core.L.T("Größer / kleiner / normale Größe") },
            new[] { global::Radiofrog.Core.L.T("Strg+L"), global::Radiofrog.Core.L.T("Sendung füllen (Playlist mit Musik passend zur Sendelänge)") },
            new[] { global::Radiofrog.Core.L.T("Strg+F1"), global::Radiofrog.Core.L.T("Diese Hilfe, sofern nicht selbst belegt; sonst Hilfe-Menü") },
            new[] { global::Radiofrog.Core.L.T("Alt+F1 / Strg+F1 / Win+F1"), global::Radiofrog.Core.L.T("In Systemsteuerung > Tastatur für Carts belegbar. Reservierte Windows-Tasten melden einen Konflikt.") },
            new[] { global::Radiofrog.Core.L.T("Eigene Aufnahmetaste, zum Beispiel R"), global::Radiofrog.Core.L.T("RECORD ON/OFF oder RECORD START/STOP zuweisen; keine Auslösung in Textfeldern") },
        };

        // ══════════════ Ansagen bei Zustandsänderungen ══════════════
        readonly Dictionary<string, HashSet<int>> _warned = new Dictionary<string, HashSet<int>>();

        void Watch(TickDto prev, TickDto t)
        {
            var cfg = Full?.Settings.Announce ?? new AnnounceCfg();
            if (prev == null || !cfg.On) return;
            var say = new List<string>();
            bool urgent = false;
            foreach (var pd in t.Players)
            {
                var was = prev.Players.FirstOrDefault(p => p.Name == pd.Name);
                var tr = PlayerTrack(pd.Name);
                if (was == null) continue;
                if (was.State != pd.State)
                {
                    if (pd.State == "playing" && was.State == "paused") say.Add(global::Radiofrog.Core.L.F("Player {0} weiter",pd.Name));
                    else if (pd.State == "ended" && (was.State == "playing" || was.State == "stopping")) say.Add(global::Radiofrog.Core.L.F("Player {0}: Titel zu Ende",pd.Name));
                    else if (pd.State == "paused") say.Add(global::Radiofrog.Core.L.F("Player {0} Pause",pd.Name));
                    else if (pd.State == "error") { say.Add(global::Radiofrog.Core.L.F("Player {0} Fehler: {1}",pd.Name,pd.Error)); urgent = true; }
                }
                if (pd.Pfl != was.Pfl) say.Add(global::Radiofrog.Core.L.F("Vorhören {0} {1}",pd.Name,(pd.Pfl ? global::Radiofrog.Core.L.T("an") : global::Radiofrog.Core.L.T("aus"))));
                if (pd.State == "playing" && tr != null && tr.Intro > 0 && was.State == "playing")
                {
                    double l0 = tr.Intro - was.Pos, l1 = tr.Intro - pd.Pos;
                    if (l0 > 5 && l1 <= 5 && l1 > 4) say.Add(global::Radiofrog.Core.L.T("Intro noch 5 Sekunden"));
                }
                if (pd.State == "playing" && tr != null)
                {
                    var remain = tr.CueOut - pd.Pos;
                    var key = pd.Name + ":" + pd.Item;
                    if (!_warned.TryGetValue(key, out var done)) _warned[key] = done = new HashSet<int>();
                    foreach (var th in new[] { cfg.Remain1, cfg.Remain2 })
                        if (th > 0 && remain <= th && remain > th - 2 && done.Add(th)) say.Add(global::Radiofrog.Core.L.F("Noch {0} auf Player {1}",Fmt.Say(th),pd.Name));
                }
            }
            for (int k = 0; k < t.Inputs.Count && k < prev.Inputs.Count; k++)
                if (prev.Inputs[k].On != t.Inputs[k].On) say.Add($"{t.Inputs[k].Name} {(t.Inputs[k].On ? global::Radiofrog.Core.L.T("an") : global::Radiofrog.Core.L.T("aus"))}");
            if (prev.Automation != t.Automation) say.Add(t.Automation ? global::Radiofrog.Core.L.T("Automation an") : global::Radiofrog.Core.L.T("Assist-Betrieb, Automation aus"));
            if (prev.Talkover != t.Talkover) say.Add("Talkover " + (t.Talkover ? global::Radiofrog.Core.L.T("an") : global::Radiofrog.Core.L.T("aus")));
            // Cart page commands announce number and name from the engine, once.
            if (prev.Carts.Mode != t.Carts.Mode) say.Add(t.Carts.Mode == "pfl" ? global::Radiofrog.Core.L.T("Carts nur im Vorhören") : global::Radiofrog.Core.L.T("Carts auf Sendung"));
            foreach (var s in t.Streams)
            {
                var w = prev.Streams.FirstOrDefault(x => x.Id == s.Id);
                if (w == null) continue;
                if (w.Status != "online" && s.Status == "online") say.Add($"Stream {s.Name} verbunden");
                if (w.Status == "online" && s.Status != "online") { say.Add($"Achtung: Stream {s.Name} getrennt{(s.Error != null ? ": " + s.Error : "")}"); urgent = true; }
            }
            if (t.Ad.State != prev.Ad.State)
            {
                var a = t.Ad;
                if (a.State == "due") say.Add(global::Radiofrog.Core.L.F("Werbung fällig, noch {0} in dieser halben Stunde",Fmt.Say(a.Remain)));
                if (a.State == "urgent") { say.Add(global::Radiofrog.Core.L.F("Achtung: Werbung jetzt senden, noch {0}",Fmt.Say(a.Remain))); urgent = true; }
                if (a.State == "armed") say.Add(global::Radiofrog.Core.L.T("Werbung für den nächsten Titelwechsel vorgemerkt"));
                if (a.State == "done" && prev.Ad.State != "off") say.Add(global::Radiofrog.Core.L.T("Werbung erledigt"));
            }
            if (prev.Rec.On != t.Rec.On) say.Add(t.Rec.On ? global::Radiofrog.Core.L.T("Aufnahme läuft") : global::Radiofrog.Core.L.T("Aufnahme beendet"));
            if (prev.Midi.Connected != t.Midi.Connected) say.Add(t.Midi.Connected ? global::Radiofrog.Core.L.T("MIDI-Controller verbunden") : global::Radiofrog.Core.L.T("MIDI-Controller getrennt"));
            if (say.Count > 0) Say(string.Join(". ", say) + ".", urgent);
        }
    }
}
