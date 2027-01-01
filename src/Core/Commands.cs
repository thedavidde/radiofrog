using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    /// <summary>
    /// Textbefehle im MIDI-Belegung-Stil – dieselben Befehle kommen von Oberfläche, Tastatur und MIDI.
    /// Beispiele: „PLAYER 1-1 START/STOP“, „CARTWALL 5 START/STOP“, „AUTOMATION 1 ON/OFF“, „MIC 2 ON“, „PLAYER 1-2 VOLUME 64/127“.
    /// </summary>
    public sealed partial class Engine
    {

        /// <summary>Befehl ausführen (thread-sicher; läuft auf dem Steuer-Thread).</summary>
        public void Execute(string command) => Post(() => ExecuteNow(command));

        public static readonly string[] KnownCommands = new[]
        {
            "PLAYER 1-1 FADEOUT", "PLAYER 1-2 FADEOUT", "PLAYLIST 1 FADEOUT",
            "PLAYER 1-1 START", "PLAYER 1-1 STOP", "PLAYER 1-1 START/STOP", "PLAYER 1-1 PAUSE", "PLAYER 1-1 PAUSE/RESUME", "PLAYER 1-1 PFL ON/OFF", "PLAYER 1-1 EJECT", "PLAYER 1-1 VOLUME $DATA2/127",
            "PLAYER 1-2 START", "PLAYER 1-2 STOP", "PLAYER 1-2 START/STOP", "PLAYER 1-2 PAUSE", "PLAYER 1-2 PAUSE/RESUME", "PLAYER 1-2 PFL ON/OFF", "PLAYER 1-2 EJECT", "PLAYER 1-2 VOLUME $DATA2/127",
            "PLAYLIST 1 CLEAR", "PLAYLIST 1 REPLAN", "PLAYLIST 1 NEXT", "PLAYLIST 1 STOP", "AUTOMATION 1 ON", "AUTOMATION 1 OFF", "AUTOMATION 1 ON/OFF", "AUTONEXT ON", "AUTONEXT OFF", "AUTONEXT ON/OFF",
            "CARTWALL 1 START/STOP", "CARTWALL 1 START", "CARTWALL 1 STOP", "CARTWALL 1 FADEOUT", "CARTWALL 1 VOLUME $DATA2/127",
            "CARTWALL STOP ALL", "CARTWALL FADEOUT ALL", "CARTWALL VOLUME $DATA2/127", "CARTWALL PAGE NEXT", "CARTWALL PAGE PREV", "CARTWALL PAGE 1",
            "CARTWALL MODE TOGGLE ON AIR/PFL",
            "MIC 1 ON", "MIC 1 OFF", "MIC 1 ON/OFF", "MIC 1 VOLUME $DATA2/127", "MIC ALL OFF",
            "AUX ON/OFF", "AUX VOLUME $DATA2/127", "MASTER VOLUME $DATA2/127", "PFL VOLUME $DATA2/127",
            "VOICETRACK RECORD", "LISTENERS", "LISTENERS WATCH ON/OFF", "APC COLORMODE ON", "APC COLORMODE OFF", "APC COLORMODE ON/OFF", "APC TEST", "TALKOVER ON", "TALKOVER OFF", "TALKOVER ON/OFF", "MONITOR ON", "MONITOR OFF", "MONITOR ON/OFF", "MONITORMUSIC ON", "MONITORMUSIC OFF", "MONITORMUSIC ON/OFF", "MONITORMUSIC UP", "MONITORMUSIC DOWN", "GUESTMUSIC ON", "GUESTMUSIC OFF", "GUESTMUSIC ON/OFF",
            "ADBREAK", "NEWS NEXT", "NEWS NOW", "NEWS 1 NEXT", "NEWS 2 NEXT", "NEWS 3 NEXT",
            "STREAM ON", "STREAM OFF", "STREAM ON/OFF", "RECORD ON", "RECORD OFF", "RECORD ON/OFF",
        }.Concat(Enumerable.Range(1, 64).SelectMany(i => new[] { "START/STOP", "START", "STOP", "FADEOUT", "VOLUME $DATA2/127" }.Select(action => "CARTWALL " + i + " " + action)))
         .Concat(Enumerable.Range(1, 12).Select(i => "CARTWALL PAGE " + i)).Distinct().ToArray();

        public bool ExecuteNow(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return false;
            var cmd = Regex.Replace(command.Trim().ToUpperInvariant(), @"\s+", " ");
            // Accept common recording labels used by older/manual key assignments.
            if(cmd=="RECORD"||cmd=="RECORD START/STOP"||cmd=="RECORD/RECORD STOP"||cmd=="AUFNAHME START/STOP")cmd="RECORD ON/OFF";
            Match m;

            // ── Player ──
            if ((m = Regex.Match(cmd, @"^PLAYER (\d+)-(\d+) (.+)$")).Success)
            {
                int idx = int.Parse(m.Groups[2].Value) - 1;
                if (idx < 0 || idx >= Players.Count) return false;
                var p = Players[idx];
                var act = m.Groups[3].Value;
                switch (act)
                {
                    case "START": if (!p.IsOnAir) StartPlayer(p); return true;
                    case "STOP": StopPlayer(p); return true;
                    case "FADEOUT": case "FADE": case "AUSBLENDEN": FadeOut(p); return true;
                    case "START/STOP": if (p.IsOnAir) StopPlayer(p); else StartPlayer(p); return true;
                    case "PAUSE": p.Pause(); Changed(); return true;
                    case "PAUSE/RESUME":
                    case "START/PAUSE":
                        if (p.State == PlayerState.Playing) p.Pause(); else StartPlayer(p); Changed(); return true;
                    case "PFL ON": p.SetPfl(true); return true;
                    case "PFL OFF": p.SetPfl(false); return true;
                    case "PFL ON/OFF": case "PFL": p.SetPfl(!p.Pfl); return true;
                    case "EJECT": Eject(p); return true;
                    case "RESET": p.Seek(p.Track?.CueIn ?? 0); return true;
                }
                if (act.StartsWith("VOLUME ")) { p.Fader = Value(act.Substring(7), p.Fader); if (p == A) Settings.FaderA = p.Fader; else if (p == C) Settings.FaderC = p.Fader; else Settings.FaderB = p.Fader; return true; }
                if (act.StartsWith("SEEK ")) { p.Seek(Value(act.Substring(5), 0)); return true; }
                return false;
            }

            // ── Playlist / Automation ──
            if ((m = Regex.Match(cmd, @"^PLAYLIST \d+ (.+)$")).Success)
            {
                switch (m.Groups[1].Value)
                {
                    case "NEXT": Next(); return true;
                    case "STOP": foreach (var p in Players) StopPlayer(p); return true;
                    case "FADEOUT": case "FADE": foreach (var p in Players) FadeOut(p); return true;
                    case "CLEAR": Clear(); return true;
                    case "REPLAN": ReplanAll(); return true;
                }
                return false;
            }
            if ((m = Regex.Match(cmd, @"^(?:AUTONEXT|PLAYLIST 1 AUTONEXT)(?: (ON|OFF|ON/OFF|TOGGLE))?$")).Success)
            {
                var v = m.Groups[1].Success ? m.Groups[1].Value : "ON/OFF";
                AutoNext = v == "ON" || (v != "OFF" && !AutoNext);
                if (AutoNext && Automation) Say("info", global::Radiofrog.Core.L.T("Auto-Weiter ist nur im Assist-Modus nötig – die Automation läuft bereits."));
                else Say("info", AutoNext ? global::Radiofrog.Core.L.T("Auto-Weiter an: Nach diesem Titel startet einmal der nächste.") : global::Radiofrog.Core.L.T("Auto-Weiter aus."));
                Changed();
                return true;
            }
            if ((m = Regex.Match(cmd, @"^AUTOMATION(?: \d+)? (ON|OFF|ON/OFF|TOGGLE)$")).Success)
            {
                var v = m.Groups[1].Value;
                Automation = v == "ON" || (v != "OFF" && !Automation);
                if (Automation) Fill();
                Changed();
                return true;
            }

            // ── Cartwall ──
            if (cmd.StartsWith("CARTWALL ")) return CartCommand(cmd.Substring(9));

            // ── Mikrofone / Aux ──
            if ((m = Regex.Match(cmd, @"^(?:MIC|MIKRO|INPUT) (\d+|ALL) (.+)$")).Success)
            {
                var targets = m.Groups[1].Value == "ALL" ? Inputs.Take(4).ToList() : new List<InputChannel> { InputAt(int.Parse(m.Groups[1].Value)) };
                foreach (var inp in targets) if (inp != null) InputCommand(inp, m.Groups[2].Value);
                return true;
            }
            if ((m = Regex.Match(cmd, @"^AUX (.+)$")).Success) { InputCommand(Inputs[4], m.Groups[1].Value); return true; }

            // ── Summe / Talkover / PFL ──
            if ((m = Regex.Match(cmd, @"^MASTER VOLUME (.+)$")).Success) { Mixer.Master = Settings.Master = Value(m.Groups[1].Value, Mixer.Master); return true; }
            if ((m = Regex.Match(cmd, @"^PFL VOLUME (.+)$")).Success) { Mixer.PflLevel = Settings.PflLevel = Value(m.Groups[1].Value, Mixer.PflLevel); return true; }
            if ((m = Regex.Match(cmd, @"^PFL OFF$")).Success) { foreach (var p in Players) p.SetPfl(false); CartMode = "onair"; Changed(); return true; }
            if ((m = Regex.Match(cmd, @"^TALKOVER (ON|OFF|ON/OFF|TOGGLE)$")).Success)
            {
                var v = m.Groups[1].Value;
                Mixer.ManualTalkover = v == "ON" || (v != "OFF" && !Mixer.ManualTalkover);
                Changed();
                return true;
            }

            if (Regex.IsMatch(cmd, @"^(?:VOICETRACK|MODERATION) (?:RECORD|AUFNEHMEN|ON/OFF)$")) { VoiceRecordToggle(); return true; }
            if (Regex.IsMatch(cmd, @"^(?:LISTENERS|HOERER|HÖRER)(?: (?:SAY|ANSAGEN|READ))?$")) { ListenersAnnounce(); return true; }
            if ((m = Regex.Match(cmd, @"^(?:LISTENERS|HOERER|HÖRER) WATCH (ON|OFF|ON/OFF)$")).Success)
            {
                bool want;
                lock (Sync) { want = m.Groups[1].Value == "ON" || (m.Groups[1].Value == "ON/OFF" && !Settings.Listeners.Watch); Settings.Listeners.Watch = want; }
                ApplyListenerSettings();
                if (want && !(Settings.Listeners.Configured || (Settings.Listeners.Source == "lautfm" && !string.IsNullOrWhiteSpace(Settings.LautfmStation)))) { Say("warn", global::Radiofrog.Core.L.T("Bitte erst unter Einstellungen → Hörerstatistik Server, Port und Admin-Kennwort eintragen.")); lock (Sync) Settings.Listeners.Watch = false; ApplyListenerSettings(); }
                else Say("info", want ? global::Radiofrog.Core.L.F("Hörer-Überwachung an. Alle {0} Sekunden wird geprüft, Änderungen werden angesagt.", Math.Max(10, Settings.Listeners.IntervalSec)) : global::Radiofrog.Core.L.T("Hörer-Überwachung aus."));
                Changed(); return true;
            }
            // APC-Farbmodus und LED-Test
            if ((m = Regex.Match(cmd, @"^APC (?:COLORMODE|FARBMODUS|COLOURMODE)(?: (ON|OFF|ON/OFF|TOGGLE))?$")).Success)
            {
                var v = m.Groups[1].Success ? m.Groups[1].Value : "ON/OFF";
                ApcColor.Set(v == "ON" || (v != "OFF" && !ApcColor.Active));
                return true;
            }
            if (Regex.IsMatch(cmd, @"^APC (?:TEST|LEDTEST)$")) { ApcColor.StartTest(); return true; }

            // Mithören (Sendeausgang) – Stream und Aufnahme bleiben unberührt
            if ((m = Regex.Match(cmd, @"^MONITOR (ON|OFF|ON/OFF|TOGGLE)$")).Success)
            {
                var v = m.Groups[1].Value;
                Mixer.MonitorMute = !(v == "ON" || (v != "OFF" && Mixer.MonitorMute));
                Say("info", Mixer.MonitorMute ? global::Radiofrog.Core.L.T("Mithören aus. Stream und Aufnahme laufen weiter.") : global::Radiofrog.Core.L.T("Mithören an."));
                Changed();
                return true;
            }

            // Player und Carts nur im Kopfhörer leiser (optional, Einstellungen → Talkover); Stream und Aufnahme bleiben gleich
            if ((m = Regex.Match(cmd, @"^MONITORMUSIC (ON|OFF|ON/OFF|TOGGLE|UP|DOWN)$")).Success)
            {
                var v = m.Groups[1].Value;
                if (v == "UP" || v == "DOWN")
                {
                    if (!Settings.MonitorMusicDuck) { Settings.MonitorMusicDuck = true; Settings.MonitorMusicDb = -12; }
                    Settings.MonitorMusicDb = Math.Max(-40, Math.Min(0, Settings.MonitorMusicDb + (v == "UP" ? 3 : -3)));
                }
                else Settings.MonitorMusicDuck = v == "ON" || (v != "OFF" && !Settings.MonitorMusicDuck);
                Mixer.MonitorMusicDuck = Settings.MonitorMusicDuck; Mixer.MonitorMusicDb = Settings.MonitorMusicDb;
                Say("info", !Settings.MonitorMusicDuck ? global::Radiofrog.Core.L.T("Musik im Kopfhörer wieder normal laut.")
                    : global::Radiofrog.Core.L.F("Musik im Kopfhörer {0} Dezibel leiser. Stream und Aufnahme bleiben gleich.", (int)Math.Round(-Settings.MonitorMusicDb)));
                try { Settings.Save(); } catch { }
                Changed();
                return true;
            }

            // Musik für den Gast im zweiten Abhörausgang (z. B. Discord über virtuelles Audiokabel) ein-/ausschalten
            if ((m = Regex.Match(cmd, @"^GUESTMUSIC (ON|OFF|ON/OFF|TOGGLE)$")).Success)
            {
                var v = m.Groups[1].Value;
                if (!Settings.GuestFeedByKey)
                {
                    Say("warn", global::Radiofrog.Core.L.T("Musik für den Gast ist nicht aktiv. In den Einstellungen unter Audio „Zweiter Abhörausgang: Musik nur auf Tastendruck“ einschalten."));
                    return true;
                }
                Mixer.GuestMusic = v == "ON" || (v != "OFF" && !Mixer.GuestMusic);
                Say("info", Mixer.GuestMusic ? global::Radiofrog.Core.L.T("Gast hört jetzt die Musik.") : global::Radiofrog.Core.L.T("Gast hört keine Musik mehr."));
                Changed();
                return true;
            }

            // ── Stream / Aufnahme ──
            if ((m = Regex.Match(cmd, @"^(?:STREAM|ENCODER)(?: (\d+))? (ON|OFF|ON/OFF|START|STOP)$")).Success)
            {
                var list = m.Groups[1].Success ? Streams.Skip(int.Parse(m.Groups[1].Value) - 1).Take(1).ToList() : Streams.Where(s => s.Config.Enabled).ToList();
                if (list.Count == 0) { Say("warn", global::Radiofrog.Core.L.T("Kein Stream eingerichtet (Einstellungen → Stream).")); return true; }
                var v = m.Groups[2].Value;
                bool on = v == "ON" || v == "START" || (v == "ON/OFF" && !list.Any(s => s.Running));
                foreach (var s in list) { if (on) s.Start(); else s.Stop(); }
                Changed();
                return true;
            }
            if (cmd == "ADBREAK" || cmd == "AD BREAK" || cmd == "WERBUNG" || cmd == "START_AD_BREAK") { TriggerAd(); return true; }
            if (cmd == "ADBREAK FORCE") { TriggerAd(force: true); return true; }
            if ((m = Regex.Match(cmd, @"^(?:NEWS|NACHRICHTEN)(?: ([123]))? ?(NEXT|NOW|)$")).Success)
            {
                int kind = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : Settings.NewsKind;
                bool now = m.Groups[2].Value == "NOW";
                _ = PlayNewsAsync(kind, now);
                return true;
            }
            if ((m = Regex.Match(cmd, @"^(?:RECORD|AUFNAHME) (ON|OFF|ON/OFF|START|STOP)$")).Success)
            {
                var v = m.Groups[1].Value;
                bool on = v == "ON" || v == "START" || (v == "ON/OFF" && !Recorder.Running);
                if (on) Recorder.Start(); else Recorder.Stop();
                Changed();
                return true;
            }

            Say("warn", "Unbekannter Befehl: " + command);
            return false;
        }

        InputChannel InputAt(int n) => n >= 1 && n <= Inputs.Count ? Inputs[n - 1] : null;

        void InputCommand(InputChannel inp, string act)
        {
            switch (act)
            {
                case "ON": inp.On = true; break;
                case "OFF": inp.On = false; break;
                case "ON/OFF": case "TOGGLE": inp.On = !inp.On; break;
                default:
                    if (act.StartsWith("VOLUME "))
                    {
                        inp.Fader = Value(act.Substring(7), inp.Fader);
                        if (inp.Number - 1 < Settings.Inputs.Count) Settings.Inputs[inp.Number - 1].Fader = inp.Fader;
                    }
                    break;
            }
            if (inp.On && !inp.Connected) Say("warn", inp.Name + global::Radiofrog.Core.L.T(" ist an, aber kein Gerät verbunden."));
            Changed();
        }

        bool CartCommand(string rest)
        {
            Match m;
            int pageCount = Math.Max(1, Math.Min(Settings.CartPages, Carts.Pages.Count));
            switch (rest)
            {
                case "STOP ALL": case "STOPALL": Carts.StopAll(true); Changed(); return true;
                case "FADEOUT ALL": case "FADE ALL": Carts.StopAll(false); Changed(); return true;
                case "PAGE NEXT": return ChangeCartPage((Carts.CurrentPage + 1) % pageCount);
                case "PAGE PREV": return ChangeCartPage((Carts.CurrentPage + pageCount - 1) % pageCount);
                case "MODE TOGGLE ON AIR/PFL":
                case "MODE TOGGLE ON AIR/OFF AIR":
                    CartMode = CartMode == "onair" ? "pfl" : "onair"; Changed(); return true;
                case "MODE ON AIR": CartMode = "onair"; Changed(); return true;
                case "MODE PFL": case "MODE OFF AIR": CartMode = "pfl"; Changed(); return true;
            }
            if ((m = Regex.Match(rest, @"^PAGE (\d+)$")).Success)
            {
                int pg = int.Parse(m.Groups[1].Value) - 1;
                return ChangeCartPage(pg);
            }
            if ((m = Regex.Match(rest, @"^VOLUME (.+)$")).Success) { Carts.Fader = Settings.FaderCarts = Value(m.Groups[1].Value, Carts.Fader); return true; }
            if ((m = Regex.Match(rest, @"^(\d+) (.+)$")).Success)
            {
                int n = int.Parse(m.Groups[1].Value);
                int page = Carts.CurrentPage, idx = n - 1;
                if (idx >= 64) { page = idx / 64; idx %= 64; } // 65… = Folgeseiten
                var slot = Carts.Slot(page, idx);
                if (slot == null) return false;
                switch (m.Groups[2].Value)
                {
                    case "START/STOP": case "TOGGLE": Carts.Toggle(page, idx); break;
                    case "START": Carts.Start(page, idx); break;
                    case "STOP": Carts.Stop(page, idx, true); break;
                    case "FADEOUT": case "FADE": Carts.Stop(page, idx, false); break;
                    default:
                        // Fader der einzelnen Taste (wie MIDI-Belegung „CARTWALL n VOLUME“); wirkt sofort, auch während das Cart läuft
                        if (m.Groups[2].Value.StartsWith("VOLUME ")) { slot.Volume = Value(m.Groups[2].Value.Substring(7), slot.Volume); }
                        else return false;
                        break;
                }
                if (Carts.LastError != null) { Say("error", "Cart: " + Carts.LastError); Carts.LastError = null; }
                Changed();
                return true;
            }
            return false;
        }

        bool ChangeCartPage(int page)
        {
            if (page < 0 || page >= Math.Min(Settings.CartPages, Carts.Pages.Count)) { Say("warn", L.F("Cart-Seite {0} ist nicht eingerichtet.", page + 1)); return false; }
            Carts.CurrentPage = page; Changed();
            Say("info", L.F("Cart-Seite {0}: {1}.", page + 1, Carts.Pages[page].Name));
            return true;
        }

        /// <summary>Wert wie „64/127“, „0.5“, „80%“ → 0…1.</summary>
        public static double Value(string s, double fallback)
        {
            s = s.Trim().Replace(',', '.');
            try
            {
                if (s.EndsWith("%")) return Clamp(double.Parse(s.TrimEnd('%'), CultureInfo.InvariantCulture) / 100);
                var parts = s.Split('/');
                if (parts.Length == 2) return Clamp(double.Parse(parts[0], CultureInfo.InvariantCulture) / double.Parse(parts[1], CultureInfo.InvariantCulture));
                return Clamp(double.Parse(s, CultureInfo.InvariantCulture));
            }
            catch { return fallback; }
        }

        static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v));
    }
}
