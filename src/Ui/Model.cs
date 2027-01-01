using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Radiofrog.Ui
{
    // ══════════════ Nachrichten der Engine (gleiches Format wie für die Web-Oberfläche) ══════════════

    public sealed class TrackDto
    {
        public string Path, Title, Artist, Album, Type = "music";
        public double Dur, CueIn, Intro, FadeOut, StartNext, CueOut, Len, Air, Gain, Norm;
        public double? Lufs;
        public bool Analyzed;
    }

    public sealed class PlayerTick { public string Name, State, Item, Error; public double Pos, Fader; public bool Pfl, Next; }
    public sealed class CartPlaying { public int I; public double Pos, Len; }
    public sealed class CartsTick { public int Page; public List<CartPlaying> Playing = new List<CartPlaying>(); public string Mode; public double Fader; public List<double> Vols = new List<double>(); }
    public sealed class InputTick { public bool On, Connected, Ducks; public string Status, Name; public double Fader; public int Denoise, OpenSecs; }
    public sealed class MetersTick
    {
        public double[] A = { -90, -90 }, B = { -90, -90 }, C = { -90, -90 }, Carts = { -90, -90 }, Master = { -90, -90 }, Pfl = { -90, -90 };
        public List<double[]> Inputs = new List<double[]>();
        public double Limiter;
    }
    public sealed class StreamTick
    {
        public string Id, Name, Status, Error, Since, Format, Server, Host, Mount, Meta;
        public bool Running, Dropped;
        public int Online, Kbps, Port;
        public long Kb, Bytes;
        public double Buffer;
        public double[] Meter = { -90, -90 };
    }
    public sealed class AgcTick { public bool On; public double Lufs = -70, Gain; }
    public sealed class RecTick { public bool On; public string Since, File, Error; public int Secs; }
    public sealed class AdTick { public string State = "off", Last; public int Remain, AllowedIn, Missed; public bool Enabled, Auto; }
    public sealed class NewsTick { public string Status; public bool Loading, Configured; public int Kind = 1; }
    public sealed class MidiTick { public bool Connected; public string Status = ""; public string ColorMode; public bool ColorScreen; }
    public sealed class LibTick { public int Count; public bool Scanning; public string Status; }

    public sealed class PreviewTick { public double Pos; public bool Active, Paused; public string Path; }
    public sealed class TickDto
    {
        public PreviewTick EditorPreview;
        public string RotationStatus;
        public bool LautfmActive;
        public int RotationConflicts;
        public string Now = "";
        public List<PlayerTick> Players = new List<PlayerTick>();
        public CartsTick Carts = new CartsTick();
        public List<InputTick> Inputs = new List<InputTick>();
        public MetersTick Meters = new MetersTick();
        public AgcTick Agc = new AgcTick();
        public double Master, PflLevel, Duck;
        public string DuckBy = "";
        public int MicWarn;
        public bool Talkover, AutoTalkover, Automation, OnAir, MonitorMute, AutoNext;
        public int Silence;
        public List<StreamTick> Streams = new List<StreamTick>();
        public RecTick Voice = new RecTick();
        public RecTick Rec = new RecTick();
        public Dictionary<string, string> Schedule = new Dictionary<string, string>();
        public int Analyzing;
        public AdTick Ad = new AdTick();
        public NewsTick News = new NewsTick();
        public MidiTick Midi = new MidiTick();
        public LibTick Library = new LibTick();
    }

    public sealed class PlItemDto { public string Id, State, Player, Error, PlayedAt, RotationWarning, RotationNote; public bool StopAfter, EndStream, EndRecording; public TrackDto T; }
    public sealed class FullPlayer { public string Name, Item; public TrackDto T; }
    public sealed class SlotDto { public string Title, Path, Color, Retrigger; public bool Loop; public double Dur, Gain, StopFade = 0.3, Vol = 1, CueIn, CueOut; }
    public sealed class PageDto { public string Name; public List<SlotDto> Slots = new List<SlotDto>(); }
    public sealed class AnnounceCfg { public bool On = true; public int Remain1 = 30, Remain2 = 10; }
    public sealed class FullSettings
    {
        public string Station, Theme;
        public bool ShowMixer = true, ShowRamp = true, ShowNotes = true, Compact, SimpleView, AutoFill, TourDone;
        public string UiLayout = "";
        public string PlaylistColumns = "";
        public bool PlaylistMulti;
        public bool ShowMixLevel = true, ShowMixStatus = true, ShowMixDuck = true, ShowMixHide = true;
        public bool TrashEnabled = true;
        public string NotesText = "";
        public Dictionary<string, string> Keys = new Dictionary<string, string>();
        public List<string> Folders = new List<string>();
        public AnnounceCfg Announce = new AnnounceCfg();
    }
    public sealed class LogDto { public string Time, Kind, Title, Artist; }
    public sealed class FullDto
    {
        public int Rev;
        public List<PlItemDto> Playlist = new List<PlItemDto>();
        public List<FullPlayer> Players = new List<FullPlayer>();
        public List<PageDto> CartPages = new List<PageDto>();
        public FullSettings Settings = new FullSettings();
        public List<LogDto> Log = new List<LogDto>();
    }

    public sealed class DeviceDto { public string Id, Name; public bool IsDefault; }
    public sealed class SettingsPayload
    {
        public Core.Settings Settings;
        public List<DeviceDto> Outputs = new List<DeviceDto>(), Captures = new List<DeviceDto>();
        public List<string> MidiIn = new List<string>(), MidiOut = new List<string>(), Commands = new List<string>();
        public string Version = "", Arch = "";
        public PathsDto Paths = new PathsDto();
        public sealed class PathsDto { public string Data, Log; }
    }

    // ══════════════ Anzeige-Hilfen ══════════════

    public static class Fmt
    {
        public static readonly Dictionary<string, string> Types = new Dictionary<string, string>
        {
            ["music"] = global::Radiofrog.Core.L.T("Musik"), ["jingle"] = "Jingle", ["ad"] = global::Radiofrog.Core.L.T("Werbung"), ["news"] = global::Radiofrog.Core.L.T("Nachrichten"), ["voice"] = global::Radiofrog.Core.L.T("Wort"), ["other"] = global::Radiofrog.Core.L.T("Sonstiges"),
        };
        public static string Type(string t) => t != null && Types.TryGetValue(t, out var v) ? v : t ?? "";

        /// <summary>m:ss (über 1 h: h:mm:ss)</summary>
        public static string Time(double sec, bool round = true)
        {
            var s = (long)Math.Max(0, round ? Math.Round(sec) : Math.Floor(sec));
            long h = s / 3600, m = s % 3600 / 60, x = s % 60;
            return h > 0 ? $"{h}:{m:00}:{x:00}" : $"{m}:{x:00}";
        }

        /// <summary>m:ss.z (Zehntel) – für Countdowns</summary>
        public static string Long(double sec)
        {
            sec = Math.Max(0, sec);
            var m = (long)Math.Floor(sec / 60); var s = (long)Math.Floor(sec % 60); var z = (long)Math.Floor(sec * 10 % 10);
            return $"{m}:{s:00}.{z}";
        }

        /// <summary>m:ss.mmm (Millisekunden) – für den Cue-Editor</summary>
        public static string Ms(double sec)
        {
            var ms = (long)Math.Round(Math.Max(0, sec) * 1000);
            return $"{ms / 60000}:{ms / 1000 % 60:00}.{ms % 1000:000}";
        }

        /// <summary>Sprechbar: „3 Minuten 1 Sekunde“ (Screenreader lesen „3:01“ oft als Uhrzeit).</summary>
        public static string Say(double sec)
        {
            var t = (long)Math.Max(0, Math.Round(sec));
            long m = t / 60, s = t % 60;
            var parts = new List<string>();
            if (m > 0) parts.Add(m == 1 ? global::Radiofrog.Core.L.T("1 Minute") : m + global::Radiofrog.Core.L.T(" Minuten"));
            if (s > 0 || m == 0) parts.Add(s == 1 ? global::Radiofrog.Core.L.T("1 Sekunde") : s + global::Radiofrog.Core.L.T(" Sekunden"));
            return string.Join(" ", parts);
        }

        /// <summary>Fader-Stellung (0–1) als dB-Text wie am Mischpult.</summary>
        public static string FaderDb(double v)
        {
            if (v <= 0.005) return "−∞";
            var db = -60 * Math.Pow(1 - v, 1.5);
            return db > -0.05 ? "0 dB" : db.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")).Replace("-", "−") + " dB";
        }
        public static string FaderSay(double v) => v <= 0.005 ? global::Radiofrog.Core.L.T("stumm") : FaderDb(v).Replace("−", "minus ");

        public static string Num(double v, string f = "0.#") => v.ToString(f, CultureInfo.GetCultureInfo("de-DE")).Replace("-", "−");

        public static string Who(TrackDto t) => t == null ? global::Radiofrog.Core.L.T("kein Titel") : string.IsNullOrEmpty(t.Artist) ? t.Title : global::Radiofrog.Core.L.F("{0} von {1}",t.Title,t.Artist);

        public static string State(string s)
        {
            switch (s)
            {
                case "empty": return global::Radiofrog.Core.L.T("Leer");
                case "loaded": return global::Radiofrog.Core.L.T("Bereit");
                case "playing": return global::Radiofrog.Core.L.T("Läuft");
                case "paused": return "Pause";
                case "stopping": return global::Radiofrog.Core.L.T("Blendet aus");
                case "ended": return global::Radiofrog.Core.L.T("Ende");
                case "error": return global::Radiofrog.Core.L.T("Fehler");
                default: return s ?? "";
            }
        }

        public static TimeSpan? ParseClock(string hhmmss)
        {
            return TimeSpan.TryParseExact(hhmmss ?? "", @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var t) ? t : (TimeSpan?)null;
        }

        /// <summary>„3:41.5“, „221,5“ oder „1:02:03“ › Sekunden. Leer › null, ungültig › NaN.</summary>
        public static double? ParseTime(string v)
        {
            v = (v ?? "").Trim().Replace(',', '.');
            if (v.Length == 0) return null;
            var parts = v.Split(':');
            double total = 0;
            foreach (var p in parts)
            {
                if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || x < 0) return double.NaN;
                total = total * 60 + x;
            }
            return total;
        }
    }

    public abstract class Notify : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            return true;
        }
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Eine Zeile der Playlist. Wird bei Änderungen nur aktualisiert, nicht neu angelegt – Auswahl und Fokus bleiben stehen.</summary>
    public sealed class PlaylistRow : Notify
    {
        public string Id { get; set; }
        int _num; public int Num { get => _num; set { if (Set(ref _num, value)) Raise(nameof(Speak)); } }
        string _state = ""; public string State { get => _state; set { if (Set(ref _state, value)) { Raise(nameof(Speak)); Raise(nameof(Mark)); Raise(nameof(Dim)); Raise(nameof(StatusText)); } } }
        string _player; public string Player { get => _player; set { if (Set(ref _player, value)) { Raise(nameof(Speak)); Raise(nameof(Mark)); Raise(nameof(StatusText)); } } }
        string _title = ""; public string Title { get => _title; set { if (Set(ref _title, value)) Raise(nameof(Speak)); } }
        string _artist = ""; public string Artist { get => _artist; set { if (Set(ref _artist, value)) Raise(nameof(Speak)); } }
        string _album = ""; public string Album { get => _album; set { if (Set(ref _album, value ?? "")) Raise(nameof(Speak)); } }
        string _type = "music"; public string Type { get => _type; set { if (Set(ref _type, value)) { Raise(nameof(TypeLabel)); Raise(nameof(Speak)); Raise(nameof(ShowType)); } } }
        double _len; public double Len { get => _len; set { if (Set(ref _len, value)) { Raise(nameof(LenText)); Raise(nameof(Speak)); } } }
        string _time = ""; public string Time { get => _time; set => Set(ref _time, value); }
        string _sched = ""; public string Sched { get => _sched; set { if (Set(ref _sched, value)) Raise(nameof(Help)); } }
        bool _stopAfter; public bool StopAfter { get => _stopAfter; set { if (Set(ref _stopAfter, value)) { Raise(nameof(Speak)); Raise(nameof(FlagsText)); } } }
        bool _endStream, _endRecording;
        public bool EndStream { get => _endStream; set { if (Set(ref _endStream, value)) { Raise(nameof(FlagsText)); Raise(nameof(Speak)); Raise(nameof(HasActions)); Raise(nameof(ActionsText)); } } }
        public bool EndRecording { get => _endRecording; set { if (Set(ref _endRecording, value)) { Raise(nameof(FlagsText)); Raise(nameof(Speak)); Raise(nameof(HasActions)); Raise(nameof(ActionsText)); } } }
        public bool HasActions => _endStream || _endRecording;
        public string ActionsText => (_endStream && _endRecording ? global::Radiofrog.Core.L.T("STREAM + AUFNAHME AUS") : _endStream ? global::Radiofrog.Core.L.T("STREAM AUS") : _endRecording ? global::Radiofrog.Core.L.T("AUFNAHME AUS") : "");
        string _error; public string Error { get => _error; set { if (Set(ref _error, value)) { Raise(nameof(Speak)); Raise(nameof(Mark)); Raise(nameof(StatusText)); } } }
        string _path = ""; public string Path { get => _path; set { if (Set(ref _path, value)) Raise(nameof(Help)); } }
        string _rotationWarning="", _rotationNote="";
        public string RotationWarning { get=>_rotationWarning; set { if(Set(ref _rotationWarning,value??"")) { Raise(nameof(WarnText)); Raise(nameof(Conflict)); Raise(nameof(Speak)); Raise(nameof(Help)); } } }
        public string RotationNote { get=>_rotationNote; set { if(Set(ref _rotationNote,value??"")) { Raise(nameof(WarnText)); Raise(nameof(HasRotationNote)); Raise(nameof(Speak)); Raise(nameof(Help)); } } }
        public bool Conflict => RotationWarning.Length>0;
        public bool HasRotationNote => RotationNote.Length>0;
        public PlItemDto Item { get; set; }

        /// <summary>Für die Spalte „Status“: Zustand in Worten (offen, geladen, läuft, gespielt …).</summary>
        public string StatusText
        {
            get
            {
                switch (State)
                {
                    case "loaded": return global::Radiofrog.Core.L.T("geladen auf Player ") + Player;
                    case "playing": return global::Radiofrog.Core.L.T("läuft");
                    case "played": return global::Radiofrog.Core.L.T("gespielt");
                    case "skipped": return global::Radiofrog.Core.L.T("übersprungen");
                    case "error": return global::Radiofrog.Core.L.T("Fehler");
                    default: return global::Radiofrog.Core.L.T("offen");
                }
            }
        }
        /// <summary>Für die Spalte „Markierungen“: Stopp, Stream trennen, Aufnahme beenden.</summary>
        public string FlagsText
        {
            get
            {
                var l = new List<string>();
                if (_stopAfter) l.Add(global::Radiofrog.Core.L.T("Stopp danach"));
                if (_endStream) l.Add(global::Radiofrog.Core.L.T("trennt Stream"));
                if (_endRecording) l.Add(global::Radiofrog.Core.L.T("beendet Aufnahme"));
                return string.Join(", ", l);
            }
        }
        /// <summary>Für die Spalte „Warnung“: laut.fm-Warnung und Hinweis zur unvollständigen Prüfung.</summary>
        public string WarnText => string.Join(" · ", new[] { RotationWarning, string.IsNullOrEmpty(RotationNote) ? "" : global::Radiofrog.Core.L.T("Prüfung unvollständig: ") + RotationNote }.Where(x => !string.IsNullOrEmpty(x)));
        public string TypeLabel => Fmt.Type(Type);
        public bool ShowType => Type != "music";
        public string LenText => Fmt.Time(Len);
        public string Mark => State == "playing" ? "»" : Player ?? (State == "error" ? "!" : "");
        public bool Dim => State == "played" || State == "skipped";
        public string Help => (Sched.Length > 0 && !Dim ? global::Radiofrog.Core.L.T("Geplant ") + Sched + ". " : "") + Path + (Conflict ? global::Radiofrog.Core.L.T(" Warnung: ") + RotationWarning : "") + (HasRotationNote ? global::Radiofrog.Core.L.T(" Prüfung unvollständig: ") + RotationNote : "");

        /// <summary>Spalten, aus denen der vorgelesene Name besteht (Reihenfolge wie in der Liste). Die Startzeit fehlt bewusst: sie ändert sich laufend und würde den Eintrag dauernd neu vorlesen lassen.</summary>
        public static IReadOnlyList<string> Spoken = null; // null = bisherige Listenansicht
        public void RefreshSpeak() => Raise(nameof(Speak));

        /// <summary>Name für Screenreader: die gewählten Spalten in der gewählten Reihenfolge, leere werden übersprungen.</summary>
        public string Speak
        {
            get
            {
                if (Spoken == null) return ClassicSpeak;
                var parts = new List<string>();
                void Add(string t) { if (!string.IsNullOrEmpty(t)) parts.Add(t); }
                foreach (var id in Spoken)
                {
                    switch (id)
                    {
                        case "num": Add(Num + "."); break;
                        case "title": Add(Title); break;
                        case "artist": if (!string.IsNullOrEmpty(Artist)) Add(global::Radiofrog.Core.L.T("von ") + Artist); break;
                        case "album": if (!string.IsNullOrEmpty(Album)) Add(global::Radiofrog.Core.L.T("Album ") + Album); break;
                        case "type": Add(TypeLabel); break;
                        case "len": Add(Fmt.Say(Len)); break;
                        case "status": Add(StatusText); break;
                        case "flags": Add(FlagsText); break;
                        case "warning": if (Conflict) Add(global::Radiofrog.Core.L.T("laut.fm-Warnung: ") + RotationWarning); if (HasRotationNote) Add(global::Radiofrog.Core.L.T("Prüfung unvollständig: ") + RotationNote); break;
                        case "path": Add(Path); break;
                    }
                }
                if (!Spoken.Contains("status") && State == "error") Add(global::Radiofrog.Core.L.T("Fehler"));
                if (!string.IsNullOrEmpty(Error)) Add(Error);
                if (parts.Count == 0) Add(Title);
                return string.Join(", ", parts);
            }
        }
        /// <summary>Bisheriger Name der Zeile in der Listenansicht (ohne die laufend wechselnde Startzeit, sonst würde der Eintrag dauernd neu vorgelesen).</summary>
        string ClassicSpeak
        {
            get
            {
                var parts = new List<string> { $"{Num}. {Title}" };
                if (!string.IsNullOrEmpty(Artist)) parts.Add(global::Radiofrog.Core.L.T("von ") + Artist);
                if (Type != "music") parts.Add(TypeLabel);
                parts.Add(Fmt.Say(Len));
                switch (State)
                {
                    case "loaded": parts.Add(global::Radiofrog.Core.L.T("geladen auf Player ") + Player); break;
                    case "playing": parts.Add(global::Radiofrog.Core.L.T("läuft")); break;
                    case "played": parts.Add(global::Radiofrog.Core.L.T("gespielt")); break;
                    case "skipped": parts.Add(global::Radiofrog.Core.L.T("übersprungen")); break;
                    case "error": parts.Add(global::Radiofrog.Core.L.T("Fehler")); break;
                }
                if (StopAfter) parts.Add(global::Radiofrog.Core.L.T("Automation hält danach an"));
                if (EndStream) parts.Add(global::Radiofrog.Core.L.T("trennt beim Start den Stream"));
                if (EndRecording) parts.Add(global::Radiofrog.Core.L.T("beendet beim Start die Aufnahme"));
                if (!string.IsNullOrEmpty(Error)) parts.Add(Error);
                if(Conflict) parts.Add(global::Radiofrog.Core.L.T("laut.fm-Warnung: ")+RotationWarning);
                if(HasRotationNote) parts.Add(global::Radiofrog.Core.L.T("Prüfung unvollständig: ")+RotationNote);
                return string.Join(", ", parts);
            }
        }
        public override string ToString() => Speak;
    }

    public sealed class LibRow
    {
        public string Path { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Type { get; set; } = "music";
        public double Dur { get; set; }
        public bool IsDir { get; set; }
        public bool IsUp { get; set; }
        public string DurText => IsDir ? "" : Fmt.Time(Dur);
        public string Sub => IsDir ? "" : (Artist ?? "") + (Type != "music" && !string.IsNullOrEmpty(Type) ? (string.IsNullOrEmpty(Artist) ? "" : " · ") + Fmt.Type(Type) : "");
        public string Icon => IsUp ? "‹" : IsDir ? "›" : "";
        public string Speak => IsUp ? global::Radiofrog.Core.L.T("Eine Ebene höher") : IsDir ? global::Radiofrog.Core.L.T("Ordner ") + Title
            : (Title ?? "") + (string.IsNullOrEmpty(Artist) ? "" : global::Radiofrog.Core.L.T(" von ") + Artist) + (Dur > 0 ? ", " + Fmt.Say(Dur) : "") + (Type != "music" && !string.IsNullOrEmpty(Type) ? ", " + Fmt.Type(Type) : "");
        public override string ToString() => Speak;
    }

    public sealed class LogRow
    {
        public string Time { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
        public string Speak => $"{Time}, {Kind}, {Text}";
        public override string ToString() => Speak;
    }

    public sealed class PageRow
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public override string ToString() => Name;
    }
}
