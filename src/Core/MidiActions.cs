using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    /// <summary>Eine Aktion, die sich einer MIDI-Taste oder einem Regler zuordnen lässt – mit Namen in Klartext statt Befehlstext.</summary>
    public sealed class MidiAction
    {
        public string Command, Name, Group;
        /// <summary>Braucht einen Wert (Regler, Fader, Drehknopf) statt eines Tastendrucks.</summary>
        public bool Level;
        public string Display => Group + ": " + Name;
    }

    /// <summary>
    /// Katalog aller Aktionen für MIDI-Learn und die Belegungsliste. Die Befehle sind dieselben wie in <see cref="Engine.KnownCommands"/>;
    /// was dort steht und hier fehlt, erscheint unter „Weitere Befehle“, damit nichts verloren geht.
    /// </summary>
    public static class MidiActions
    {
        const string Lv = " $DATA2/127";
        static List<MidiAction> _all;
        public static IReadOnlyList<MidiAction> All => _all ?? (_all = Build());

        static string Norm(string c) => Regex.Replace((c ?? "").Trim().ToUpperInvariant(), @"\s+", " ");

        public static MidiAction Find(string command)
        {
            var n = Norm(command);
            return All.FirstOrDefault(a => Norm(a.Command) == n);
        }

        /// <summary>Befehl in Worten; unbekannte Befehle bleiben, wie sie sind.</summary>
        public static string Name(string command)
        {
            var a = Find(command);
            return a == null ? command : a.Display;
        }

        static List<MidiAction> Build()
        {
            var l = new List<MidiAction>();
            void Add(string group, string name, string cmd, bool level = false) => l.Add(new MidiAction { Group = group, Name = name, Command = cmd, Level = level });

            var gp = L.T("Player");
            for (int i = 1; i <= 2; i++)
            {
                var g = i == 1 ? "Player A" : "Player B"; var p = "PLAYER 1-" + i + " ";
                Add(g, L.T("starten / stoppen"), p + "START/STOP");
                Add(g, L.T("starten"), p + "START");
                Add(g, L.T("stoppen"), p + "STOP");
                Add(g, L.T("ausblenden"), p + "FADEOUT");
                Add(g, L.T("Pause / weiter"), p + "PAUSE/RESUME");
                Add(g, L.T("vorhören an / aus"), p + "PFL ON/OFF");
                Add(g, L.T("auswerfen"), p + "EJECT");
                Add(g, L.T("Lautstärke (Regler)"), p + "VOLUME" + Lv, true);
            }

            var pl = L.T("Playlist und Automation");
            Add(pl, L.T("Weiter (nächster Titel)"), "PLAYLIST 1 NEXT");
            Add(pl, L.T("Automation an / aus"), "AUTOMATION 1 ON/OFF");
            Add(pl, L.T("Automation an"), "AUTOMATION 1 ON");
            Add(pl, L.T("Automation aus"), "AUTOMATION 1 OFF");
            Add(pl, L.T("Auto-Weiter an / aus"), "AUTONEXT ON/OFF");
            Add(pl, L.T("Auto-Weiter an"), "AUTONEXT ON");
            Add(pl, L.T("Auto-Weiter aus"), "AUTONEXT OFF");
            Add(pl, L.T("Talkover an / aus"), "TALKOVER ON/OFF");
            Add(pl, L.T("Talkover an"), "TALKOVER ON");
            Add(pl, L.T("Talkover aus"), "TALKOVER OFF");
            Add(pl, L.T("Playlist ausblenden"), "PLAYLIST 1 FADEOUT");
            Add(pl, L.T("Playlist stoppen"), "PLAYLIST 1 STOP");
            Add(pl, L.T("Playlist neu planen"), "PLAYLIST 1 REPLAN");
            Add(pl, L.T("Playlist leeren"), "PLAYLIST 1 CLEAR");
            Add(pl, L.T("Moderation aufnehmen"), "VOICETRACK RECORD");

            var mi = L.T("Mikrofone und Mischpult");
            for (int i = 1; i <= 4; i++)
            {
                Add(mi, L.F("Mikrofon {0} an / aus", i), "MIC " + i + " ON/OFF");
                Add(mi, L.F("Mikrofon {0} an", i), "MIC " + i + " ON");
                Add(mi, L.F("Mikrofon {0} aus", i), "MIC " + i + " OFF");
                Add(mi, L.F("Mikrofon {0} Lautstärke (Regler)", i), "MIC " + i + " VOLUME" + Lv, true);
            }
            Add(mi, L.T("Alle Mikrofone aus"), "MIC ALL OFF");
            Add(mi, L.T("Gäste-Leitung an / aus"), "AUX ON/OFF");
            Add(mi, L.T("Gäste-Leitung Lautstärke (Regler)"), "AUX VOLUME" + Lv, true);
            Add(mi, L.T("Summe Lautstärke (Regler)"), "MASTER VOLUME" + Lv, true);
            Add(mi, L.T("Vorhören Lautstärke (Regler)"), "PFL VOLUME" + Lv, true);
            Add(mi, L.T("Cartwall gesamt Lautstärke (Regler)"), "CARTWALL VOLUME" + Lv, true);
            Add(mi, L.T("Mithören an / aus (Stream läuft weiter)"), "MONITOR ON/OFF");
            Add(mi, L.T("Musik im Kopfhörer leiser an / aus"), "MONITORMUSIC ON/OFF");
            Add(mi, L.T("Musik im Kopfhörer lauter (3 dB)"), "MONITORMUSIC UP");
            Add(mi, L.T("Musik im Kopfhörer leiser (3 dB)"), "MONITORMUSIC DOWN");
            Add(mi, L.T("Musik für den Gast an / aus"), "GUESTMUSIC ON/OFF");

            var cw = L.T("Cartwall");
            Add(cw, L.T("Alle Carts stoppen"), "CARTWALL STOP ALL");
            Add(cw, L.T("Alle Carts ausblenden"), "CARTWALL FADEOUT ALL");
            Add(cw, L.T("Nächste Seite"), "CARTWALL PAGE NEXT");
            Add(cw, L.T("Vorige Seite"), "CARTWALL PAGE PREV");
            for (int i = 1; i <= 12; i++) Add(cw, L.F("Seite {0} wählen", i), "CARTWALL PAGE " + i);
            Add(cw, L.T("Sendung / Vorhören umschalten"), "CARTWALL MODE TOGGLE ON AIR/PFL");
            for (int i = 1; i <= 64; i++)
            {
                var g = L.F("Cart {0}", i);
                Add(g, L.T("starten / stoppen"), "CARTWALL " + i + " START/STOP");
                Add(g, L.T("ausblenden"), "CARTWALL " + i + " FADEOUT");
                Add(g, L.T("Lautstärke (Regler)"), "CARTWALL " + i + " VOLUME" + Lv, true);
            }

            var se = L.T("Sendung");
            Add(se, L.T("Stream an / aus"), "STREAM ON/OFF");
            Add(se, L.T("Aufnahme an / aus"), "RECORD ON/OFF");
            Add(se, L.T("Werbung auslösen"), "ADBREAK");
            Add(se, L.T("Nachrichten als Nächstes"), "NEWS NEXT");
            Add(se, L.T("Nachrichten sofort"), "NEWS NOW");
            Add(se, L.T("Hörerzahl vorlesen"), "LISTENERS");
            Add(se, L.T("Hörer-Überwachung an / aus"), "LISTENERS WATCH ON/OFF");
            Add(se, L.T("APC-Farbmodus an / aus"), "APC COLORMODE ON/OFF");

            // Was der Befehlsvorrat sonst noch kennt, bleibt erreichbar.
            var have = new HashSet<string>(l.Select(a => Norm(a.Command)));
            foreach (var c in Engine.KnownCommands)
                if (have.Add(Norm(c))) l.Add(new MidiAction { Group = L.T("Weitere Befehle"), Name = c, Command = c, Level = c.Contains("$DATA2") });
            return l;
        }
    }
}
