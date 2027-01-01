using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    /// <summary>Eine MIDI-Zuordnung – gleiches Modell wie MIDI-Belegung (Status/Data1/Data2-Bedingung → Befehl).</summary>
    public sealed class MidiMapping
    {
        public int Status = 144;               // dezimal mit klarer Navigation (144 = Note On Kanal 1, 176 = CC Kanal 1)
        public int Data1;
        public string Condition = "Greater";   // Any | Greater | Equal | Less
        public int Data2;
        public string Command = "";
        public bool Enabled = true;
        public string Label;                   // Anzeige („Grid 1“, „Fader 3“ …)

        public bool Matches(int status, int d1, int d2)
        {
            if (!Enabled || d1 != Data1) return false;
            // Note On mit Velocity 0 = Note Off
            if (status != Status)
            {
                bool isOffForm = (status & 0xF0) == 0x80 && (Status & 0xF0) == 0x90 && (status & 0x0F) == (Status & 0x0F);
                if (!isOffForm) return false;
                d2 = 0;
            }
            switch (Condition)
            {
                case "Any": return true;
                case "Equal": return d2 == Data2;
                case "Less": return d2 < Data2;
                default: return d2 > Data2;
            }
        }
    }

    public sealed class MidiConfig
    {
        public string InputDevice = "";        // Name; leer = automatisch (APC MINI suchen)
        public string OutputDevice = "";
        public string Profile = "auto";        // auto | apcmini | apcmini2 | none
        public bool Leds = true;
        public string LedLoaded = "cart", LedPlaying = "#e81123", LedEnding = "#e81123", LedPfl = "#ffb900";
        public bool LedBlinkEnding = true;
        public List<MidiMapping> Map = new List<MidiMapping>();
    }

    /// <summary>Wertet eingehende MIDI-Nachrichten aus und liefert die auszuführenden Befehle.</summary>
    public static class MidiRouter
    {
        public static IEnumerable<string> Resolve(IEnumerable<MidiMapping> map, int status, int d1, int d2)
        {
            foreach (var m in map)
                if (m.Matches(status, d1, d2))
                    yield return m.Command.Replace("$DATA2", d2.ToString(CultureInfo.InvariantCulture)).Replace("$DATA1", d1.ToString(CultureInfo.InvariantCulture));
        }

        public static string Describe(int status, int d1, int d2)
        {
            int ch = (status & 0x0F) + 1;
            switch (status & 0xF0)
            {
                case 0x90: return d2 > 0 ? $"Note {d1} an (Kanal {ch})" : global::Radiofrog.Core.L.F("Note {0} aus (Kanal {1})",d1,ch);
                case 0x80: return global::Radiofrog.Core.L.F("Note {0} aus (Kanal {1})",d1,ch);
                case 0xB0: return global::Radiofrog.Core.L.F("Regler {0} = {1} (Kanal {2})",d1,d2,ch);
                default: return $"{status} {d1} {d2}";
            }
        }

        /// <summary>
        /// MIDI-Belegung-Export (Systemsteuerung → Fernsteuerung → Exportieren) einlesen:
        /// <c>Command&lt;n&gt;_Status=144</c>, <c>_Data1</c>, <c>_Data2</c>, <c>_Data2Condition</c>, <c>_Command</c>, <c>_Enabled</c>.
        /// </summary>
        public static List<MidiMapping> ImportMappings(string ini)
        {
            var byIndex = new SortedDictionary<int, Dictionary<string, string>>();
            foreach (var raw in ini.Split('\n'))
            {
                var m = Regex.Match(raw.Trim(), @"^Command(\d+)_(\w+)\s*=\s*(.*)$");
                if (!m.Success) continue;
                int i = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (!byIndex.TryGetValue(i, out var d)) byIndex[i] = d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                d[m.Groups[2].Value] = m.Groups[3].Value.Trim();
            }
            var list = new List<MidiMapping>();
            foreach (var d in byIndex.Values)
            {
                if (d.TryGetValue("Type", out var type) && !type.Equals("MidiCommand", StringComparison.OrdinalIgnoreCase)) continue;
                if (!d.TryGetValue("Command", out var cmd) || cmd.Length == 0) continue;
                list.Add(new MidiMapping
                {
                    Status = ParseInt(d, "Status", 144),
                    Data1 = ParseInt(d, "Data1", 0),
                    Data2 = ParseInt(d, "Data2", 0),
                    Condition = d.TryGetValue("Data2Condition", out var c) && c.Length > 0 ? c : "Any",
                    Command = cmd,
                    Enabled = !d.TryGetValue("Enabled", out var en) || !en.Equals("off", StringComparison.OrdinalIgnoreCase),
                });
            }
            return list;
        }

        /// <summary>Exportiert im MIDI-Belegung-Format (lässt sich dort wieder importieren).</summary>
        public static string ExportMappings(IList<MidiMapping> map)
        {
            var sb = new System.Text.StringBuilder("[Remote0]\r\nType=MIDI\r\nEnabled=on\r\nDevice=0\r\n");
            for (int i = 0; i < map.Count; i++)
            {
                var m = map[i];
                sb.Append($"Command{i}_Type=MidiCommand\r\nCommand{i}_Status={m.Status}\r\nCommand{i}_Data1={m.Data1}\r\nCommand{i}_Data2={m.Data2}\r\n")
                  .Append($"Command{i}_Data2Condition={m.Condition}\r\nCommand{i}_Command={m.Command}\r\nCommand{i}_Enabled={(m.Enabled ? "on" : "off")}\r\n");
            }
            return sb.ToString();
        }

        static int ParseInt(Dictionary<string, string> d, string key, int def)
        {
            if (!d.TryGetValue(key, out var v)) return def;
            v = v.Trim();
            if (v.StartsWith("$")) return int.TryParse(v.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : def;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : def;
        }
    }

    /// <summary>
    /// AKAI APC mini (mk1 und mk2): Standardbelegung und LED-Rückmeldung.
    /// Grid 8×8 = Cart 1–64 (oben links = Cart 1), Fader 1–9 = Player A, Player B, Carts, Mikro 1–4, Aux, Summe.
    /// </summary>
    public static class ApcMini
    {
        public static int[] TrackButtons(bool mk2) => mk2 ? Enumerable.Range(100, 8).ToArray() : Enumerable.Range(64, 8).ToArray();
        public static int[] SceneButtons(bool mk2) => mk2 ? Enumerable.Range(112, 8).ToArray() : Enumerable.Range(82, 8).ToArray();
        public static int ShiftButton(bool mk2) => mk2 ? 122 : 98;

        /// <summary>Grid-Note für Cart 1…64.</summary>
        public static int CartNote(int cart) => (7 - (cart - 1) / 8) * 8 + (cart - 1) % 8;
        public static int NoteCart(int note) => (7 - note / 8) * 8 + note % 8 + 1;

        public static readonly string[] TrackCommands =
        {
            "PLAYER 1-1 START/STOP", "PLAYER 1-2 START/STOP", "PLAYER 1-1 PFL ON/OFF", "PLAYER 1-2 PFL ON/OFF",
            "PLAYLIST 1 NEXT", "AUTOMATION 1 ON/OFF", "TALKOVER ON/OFF", "CARTWALL STOP ALL",
        };
        public static readonly string[] TrackLabels = { "Player A", "Player B", global::Radiofrog.Core.L.T("Vorhören A"), global::Radiofrog.Core.L.T("Vorhören B"), global::Radiofrog.Core.L.T("Weiter"), "Automation", "Talkover", global::Radiofrog.Core.L.T("Carts stopp") };
        public static readonly string[] SceneCommands =
        {
            "MIC 1 ON/OFF", "MIC 2 ON/OFF", "MIC 3 ON/OFF", "MIC 4 ON/OFF", "AUX ON/OFF",
            "CARTWALL FADEOUT ALL", "CARTWALL PAGE NEXT", "CARTWALL MODE TOGGLE ON AIR/PFL",
        };
        public static readonly string[] SceneLabels = { global::Radiofrog.Core.L.T("Mikro 1"), global::Radiofrog.Core.L.T("Mikro 2"), global::Radiofrog.Core.L.T("Mikro 3"), global::Radiofrog.Core.L.T("Mikro 4"), "Aux", "Carts ausblenden", global::Radiofrog.Core.L.T("Nächste Cart-Seite"), global::Radiofrog.Core.L.T("Carts vorhören") };
        /// <summary>Standard: Fader 1–2 Player A/B, Fader 3–9 je eine Cart-Taste (Cart 1–7 der aktuellen Seite).</summary>
        public static readonly string[] FaderCommands =
        {
            "PLAYER 1-1 VOLUME $DATA2/127", "PLAYER 1-2 VOLUME $DATA2/127",
            "CARTWALL 1 VOLUME $DATA2/127", "CARTWALL 2 VOLUME $DATA2/127", "CARTWALL 3 VOLUME $DATA2/127", "CARTWALL 4 VOLUME $DATA2/127",
            "CARTWALL 5 VOLUME $DATA2/127", "CARTWALL 6 VOLUME $DATA2/127", "CARTWALL 7 VOLUME $DATA2/127",
        };
        public static readonly string[] FaderLabels = { "Player A", "Player B", "Cart 1", "Cart 2", "Cart 3", "Cart 4", "Cart 5", "Cart 6", "Cart 7" };
        /// <summary>Alternative (bis 1.0.12 Standard): Fader 3–9 = Carts gesamt, Mikro 1–4, Aux, Summe.</summary>
        public static readonly string[] FaderChannelCommands =
        {
            "PLAYER 1-1 VOLUME $DATA2/127", "PLAYER 1-2 VOLUME $DATA2/127", "CARTWALL VOLUME $DATA2/127",
            "MIC 1 VOLUME $DATA2/127", "MIC 2 VOLUME $DATA2/127", "MIC 3 VOLUME $DATA2/127", "MIC 4 VOLUME $DATA2/127",
            "AUX VOLUME $DATA2/127", "MASTER VOLUME $DATA2/127",
        };

        /// <summary>Alte Standard-Fader (Kanäle) in einer gespeicherten Belegung auf „je eine Cart“ umstellen. Eigene Belegungen bleiben unberührt.</summary>
        public static bool MigrateFadersToCarts(List<MidiMapping> map)
        {
            if (map == null) return false;
            var faders = map.Where(m => m.Status == 176 && m.Data1 >= 50 && m.Data1 <= 56).ToList();
            if (faders.Count != 7) return false;
            for (int i = 0; i < 7; i++)
                if (!string.Equals(faders.FirstOrDefault(m => m.Data1 == 50 + i)?.Command, FaderChannelCommands[2 + i], StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var m in faders) { int i = m.Data1 - 48; m.Command = FaderCommands[i]; m.Label = "Fader " + (i + 1); }
            return true;
        }

        public static List<MidiMapping> DefaultMap(bool mk2)
        {
            var l = new List<MidiMapping>();
            for (int cart = 1; cart <= 64; cart++)
                l.Add(new MidiMapping { Status = 144, Data1 = CartNote(cart), Condition = "Greater", Command = "CARTWALL " + cart + " START/STOP", Label = "Grid " + cart });
            var tb = TrackButtons(mk2); var sb = SceneButtons(mk2);
            for (int i = 0; i < 8; i++)
            {
                l.Add(new MidiMapping { Status = 144, Data1 = tb[i], Condition = "Greater", Command = TrackCommands[i], Label = global::Radiofrog.Core.L.T("Taste unten ") + (i + 1) });
            }
            for (int i = 0; i < 8; i++)
                l.Add(new MidiMapping { Status = 144, Data1 = sb[i], Condition = "Greater", Command = SceneCommands[i], Label = global::Radiofrog.Core.L.T("Taste rechts ") + (i + 1) });
            for (int i = 0; i < 9; i++)
                l.Add(new MidiMapping { Status = 176, Data1 = 48 + i, Condition = "Any", Command = FaderCommands[i], Label = "Fader " + (i + 1) });
            return l;
        }

        /// <summary>Erkennt das Modell am Gerätenamen.</summary>
        public static bool? Detect(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return null;
            var n = deviceName.ToLowerInvariant();
            if (!n.Contains("apc") || !n.Contains("mini")) return null;
            return n.Contains("mk2") || n.Contains("mkii") || n.Contains("mk 2");
        }

        // mk2-Farbpalette (Velocity-Werte), passend zu Cart-Farben
        static readonly (int vel, int r, int g, int b)[] Palette =
        {
            (5, 255, 0, 0), (9, 255, 120, 0), (13, 255, 230, 0), (21, 0, 255, 0), (29, 0, 255, 120),
            (37, 0, 200, 255), (45, 0, 60, 255), (49, 120, 0, 255), (53, 255, 0, 255), (57, 255, 0, 90), (3, 255, 255, 255),
        };

        public static int NearestColor(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length < 7) return 21;
            int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
            int best = 21; double bd = double.MaxValue;
            // Farbton zählt mehr als Helligkeit: auf maximale Helligkeit normieren
            double m = Math.Max(1, Math.Max(r, Math.Max(g, b)));
            double R = r * 255 / m, G = g * 255 / m, B = b * 255 / m;
            if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 30) return 3; // grau/weiß
            foreach (var p in Palette)
            {
                double d = (p.r - R) * (p.r - R) + (p.g - G) * (p.g - G) + (p.b - B) * (p.b - B);
                if (d < bd) { bd = d; best = p.vel; }
            }
            return best;
        }

        public enum Led { Off, On, Blink }
        public enum Pad { Off, Loaded, Playing, Ending, Pfl }

        /// <summary>MIDI-Nachricht (als int für winmm: status | d1&lt;&lt;8 | d2&lt;&lt;16) für eine Grid-Taste.</summary>
        public static int PadMessage(bool mk2, int note, Pad state, string color, MidiConfig config = null)
        {
            int status, vel;
            if (!mk2)
            {
                // mk1: 0 aus, 1 grün, 2 grün blinkt, 3 rot, 4 rot blinkt, 5 gelb, 6 gelb blinkt
                status = 0x90;
                vel = state == Pad.Loaded ? 1 : state == Pad.Playing ? 3 : state == Pad.Ending ? 4 : state == Pad.Pfl ? 6 : 0;
            }
            else
            {
                switch (state)
                {
                    case Pad.Loaded: status = 0x92; vel = NearestColor(color); break;   // Cart-Farbe, 50 %
                    case Pad.Playing: status = 0x96; vel = 5; break;                    // rot, voll
                    case Pad.Ending: status = 0x9D; vel = 5; break;                     // rot, blinkt
                    case Pad.Pfl: status = 0x9A; vel = 13; break;                       // gelb, pulsiert
                    default: status = 0x90; vel = 0; break;
                }
            }
            if (config != null && state != Pad.Off)
            {
                string selected = state == Pad.Loaded ? config.LedLoaded : state == Pad.Playing ? config.LedPlaying : state == Pad.Ending ? config.LedEnding : config.LedPfl;
                if (selected == "cart") selected = color;
                selected = CartSlot.SafeColor(selected);
                if (!string.IsNullOrEmpty(selected))
                {
                    if (mk2) vel = NearestColor(selected);
                    else { int rgb = Convert.ToInt32(selected.Substring(1),16); int red=(rgb>>16)&255, green=(rgb>>8)&255;
                        int basic = red > green*1.4 ? 3 : green > red*1.4 ? 1 : 5;
                        vel = basic + ((state == Pad.Ending && config.LedBlinkEnding) || state == Pad.Pfl ? 1 : 0); }
                }
                if (state == Pad.Ending && !config.LedBlinkEnding) { if (mk2) status = 0x96; else if (vel%2==0 && vel>0) vel--; }
            }
            return status | (note << 8) | (vel << 16);
        }

        public static int ButtonMessage(int note, Led state) => 0x90 | (note << 8) | ((state == Led.On ? 1 : state == Led.Blink ? 2 : 0) << 16);
    }
}

namespace Radiofrog.Core
{
    /// <summary>
    /// LED-Rückmeldung: leitet den Leuchtzustand jeder belegten Taste aus ihrem Befehl ab –
    /// funktioniert damit auch mit eigener oder aus MIDI-Belegung importierter Belegung.
    /// </summary>
    public static class ApcFeedback
    {
        /// <summary>Note → fertige MIDI-Nachricht. Aufruf unter <c>Engine.Sync</c>.</summary>
        public static Dictionary<int, int> Compute(Engine e, bool mk2)
        {
            var colorLeds = e.ApcColor.Leds(mk2);
            if (colorLeds != null) return colorLeds;
            var d = Normal(e, mk2);
            // Nach dem Farbmodus: alles, was nur dort leuchtete, wieder löschen
            if (e.ApcColor.Used)
            {
                for (int n = 0; n < 64; n++) if (!d.ContainsKey(n)) d[n] = 0x90 | (n << 8);
                foreach (var n in ApcMini.TrackButtons(mk2).Concat(ApcMini.SceneButtons(mk2))) if (!d.ContainsKey(n)) d[n] = ApcMini.ButtonMessage(n, ApcMini.Led.Off);
            }
            return d;
        }

        static Dictionary<int, int> Normal(Engine e, bool mk2)
        {
            var d = new Dictionary<int, int>();
            foreach (var m in e.Settings.Midi.Map)
            {
                if (!m.Enabled || (m.Status & 0xF0) != 0x90 || d.ContainsKey(m.Data1)) continue;
                var cmd = Regex.Replace(m.Command.ToUpperInvariant().Trim(), @"\s+", " ");
                bool grid = m.Data1 < 64;
                Match x;
                if ((x = Regex.Match(cmd, @"^CARTWALL (\d+) (START/STOP|START|TOGGLE|STOP|FADEOUT)$")).Success)
                {
                    int n = int.Parse(x.Groups[1].Value);
                    int page = e.Carts.CurrentPage, idx = n - 1;
                    if (idx >= 64) { page = idx / 64; idx %= 64; }
                    var slot = e.Carts.Slot(page, idx);
                    var st = ApcMini.Pad.Off;
                    if (slot != null && !slot.IsEmpty)
                    {
                        st = e.CartMode == "pfl" ? ApcMini.Pad.Pfl : ApcMini.Pad.Loaded;
                        if (e.Carts.TryGetPlaying(page, idx, out var pos, out var len))
                            st = !slot.Loop && len - pos < 5 ? ApcMini.Pad.Ending : ApcMini.Pad.Playing;
                    }
                    if (x.Groups[2].Value == "FADEOUT" || x.Groups[2].Value == "STOP")
                        d[m.Data1] = grid ? ApcMini.PadMessage(mk2, m.Data1, st == ApcMini.Pad.Playing || st == ApcMini.Pad.Ending ? st : ApcMini.Pad.Off, slot?.Color, e.Settings.Midi)
                                          : ApcMini.ButtonMessage(m.Data1, st == ApcMini.Pad.Playing || st == ApcMini.Pad.Ending ? ApcMini.Led.On : ApcMini.Led.Off);
                    else
                        d[m.Data1] = grid ? ApcMini.PadMessage(mk2, m.Data1, st, slot?.Color, e.Settings.Midi)
                                          : ApcMini.ButtonMessage(m.Data1, st == ApcMini.Pad.Ending ? ApcMini.Led.Blink : st == ApcMini.Pad.Playing ? ApcMini.Led.On : ApcMini.Led.Off);
                    continue;
                }
                var led = ButtonState(e, cmd);
                d[m.Data1] = grid
                    ? ApcMini.PadMessage(mk2, m.Data1, led == ApcMini.Led.Off ? ApcMini.Pad.Off : led == ApcMini.Led.Blink ? ApcMini.Pad.Ending : ApcMini.Pad.Playing, null, e.Settings.Midi)
                    : ApcMini.ButtonMessage(m.Data1, led);
            }
            return d;
        }

        static ApcMini.Led ButtonState(Engine e, string cmd)
        {
            Match x;
            if ((x = Regex.Match(cmd, @"^PLAYER \d+-(\d+) (.+)$")).Success)
            {
                int i = int.Parse(x.Groups[1].Value) - 1;
                if (i < 0 || i >= e.Players.Count) return ApcMini.Led.Off;
                var p = e.Players[i];
                if (x.Groups[2].Value.StartsWith("PFL")) return p.Pfl ? ApcMini.Led.On : ApcMini.Led.Off;
                if (p.IsOnAir)
                {
                    var t = p.Track;
                    return t != null && t.EffectiveCueOut - p.Position < 10 ? ApcMini.Led.Blink : ApcMini.Led.On;
                }
                if (p.State == PlayerState.Paused) return ApcMini.Led.Blink;
                return ApcMini.Led.Off;
            }
            if (cmd.StartsWith("AUTOMATION")) return e.Automation ? ApcMini.Led.On : ApcMini.Led.Off;
            if (cmd.StartsWith("PLAYLIST") && cmd.EndsWith("NEXT")) return e.NextPlayer() != null ? ApcMini.Led.On : ApcMini.Led.Off;
            if (cmd.StartsWith("TALKOVER")) return e.Mixer.ManualTalkover ? ApcMini.Led.On : e.Mixer.DuckLevel < 0.99f ? ApcMini.Led.Blink : ApcMini.Led.Off;
            if ((x = Regex.Match(cmd, @"^(?:MIC|MIKRO|INPUT) (\d+) ")).Success)
            {
                int i = int.Parse(x.Groups[1].Value) - 1;
                if (i < 0 || i >= e.Inputs.Count) return ApcMini.Led.Off;
                var inp = e.Inputs[i];
                return inp.On ? (inp.Connected ? ApcMini.Led.On : ApcMini.Led.Blink) : ApcMini.Led.Off;
            }
            if (cmd.StartsWith("AUX ")) return e.Inputs[4].On ? ApcMini.Led.On : ApcMini.Led.Off;
            if (cmd.StartsWith("CARTWALL MODE")) return e.CartMode == "pfl" ? ApcMini.Led.Blink : ApcMini.Led.Off;
            if (cmd.StartsWith("CARTWALL PAGE")) return e.Carts.CurrentPage > 0 ? ApcMini.Led.On : ApcMini.Led.Off;
            if (cmd.StartsWith("CARTWALL STOP") || cmd.StartsWith("CARTWALL FADE")) return e.Carts.AnyPlaying ? ApcMini.Led.On : ApcMini.Led.Off;
            if (cmd == "ADBREAK" || cmd == "WERBUNG" || cmd == "AD BREAK")
            {
                var st = e.AdState().State;
                return st == "due" || st == "urgent" ? ApcMini.Led.Blink : st == "armed" ? ApcMini.Led.On : ApcMini.Led.Off;
            }
            if (cmd.StartsWith("RECORD") || cmd.StartsWith("AUFNAHME")) return e.Recorder.Running ? ApcMini.Led.Blink : ApcMini.Led.Off;
            if (cmd.StartsWith("STREAM") || cmd.StartsWith("ENCODER"))
            {
                bool any = false, online = false;
                foreach (var s in e.Streams) { any |= s.Running; online |= s.Status == "online"; }
                return online ? ApcMini.Led.On : any ? ApcMini.Led.Blink : ApcMini.Led.Off;
            }
            return ApcMini.Led.Off;
        }
    }
}
