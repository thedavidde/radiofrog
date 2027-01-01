using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Radiofrog.Ui
{
    public sealed partial class NativeView
    {
        sealed class Strip
        {
            public string Key, Name;
            public int Input = -1;
            public DbSlider Fader;
            public Meter Meter;
            public QuietText Db;
            public ToggleButton OnBtn;
            public TextBlock Dev, Lim;
            public Border Root;
        }
        Pane _mixerPane;
        StackPanel _strips;
        TextBlock _duck, _mixLevel, _mixStatus;
        Button _mixHide;

        /// <summary>Welche Anzeigen rechts im Mischpult sichtbar sind (jede einzeln ausblendbar).</summary>
        void ApplyMixerParts()
        {
            var s = Full?.Settings; if (s == null || _mixLevel == null) return;
            UiKit.Vis(_mixLevel, s.ShowMixLevel); UiKit.Vis(_mixStatus, s.ShowMixStatus);
            UiKit.Vis(_duck, s.ShowMixDuck); UiKit.Vis(_mixHide, s.ShowMixHide);
        }

        string MixLevelText(TickDto t)
        {
            var l = t.Agc.Lufs < -60 ? global::Radiofrog.Core.L.T("still") : Fmt.Num(t.Agc.Lufs, "0.0") + " LUFS";
            var g = t.Agc.On ? global::Radiofrog.Core.L.F("Angleich {0} dB", (t.Agc.Gain > 0 ? "+" : "") + Fmt.Num(t.Agc.Gain, "0.0")) : global::Radiofrog.Core.L.T("Angleich aus");
            return global::Radiofrog.Core.L.T("Sendepegel: ") + l + " · " + g;
        }

        string MixStatusText(TickDto t)
        {
            int n = t.Streams.Count, on = t.Streams.Count(x => x.Running);
            var st = n == 0 ? global::Radiofrog.Core.L.T("Kein Stream eingerichtet") : global::Radiofrog.Core.L.F("Stream: {0} von {1} senden", on, n);
            var rec = t.Rec.On ? global::Radiofrog.Core.L.F("Aufnahme läuft {0}", TimeSpan.FromSeconds(t.Rec.Secs).ToString(@"h\:mm\:ss")) : global::Radiofrog.Core.L.T("Aufnahme aus");
            return st + " · " + rec;
        }
        readonly List<Strip> _stripList = new List<Strip>();

        FrameworkElement BuildMixer()
        {
            _mixerPane = new Pane(global::Radiofrog.Core.L.T("Mischpult")) { Margin = new Thickness(10, 0, 10, 10) };
            var dock = new DockPanel();
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 4), MaxWidth = 230 };
            _duck = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            _duck.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            _mixLevel = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            _mixStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            _mixLevel.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg");
            _mixStatus.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
            AutomationProperties.SetName(_mixLevel, global::Radiofrog.Core.L.T("Sendepegel"));
            AutomationProperties.SetName(_mixStatus, global::Radiofrog.Core.L.T("Status"));
            AutomationProperties.SetHelpText(_mixLevel, global::Radiofrog.Core.L.T("Alt+L liest den aktuellen Sendepegel und den Status vor."));
            info.Children.Add(_mixLevel);
            info.Children.Add(_mixStatus);
            info.Children.Add(_duck);
            _mixHide = (Button)info.Children[info.Children.Add(UiKit.Btn(global::Radiofrog.Core.L.T("Mischpult ausblenden"), null, global::Radiofrog.Core.L.T("Mischpult ausblenden (Ansicht › Mischpult anzeigen blendet es wieder ein)"), () => Send(new { type = "app.toggleMixer" })))];
            DockPanel.SetDock(info, Dock.Right);
            dock.Children.Add(info);
            _strips = new StackPanel { Orientation = Orientation.Horizontal };
            dock.Children.Add(new ScrollViewer { Content = _strips, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
            _mixerPane.Child = dock;
            return _mixerPane;
        }

        void BuildStrips()
        {
            if (_strips == null) return;
            var focusedKey = _stripList.FirstOrDefault(s => s.Root.IsKeyboardFocusWithin)?.Key;
            _strips.Children.Clear(); _stripList.Clear();
            void Add(Strip s, bool sepBefore = false)
            {
                if (sepBefore) { var sep = new Border { Width = 1, Margin = new Thickness(6, 4, 6, 4) }; sep.SetResourceReference(Border.BackgroundProperty, "Rl.Line"); _strips.Children.Add(sep); }
                _strips.Children.Add(s.Root); _stripList.Add(s);
            }
            Add(MakeStrip("A", "Player A", "PLAYER 1-1 VOLUME", 1));
            Add(MakeStrip("B", "Player B", "PLAYER 1-2 VOLUME", 1));
            if (_threePlayers) Add(MakeStrip("C", "Player C", "PLAYER 1-3 VOLUME", 1));
            Add(MakeStrip("carts", "Carts", "CARTWALL VOLUME", 1));
            var ins = Tick?.Inputs ?? new List<InputTick>();
            var cfg = Set?.Settings?.Inputs;
            for (int i = 0; i < ins.Count; i++)
            {
                var s = MakeStrip("in" + (i + 1), ins[i].Name, i < 4 ? $"MIC {i + 1} VOLUME" : "AUX VOLUME", 0.85, i, i < 4 ? $"MIC {i + 1} ON/OFF" : "AUX ON/OFF");
                if (cfg != null && i < cfg.Count && !cfg[i].Enabled) s.Root.Opacity = 0.55;
                Add(s, i == 0);
            }
            var pfl = MakeStrip("pfl", global::Radiofrog.Core.L.T("Vorhören"), "PFL VOLUME", 0.9);
            Add(pfl, true);
            Add(MakeStrip("master", global::Radiofrog.Core.L.T("Summe"), "MASTER VOLUME", 1));
            if (focusedKey != null) _stripList.FirstOrDefault(s => s.Key == focusedKey)?.Fader.Focus();
        }

        Strip MakeStrip(string key, string name, string cmd, double def, int input = -1, string toggle = null)
        {
            var s = new Strip { Key = key, Name = name, Input = input };
            var b = new Border { Width = 84, Padding = new Thickness(4, 4, 4, 4), Margin = new Thickness(0, 0, 6, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BorderBrushProperty, "Rl.Line");
            b.SetResourceReference(Border.BackgroundProperty, "Rl.Layer");
            AutomationProperties.SetName(b, name);
            var st = new StackPanel();
            var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 4), ToolTip = name };
            AutomationProperties.SetName(title, "");
            if (input >= 0)
            {
                // Mikrofon-Symbol für die eigenen Mikros, Headset für den Gast-Eingang (Discord, Teams, Zoom …)
                var icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = input < 4 ? Wpf.Ui.Controls.SymbolRegular.Mic24 : Wpf.Ui.Controls.SymbolRegular.Headset24, FontSize = 22, Margin = new Thickness(0, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
                AutomationProperties.SetName(icon, "");
                icon.SetResourceReference(Control.ForegroundProperty, input < 4 ? "TextFillColorPrimaryBrush" : "Rl.Pfl");
                st.Children.Add(icon);
            }
            st.Children.Add(title);
            var body = BuildStripBody(global::Radiofrog.Core.L.T("Lautstärke ") + name, cmd, def, out s.Fader, out s.Meter, out s.Db, 96);
            st.Children.Add(body);
            if (toggle != null)
            {
                var micNo = input < 4 ? input + 1 : 0;
                s.OnBtn = UiKit.Toggle(global::Radiofrog.Core.L.T("AUS"), name + (micNo > 0 ? global::Radiofrog.Core.L.T(" Mikrofon") : "") + " an", micNo > 0 ? global::Radiofrog.Core.L.F("Mikrofon an/aus (F{0})",8 + micNo) : global::Radiofrog.Core.L.T("Aux an/aus"), () => Cmd(toggle), micNo > 0 ? "F" + (8 + micNo) : null);
                s.OnBtn.Margin = new Thickness(0, 4, 0, 2); s.OnBtn.HorizontalAlignment = HorizontalAlignment.Stretch; s.OnBtn.MinHeight = 28;
                st.Children.Add(s.OnBtn);
                s.Dev = new TextBlock { FontSize = 10.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
                s.Dev.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
                st.Children.Add(s.Dev);
            }
            else if (key == "pfl")
            {
                var off = UiKit.Btn(global::Radiofrog.Core.L.T("AUS"), global::Radiofrog.Core.L.T("Alles Vorhören beenden"), global::Radiofrog.Core.L.T("Alles Vorhören beenden"), () => Cmd("PFL OFF"));
                off.Margin = new Thickness(0, 4, 0, 2); off.HorizontalAlignment = HorizontalAlignment.Stretch;
                st.Children.Add(off);
            }
            else if (key == "master")
            {
                s.Lim = new TextBlock { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Text = "Limit 0 dB", ToolTip = global::Radiofrog.Core.L.T("Begrenzer (Limiter)") };
                s.Lim.SetResourceReference(TextBlock.ForegroundProperty, "Rl.Fg2");
                st.Children.Add(s.Lim);
            }
            b.Child = st;
            s.Root = b;
            return s;
        }

        void TickMixer(TickDto t)
        {
            if (_mixerPane.Visibility != Visibility.Visible) return;
            foreach (var s in _stripList)
            {
                double v; double[] m;
                switch (s.Key)
                {
                    case "A": v = t.Players.ElementAtOrDefault(0)?.Fader ?? 1; m = t.Meters.A; break;
                    case "B": v = t.Players.ElementAtOrDefault(1)?.Fader ?? 1; m = t.Meters.B; break;
                    case "C": v = t.Players.ElementAtOrDefault(2)?.Fader ?? 1; m = t.Meters.C; break;
                    case "carts": v = t.Carts.Fader; m = t.Meters.Carts; break;
                    case "pfl": v = t.PflLevel; m = t.Meters.Pfl; break;
                    case "master": v = t.Master; m = t.Meters.Master; break;
                    default:
                        if (s.Input < 0 || s.Input >= t.Inputs.Count) continue;
                        v = t.Inputs[s.Input].Fader; m = t.Meters.Inputs.ElementAtOrDefault(s.Input); break;
                }
                s.Fader.Sync(v);
                s.Db.SetText(Fmt.FaderDb(s.Fader.Value));
                s.Meter.Set(m);
                if (s.OnBtn != null && s.Input < t.Inputs.Count)
                {
                    var inp = t.Inputs[s.Input];
                    UiKit.Check(s.OnBtn, inp.On);
                    s.OnBtn.Content = inp.On ? global::Radiofrog.Core.L.T("AN") : global::Radiofrog.Core.L.T("AUS");
                    Res(s.OnBtn, Control.ForegroundProperty, inp.On ? "Rl.OnAir" : null);
                    Res(s.Root, Border.BorderBrushProperty, inp.On ? "Rl.OnAir" : "Rl.Line");
                    var devTxt = inp.Connected ? inp.Status ?? "" : string.IsNullOrEmpty(inp.Status) ? global::Radiofrog.Core.L.T("kein Gerät") : inp.Status;
                    if (inp.Ducks) devTxt += " · " + global::Radiofrog.Core.L.T("senkt Musik ab");
                    if (inp.Denoise > 0) devTxt += " · " + global::Radiofrog.Core.L.T("Rauschfilter") + " " + inp.Denoise;
                    bool openWarn = inp.OpenSecs > 0 && t.MicWarn > 0 && inp.OpenSecs >= t.MicWarn;
                    if (inp.OpenSecs >= 15) devTxt += " · " + global::Radiofrog.Core.L.F("an seit {0} s bei Musik", inp.OpenSecs);
                    UiKit.Text(s.Dev, devTxt);
                    Res(s.Dev, TextBlock.ForegroundProperty, openWarn ? "Rl.OnAir" : "Rl.Fg2");
                    UiKit.Tip(s.Dev, devTxt);
                }
                if (s.Lim != null) UiKit.Text(s.Lim, "Limit " + (t.Meters.Limiter < -0.1 ? Fmt.Num(t.Meters.Limiter, "0.0") : "0") + " dB");
            }
            UiKit.Text(_mixLevel, MixLevelText(t));
            UiKit.Text(_mixStatus, MixStatusText(t));
            UiKit.Text(_duck, t.Duck < -0.5 ? (string.IsNullOrEmpty(t.DuckBy) ? global::Radiofrog.Core.L.F("Talkover aktiv: Musik {0} dB",Fmt.Num(t.Duck, "0")) : global::Radiofrog.Core.L.F("Talkover aktiv: Musik {0} dB, abgesenkt durch „{1}“",Fmt.Num(t.Duck, "0"), t.DuckBy)) : t.AutoTalkover ? global::Radiofrog.Core.L.T("Talkover automatisch, sobald ein Mikro an ist.") : global::Radiofrog.Core.L.T("Automatisches Talkover ist aus."));
        }
    }
}
