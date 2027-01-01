using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Radiofrog.Core
{
    public sealed class InputConfig
    {
        public bool Enabled;
        public string Device = "";          // Geräte-ID (WASAPI)
        public string DeviceName = "";      // nur Anzeige
        /// <summary>Statt eines Mikrofons den Ton eines Wiedergabegeräts mitschneiden (z. B. Gäste über Discord/Teams/Zoom).</summary>
        public bool Loopback;
        public string Name = "";
        public double GainDb;
        public double Fader = 0.85;
        public bool Ducks = true;
        public bool StartOn;
        /// <summary>Rauschfilter: 0 aus, 1 leicht, 2 mittel, 3 stark.</summary>
        public int Denoise;
    }

    public sealed class Settings
    {
        public int Version = 1;

        // ── Audio ──
        public string OutputDevice = "";    // leer = Windows-Standard; "none" = ohne Soundkarte (nur Stream)
        public string CueDevice = "";       // Vorhören (PFL); leer = aus
        public string MonitorDevice = "";   // zweiter Abhörausgang (z. B. Kopfhörer Gast); leer = aus
        public int LatencyMs = 60;
        public bool Limiter = true;
        /// <summary>Summen-Automatik: ganze Sendung weich auf Ziel-Lautheit (wie ein Sendeprozessor).</summary>
        public bool Agc = true;
        public double AgcTargetLufs = -14;
        /// <summary>Wie weit die Summen-Automatik höchstens hoch- oder runterregeln darf (± dB). Klein = natürlicher, große Dynamik bleibt erhalten.</summary>
        public double AgcMaxDb = 4;
        /// <summary>Mikrofon-Automatik: leise Stimmen anheben.</summary>
        public bool MicAgc = true;
        public double MicAgcTargetLufs = -18;
        public double Master = 1;
        public double PflLevel = 0.9;

        public List<InputConfig> Inputs = new List<InputConfig>
        {
            new InputConfig { Name = "Mikro 1", Enabled = true },
            new InputConfig { Name = "Mikro 2" },
            new InputConfig { Name = "Mikro 3" },
            new InputConfig { Name = "Mikro 4" },
            new InputConfig { Name = "Aux / Gäste", Ducks = false, Fader = 0.85 },
        };
        public double InputLatencyMs = 30;
        /// <summary>Eigene Mikrofone im Sendeausgang (Kopfhörer) mithören – aus, weil das wegen der Verzögerung wie ein Echo klingt.</summary>
        public bool MonitorMics;
        /// <summary>Optional (Armins Wunsch): Player und Carts nur im Kopfhörer/Sendeausgang um MonitorMusicDb absenken, Stream und Aufnahme bleiben gleich.</summary>
        public bool MonitorMusicDuck;
        public double MonitorMusicDb = -12;
        /// <summary>Zweiter Abhörausgang als Gast-Feed: Musik nur auf Tastendruck (Befehl GUESTMUSIC ON/OFF), eigene Mikros immer, Gäste-Leitung nie.</summary>
        public bool GuestFeedByKey;

        // ── Talkover ──
        public bool AutoTalkover = true;
        /// <summary>Warnung, wenn ein Mikrofon so lange an ist, während Musik läuft (Sekunden; 0 = keine Warnung).</summary>
        public int MicOpenWarnSeconds = 60;
        public double TalkoverDb = -12;
        public double TalkoverAttack = 0.15;
        public double TalkoverRelease = 0.6;

        // ── Player / Automation ──
        public double FaderA = 1, FaderB = 1, FaderC = 1, FaderCarts = 1;
        /// <summary>Dritter Player (C) neben A und B; wirkt nach einem Neustart.</summary>
        public bool ThirdPlayer;
        public double NextFade = 1.5;       // „Weiter“: aktuellen Titel so lange ausblenden
        public double StopFade = 0;         // Stopp-Taste: 0 = sofort
        public double FadeOutSeconds = 3;   // „Ausblenden“-Taste im Player
        /// <summary>Gespielte Titel in der Playlist behalten (sonst verschwinden sie sofort; das Sendeprotokoll bleibt).</summary>
        public bool KeepPlayedRows;
        public int KeepPlayed = 30;
        /// <summary>Stille-Alarm: läuft Stream oder Aufnahme und ist so lange nichts auf Sendung zu hören, warnt Radiofrog (Sprache/Braille).</summary>
        public bool SilenceAlarm = true;
        public int SilenceSeconds = 15;
        public double SilenceDb = -50;
        /// <summary>Stille-Retter (optional): bei Stille und verbundenem Encoder selbst den nächsten Titel starten – notfalls einen aus dem Musikordner dazulegen.</summary>
        public bool SilenceRescue;
        public int SilenceRescueSeconds = 20;
        public bool AutoFill;
        /// <summary>Immer mit leerer Playlist starten (sonst bleibt sie über Neustart/Update erhalten).</summary>
        public bool StartEmptyPlaylist;
        /// <summary>Papierkorb für entfernte Playlist-Titel; beim Beenden optional leeren.</summary>
        public bool TrashEnabled = true, TrashClearOnExit;
        public string AutoFillFolder = "";
        public bool AutoAnalyze = true;
        /// <summary>Lautheitsausgleich (EBU R128): alle Titel gleich laut.</summary>
        public bool Normalize = true;
        public double TargetLufs = -18;
        public double MaxBoostDb = 6;
        public bool NormalizeCarts = true;
        public double CueInDb = -42;        // Cue-In: erster Pegel über diesem Wert
        public double CueOutDb = -42;       // Cue-Out: letzter Pegel über diesem Wert
        public double StartNextDb = -16;    // „Start Next“: Musik fällt am Ende unter diesen Pegel (RMS)
        public double MaxOverlap = 12;      // höchstens so viele Sekunden vor dem Ende
        public bool AutomationOnStart;

        // ── laut.fm ──
        /// <summary>Stationsname bei laut.fm (für die Nachrichten-API).</summary>
        public string LautfmStation = "";
        public bool LautfmFeaturesEnabled = true;
        /// <summary>API-Schlüssel (wird wie Passwörter verschlüsselt gespeichert).</summary>
        public string LautfmKey = "";
        /// <summary>1 = Nachrichten + Wetter, 2 = nur Nachrichten, 3 = nur Wetter</summary>
        public int NewsKind = 1;
        /// <summary>Werbe-Trigger (START_AD_BREAK): Erinnerung + Knopf.</summary>
        public bool AdEnabled = true;
        /// <summary>Nur erinnern, wenn ein Stream verbunden ist (= live).</summary>
        public bool AdOnlyWhenLive = true;
        /// <summary>Ab so vielen Minuten vor Ende der halben Stunde erinnern.</summary>
        public int AdWarnMinutes = 10;
        /// <summary>Automatisch beim nächsten Titelwechsel auslösen, wenn fällig.</summary>
        public bool AdAuto = true;
        /// <summary>auto = laut.fm-Werbeschnittstelle (/admin/adbreak), bei Fehler Titel „START_AD_BREAK“ · api · meta</summary>
        public string AdMethod = "auto";
        /// <summary>So lange (s) steht „START_AD_BREAK“ im Stream (laut.fm verlangt mindestens 1 s).</summary>
        public double AdTriggerSeconds = 3;
        /// <summary>Optional: Audio, das beim Auslösen über die Cartwall läuft (z. B. Jingle nach der Werbung).</summary>
        public string AdTriggerFile = "";

        // ── Cartwall ──
        public int CartPages = 4;
        public bool CartExclusive;

        // ── Stream / Aufnahme ──
        public List<StreamConfig> Streams = new List<StreamConfig>();
        public RecorderConfig Recorder = new RecorderConfig();
        /// <summary>Hörerstatistik des Icecast-Servers (Abfrage, Ansagen).</summary>
        public ListenerConfig Listeners = new ListenerConfig();

        // ── Fernsteuerung ──
        public MidiConfig Midi = new MidiConfig();
        public Dictionary<string, string> Keys = new Dictionary<string, string>
        {
            ["F1"] = "PLAYER 1-1 START/STOP",
            ["F2"] = "PLAYER 1-2 START/STOP",
            ["F3"] = "PLAYER 1-1 PFL ON/OFF",
            ["F4"] = "PLAYER 1-2 PFL ON/OFF",
            ["F5"] = "AUTOMATION 1 ON/OFF",
            ["F6"] = "TALKOVER ON/OFF",
            ["F7"] = "PLAYER 1-1 FADEOUT",
            ["F8"] = "PLAYER 1-2 FADEOUT",
            ["F9"] = "MIC 1 ON/OFF",
            ["F10"] = "MIC 2 ON/OFF",
            ["F11"] = "MIC 3 ON/OFF",
            ["F12"] = "MIC 4 ON/OFF",
            ["Space"] = "PLAYLIST 1 NEXT",
            ["Escape"] = "CARTWALL FADEOUT ALL",
        };

        // ── Bibliothek / Oberfläche ──
        public List<string> LibraryFolders = new List<string>();
        /// <summary>Eigene Datenbankfelder der Musikdatenbank, durch Komma getrennt (z. B. „Tempo, Anlass“).</summary>
        public string MusicFields = "";
        /// <summary>„Sendung füllen“ nimmt nur diese Genres/Stimmungen (durch Komma getrennt, leer = alle).</summary>
        public string FillGenres = "";
        public string FillMoods = "";
        /// <summary>„Sendung füllen“ überspringt Titel, die in den letzten so vielen Stunden liefen (0 = aus).</summary>
        public int FillRestHours;
        /// <summary>Beim Füllen lange nicht gespielte Titel bevorzugen.</summary>
        public bool FillPreferRested = true;
        public string Theme = "system";     // system | dark | light
        /// <summary>auto = Screenreader erkennen (NVDA, JAWS, Sprachausgabe), on/off = fest. Wirkt nach Neustart.</summary>
        public string ScreenReader = "auto";
        /// <summary>Ansagen für Screenreader: Titelwechsel, Mikros, Stream, Restzeit-Warnungen.</summary>
        public bool Announce = true;
        /// <summary>Einführung beim ersten Start schon gezeigt.</summary>
        public bool TourDone;
        /// <summary>Restzeit ansagen (Sekunden vor Titelende, 0 = aus).</summary>
        public int AnnounceRemain1 = 30, AnnounceRemain2 = 10;
        public bool Compact;
        /// <summary>Einfache Ansicht: nur Playlist, laufender Titel und die wichtigsten Knöpfe; Tab bleibt in der Playlist.</summary>
        public bool SimpleView;
        /// <summary>Anordnung der Hauptbereiche (JSON, siehe PaneLayout); leer = Standard.</summary>
        public string UiLayout = "";
        public bool ShowMixer = true;
        /// <summary>Einzelne Anzeigen rechts im Mischpult (jede lässt sich ausblenden).</summary>
        public bool ShowMixLevel = true, ShowMixStatus = true, ShowMixDuck = true, ShowMixHide = true;
        /// <summary>Spalten der Playlist-Tabelle in Reihenfolge, getrennt durch Komma (Kennungen siehe PlaylistColumns). Leer = Standard.</summary>
        public string PlaylistColumns = "";
        /// <summary>Playlist als mehrspaltige Liste mit Spaltenköpfen (Option); sonst die bisherige Listenansicht.</summary>
        public bool PlaylistMulti = false;
        /// <summary>Großer Intro-Countdown über der Playlist, solange das Intro des laufenden Titels läuft.</summary>
        public bool ShowRamp = true;
        /// <summary>Notizen für die Live-Sendung (Reiter „Notizen“ neben Bibliothek und Protokoll).</summary>
        public bool ShowNotes = true;
        public string NotesText = "";
        /// <summary>Themen für die Sendung (Tage des Tages, aktuelle Nachrichten) automatisch in die Notizen holen, einmal pro Tag.</summary>
        /// <summary>Feed mit den Tagen des Tages; {tag} wird zum Beispiel „22-oktober“.</summary>
        /// <summary>RSS-Feeds für aktuelle Themen, durch Semikolon getrennt.</summary>
        /// <summary>Tablet-Fernbedienung (Webserver im lokalen Netz). Aus, bis du sie einschaltest.</summary>
        public bool RemoteEnabled;
        public int RemotePort = 8787;
        public string RemotePin = "";
        /// <summary>Prüfsummen (SHA-256) der gekoppelten Tablets; die Schlüssel selbst liegen nur auf dem Tablet.</summary>
        public List<string> RemoteTokens = new List<string>();
        /// <summary>Zoom der Oberfläche (1 = 100 %), Strg+Plus/Minus.</summary>
        public double UiScale = 1;
        /// <summary>Ansagen über: auto (NVDA direkt, sonst JAWS, sonst Windows-UIA) | nvda | jaws | uia</summary>
        public string SpeechVia = "auto";
        public string StatusOutputMode = "both";
        /// <summary>Lautstärkeregler an den Cart-Tasten zeigen.</summary>
        public bool CartFaders = true;
        /// <summary>„Sendung füllen“: zuletzt gewählte Werte (Sekunden).</summary>
        public double FillLength = 3600, FillModSeconds = 90;
        public int FillMods = 4;
        public bool FillStops = true;
        public string LastPlaylist = "";
        public string Language = "de";
        public string StationName = "Radiofrog";

        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Radiolist");
        public static string FilePath => Path.Combine(Dir, "settings.json");

        /// <summary>Von der Windows-Schicht gesetzt (DPAPI). Ohne: Klartext (Tests unter Linux).</summary>
        public static Func<string, string> ProtectSecret, UnprotectSecret;
        const string SecretPrefix = "dpapi:";

        public static Settings Load()
        {
            var s = JsonFile.Load<Settings>(FilePath) ?? new Settings { Language=L.Language };
            if (s.Streams == null) s.Streams = new List<StreamConfig>();
            s.Streams.RemoveAll(x => x == null);
            foreach (var st in s.Streams)
                if (st.Password != null && st.Password.StartsWith(SecretPrefix) && UnprotectSecret != null)
                {
                    try { st.Password = UnprotectSecret(st.Password.Substring(SecretPrefix.Length)); }
                    catch { st.Password = ""; } // z. B. Datei von anderem Windows-Konto kopiert
                }
            if (s.Listeners == null) s.Listeners = new ListenerConfig();
            if (s.Listeners.AdminPassword != null && s.Listeners.AdminPassword.StartsWith(SecretPrefix) && UnprotectSecret != null)
            {
                try { s.Listeners.AdminPassword = UnprotectSecret(s.Listeners.AdminPassword.Substring(SecretPrefix.Length)); } catch { s.Listeners.AdminPassword = ""; }
            }
            if (s.LautfmKey != null && s.LautfmKey.StartsWith(SecretPrefix) && UnprotectSecret != null)
            {
                try { s.LautfmKey = UnprotectSecret(s.LautfmKey.Substring(SecretPrefix.Length)); } catch { s.LautfmKey = ""; }
            }
            // Neue Standardtasten (1.0.5: Ausblenden) ergänzen, wenn frei
            // 1.0.13: APC-Fader 3–9 steuern je eine Cart (nur wenn noch die alte Standardbelegung drin ist)
            ApcMini.MigrateFadersToCarts(s.Midi?.Map);
            if (s.Keys != null)
            {
                if (!s.Keys.ContainsKey("F7") && !s.Keys.ContainsValue("PLAYER 1-1 FADEOUT")) s.Keys["F7"] = "PLAYER 1-1 FADEOUT";
                if (!s.Keys.ContainsKey("F8") && !s.Keys.ContainsValue("PLAYER 1-2 FADEOUT")) s.Keys["F8"] = "PLAYER 1-2 FADEOUT";
            }
            s.Repair();
            while (s.Inputs.Count < 5) s.Inputs.Add(new InputConfig { Name = s.Inputs.Count < 4 ? "Mikro " + (s.Inputs.Count + 1) : "Aux / Gäste", Ducks = s.Inputs.Count < 4 });
            if (s.CartPages < 1) s.CartPages = 1;
            if (s.CartPages > 12) s.CartPages = 12;
            return s;
        }

        /// <summary>
        /// Reparatur für Einstellungen aus 2.0.0: Dort hängte die Systemsteuerung Listen an die Standardwerte an
        /// (10 statt 5 Kanäle, doppelte Einträge). Die echten Werte stehen jeweils hinten.
        /// </summary>
        public bool Repair()
        {
            bool changed = false;
            if (Inputs != null && Inputs.Count > 5) { Inputs = Inputs.Skip(Inputs.Count - 5).ToList(); changed = true; }
            foreach (var st in Streams ?? new List<StreamConfig>())
                if (st.MetaSkipTypes != null && st.MetaSkipTypes.Count != st.MetaSkipTypes.Distinct().Count()) { st.MetaSkipTypes = st.MetaSkipTypes.Distinct().ToList(); changed = true; }
            if (LibraryFolders != null && LibraryFolders.Count != LibraryFolders.Distinct().Count()) { LibraryFolders = LibraryFolders.Distinct().ToList(); changed = true; }
            return changed;
        }

        public void Save()
        {
            if (ProtectSecret == null) { JsonFile.Save(FilePath, this); return; }
            // Kopie speichern, damit die laufenden Streams ihr Klartext-Passwort behalten
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(Newtonsoft.Json.JsonConvert.SerializeObject(this, JsonFile.Settings), JsonFile.Settings);
            foreach (var st in copy.Streams)
                if (!string.IsNullOrEmpty(st.Password)) st.Password = SecretPrefix + ProtectSecret(st.Password);
            if (!string.IsNullOrEmpty(copy.LautfmKey)) copy.LautfmKey = SecretPrefix + ProtectSecret(copy.LautfmKey);
            if (copy.Listeners != null && !string.IsNullOrEmpty(copy.Listeners.AdminPassword)) copy.Listeners.AdminPassword = SecretPrefix + ProtectSecret(copy.Listeners.AdminPassword);
            JsonFile.Save(FilePath, copy);
        }
    }
}
