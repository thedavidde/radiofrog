using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Radiofrog.Core
{
    /// <summary>Zustand der laut.fm-Werbepflicht (für Anzeige, Ansage und MIDI-LED).</summary>
    public sealed class AdStatus
    {
        /// <summary>off (nicht live/aus) · done (diese halbe Stunde erledigt) · blocked (15-min-Abstand) · allowed · due (Erinnerung) · urgent (letzte Minuten) · armed (bei laut.fm für den nächsten Titelwechsel vorgemerkt)</summary>
        public string State;
        /// <summary>Sekunden bis zum Ende der aktuellen halben Stunde.</summary>
        public int Remain;
        /// <summary>Sekunden, bis wieder ausgelöst werden darf (15 Minuten nach dem letzten).</summary>
        public int AllowedIn;
        public DateTime? Last;
        public int MissedToday;
    }

    /// <summary>
    /// laut.fm-Werbung bei Live-Sendungen (Rundmail): je halbe Stunde einmal ein Werbe-Trigger
    /// (Titel/Interpret „START_AD_BREAK“, mindestens 1 s), zwischen zwei Triggern mindestens 15 Minuten.
    /// </summary>
    public sealed partial class Engine
    {
        public const string AdTriggerText = "START_AD_BREAK";

        /// <summary>
        /// laut.fm (Rundmail 15.10.2026): Werbe-Trigger ist jeder Titel, der in Titel oder Interpret AD_BREAK, AD_BREAK_BEFORE,
        /// AD_BREAK_AFTER oder START_AD_BREAK enthält – auch mit Text davor/danach, live auch mit Zeitversatz (AD_BREAK+4).
        /// Werbung kommt bei AD_BREAK_AFTER nach dem Titel, sonst davor.
        /// </summary>
        static readonly System.Text.RegularExpressions.Regex AdTokenRx = new System.Text.RegularExpressions.Regex(
            @"(?<![A-Z0-9_])(START_AD_BREAK|AD_BREAK_BEFORE|AD_BREAK_AFTER|AD_BREAK)(\+\d+)?(?![A-Z0-9_])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Trigger-Wort im Titel/Interpret, sonst null.</summary>
        public static string AdTriggerIn(TrackInfo t)
        {
            if (t == null) return null;
            var m = AdTokenRx.Match((t.Title ?? "") + " " + (t.Artist ?? ""));
            return m.Success ? m.Value.ToUpperInvariant() : null;
        }

        /// <summary>
        /// Ein Titel mit Trigger-Wort läuft an: Er IST der Werbe-Trigger. Seine Titelanzeige geht immer an laut.fm –
        /// auch wenn Jingles sonst nicht als Titel gesendet werden –, und die halbe Stunde zählt als erledigt.
        /// </summary>
        void AdFromTrack(TrackInfo t, string token)
        {
            if(!LautfmIntegration.Active(Settings))return;
            var now = Clock();
            var st = AdState();
            if (st.AllowedIn > 0) Say("warn", global::Radiofrog.Core.L.F("„{0}“ im Titel – laut.fm wertet ihn aber erst ab {1:HH:mm} als Werbe-Trigger (15 Minuten Abstand).",token,LastAdTrigger.Value.AddMinutes(15)));
            else
            {
                LastAdTrigger = now;
                _adArmed = false;
                Say("info", token.StartsWith("AD_BREAK_AFTER") ? global::Radiofrog.Core.L.T("Werbe-Trigger im Titel – laut.fm spielt die Werbung nach diesem Titel.") : global::Radiofrog.Core.L.T("Werbe-Trigger im Titel – laut.fm spielt jetzt Werbung."));
            }
            Log.Add(global::Radiofrog.Core.L.T("Werbung"), token + global::Radiofrog.Core.L.T(" (im Titel)"), "", t.Path ?? "");
            foreach (var s in Streams)
            {
                var text = s.FormatMeta(t);
                if (AdTokenRx.IsMatch(text ?? "")) s.SendRawMeta(text);
                else s.SendRawMeta(token + " " + text); // Vorlage ohne den Teil mit dem Trigger-Wort → Wort voranstellen
            }
            Changed();
        }
        public DateTime? LastAdTrigger { get; private set; }
        DateTime? _adRestoreAt;
        int _adMissed;
        DateTime _adSlotChecked;
        /// <summary>Für Tests: feste Uhrzeit.</summary>
        public Func<DateTime> Clock = () => DateTime.Now;

        public bool IsLive => Streams.Any(s => s.Status == "online");

        static DateTime SlotStart(DateTime now) => new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute < 30 ? 0 : 30, 0, now.Kind);

        public AdStatus AdState()
        {
            var now = Clock();
            var slot = SlotStart(now);
            var st = new AdStatus { Last = LastAdTrigger, Remain = (int)Math.Ceiling((slot.AddMinutes(30) - now).TotalSeconds), MissedToday = _adMissed };
            var allowedFrom = LastAdTrigger?.AddMinutes(15) ?? DateTime.MinValue;
            st.AllowedIn = Math.Max(0, (int)Math.Ceiling((allowedFrom - now).TotalSeconds));
            if (!LautfmIntegration.Active(Settings) || !Settings.AdEnabled || (Settings.AdOnlyWhenLive && !IsLive)) st.State = "off";
            else if (LastAdTrigger >= slot) st.State = "done";
            else if (st.AllowedIn > 0) st.State = "blocked";
            else if (_adArmed) st.State = "armed";
            else if (st.Remain <= 180) st.State = "urgent";
            else if (st.Remain <= Settings.AdWarnMinutes * 60) st.State = "due";
            else st.State = "allowed";
            return st;
        }

        bool _adArmed;
        /// <summary>Für Tests: Schnittstellen-Aufrufe abwarten.</summary>
        public Task LastAdCall = Task.CompletedTask;

        IEnumerable<StreamClient> AdStreams => Streams.Where(x => LautfmIntegration.IsEncoder(x.Config) && (x.Status == "online" || !Settings.AdOnlyWhenLive));
        bool UseAdApi => Settings.AdMethod == "auto" || Settings.AdMethod == "api";

        /// <summary>Werbe-Trigger jetzt senden. force = auch innerhalb der 15 Minuten (nur auf ausdrücklichen Wunsch).</summary>
        public bool TriggerAd(bool force = false, TrackInfo restoreTo = null)
        {
            if(!LautfmIntegration.Active(Settings)){Say("info",global::Radiofrog.Core.L.T("laut.fm-Funktionen sind ausgeschaltet oder kein laut.fm-Encoder ist eingerichtet."));return false;}
            var now = Clock();
            var st = AdState();
            if (st.AllowedIn > 0 && !force)
            {
                Say("warn", global::Radiofrog.Core.L.F("Werbe-Trigger noch nicht erlaubt – frühestens um {0:HH:mm} (15 Minuten Abstand).",LastAdTrigger.Value.AddMinutes(15)));
                return false;
            }
            if (!IsLive) Say("warn", global::Radiofrog.Core.L.T("Kein Stream verbunden – der Werbe-Trigger geht nur an laut.fm, wenn du live bist."));
            LastAdTrigger = now;
            _adArmed = false; // ein sofortiger Trigger löscht bei laut.fm den vorgemerkten
            if (!string.IsNullOrWhiteSpace(Settings.AdTriggerFile) && File.Exists(Settings.AdTriggerFile)) Carts.PlayFile(Settings.AdTriggerFile);
            Log.Add(global::Radiofrog.Core.L.T("Werbung"), AdTriggerText, "", Settings.AdTriggerFile ?? "");
            if (UseAdApi)
            {
                var targets = AdStreams.ToList();
                LastAdCall = Task.Run(async () =>
                {
                    var errors = new List<string>();
                    foreach (var s in targets) { var e = await s.AdBreakAsync(false).ConfigureAwait(false); if (e != null) errors.Add(s.Config.Name + ": " + e); }
                    if (errors.Count == 0 && targets.Count > 0) { Say("info", global::Radiofrog.Core.L.T("Werbe-Trigger an laut.fm gesendet – deine Hörer bekommen jetzt Werbung.")); return; }
                    if (Settings.AdMethod == "api") { Say("error", "Werbe-Trigger fehlgeschlagen: " + string.Join("; ", errors)); return; }
                    // Rückfall: Titel „START_AD_BREAK“ (erste Rundmail)
                    Post(() => SendAdMeta(restoreTo));
                    Say("warn", global::Radiofrog.Core.L.T("laut.fm-Werbeschnittstelle nicht erreichbar (") + string.Join("; ", errors) + global::Radiofrog.Core.L.T(") – Werbe-Trigger stattdessen als Titel gesendet."));
                });
            }
            else
            {
                SendAdMeta(restoreTo);
                Say("info", global::Radiofrog.Core.L.T("Werbe-Trigger gesendet – laut.fm spielt jetzt Werbung für deine Hörer."));
            }
            Changed();
            return true;
        }

        void SendAdMeta(TrackInfo restoreTo)
        {
            foreach (var s in Streams) s.SendRawMeta(AdTriggerText);
            _adRestoreAt = Clock().AddSeconds(Math.Max(1.5, Settings.AdTriggerSeconds));
            _adRestoreTrack = restoreTo;
        }

        /// <summary>Werbung bei laut.fm für den nächsten Titelwechsel vormerken (lautcast spielt sie exakt dort ein).</summary>
        public void ArmAd()
        {
            if(!LautfmIntegration.Active(Settings))return;
            if (_adArmed || !UseAdApi) return;
            var targets = AdStreams.ToList();
            if (targets.Count == 0) return;
            _adArmed = true;
            Changed();
            LastAdCall = Task.Run(async () =>
            {
                var errors = new List<string>();
                foreach (var s in targets) { var e = await s.AdBreakAsync(true).ConfigureAwait(false); if (e != null) errors.Add(e); }
                if (errors.Count == 0) { Say("info", global::Radiofrog.Core.L.T("Werbung für den nächsten Titelwechsel vorgemerkt.")); return; }
                // Vormerken nicht möglich → Radiofrog löst beim Titelwechsel selbst aus (Titel „START_AD_BREAK“)
                Post(() => { _adArmed = false; _adArmFailed = true; Changed(); });
            });
        }

        bool _adArmFailed;

        TrackInfo _adRestoreTrack;

        /// <summary>Aktuell laufender Titel (zuletzt gestartet, auf Sendung).</summary>
        TrackInfo CurrentOnAir() => Players.Where(p => p.IsOnAir).OrderByDescending(p => p.StartedAt).FirstOrDefault()?.Track;

        /// <summary>Im Takt: Titel nach dem Trigger zurück, verpasste halbe Stunden zählen, Notfall-Auslösung.</summary>
        void AdTick()
        {
            if(!LautfmIntegration.Active(Settings)){_adRestoreAt=null;_adRestoreTrack=null;_adArmed=false;return;}
            var now = Clock();
            if (_adRestoreAt.HasValue && now >= _adRestoreAt.Value)
            {
                _adRestoreAt = null;
                var t = _adRestoreTrack ?? CurrentOnAir();
                _adRestoreTrack = null;
                foreach (var s in Streams) s.RestoreMeta(t);
            }
            var slot = SlotStart(now);
            bool slotChanged = _adSlotChecked != slot;
            if (slotChanged)
            {
                // neue halbe Stunde: wurde die vorige verpasst?
                var prev = slot.AddMinutes(-30);
                if (_adSlotChecked == prev && Settings.AdEnabled && (IsLive || !Settings.AdOnlyWhenLive) && !(LastAdTrigger >= prev)) { _adMissed++; Say("warn", global::Radiofrog.Core.L.T("In der letzten halben Stunde wurde kein Werbe-Trigger gesendet.")); }
                _adSlotChecked = slot;
            }
            if (Settings.AdAuto && !_adRestoreAt.HasValue)
            {
                var st = AdState();
                // fällig → bei laut.fm für den nächsten Titelwechsel vormerken
                if ((st.State == "due" || st.State == "urgent") && UseAdApi && !_adArmFailed && (IsLive || !Settings.AdOnlyWhenLive)) ArmAd();
                // Notfall: letzte Minute der halben Stunde, noch nichts gelaufen → sofort
                if ((st.State == "urgent" || st.State == "due" || st.State == "allowed" || st.State == "armed") && st.Remain <= 60) TriggerAd();
            }
            if (slotChanged) _adArmFailed = false;
        }

        /// <summary>Nach dem Senden der neuen Titelanzeige: vorgemerkte Werbung ist damit bei laut.fm gelaufen.</summary>
        void AdArmedConsumed(bool metaChanged)
        {
            if (!_adArmed || !metaChanged) return;
            _adArmed = false;
            LastAdTrigger = Clock();
            Log.Add(global::Radiofrog.Core.L.T("Werbung"), AdTriggerText + " (beim Titelwechsel)", "", "");
            Say("info", global::Radiofrog.Core.L.T("Vorgemerkte Werbung läuft jetzt bei laut.fm."));
            Changed();
        }

        /// <summary>Beim Titelstart: Automatik löst aus, wenn die Werbung fällig ist (Titelwechsel = guter Zeitpunkt).</summary>
        bool AdAtTrackChange(TrackInfo next)
        {
            if(!LautfmIntegration.Active(Settings))return false;
            if (AdTriggerIn(next) != null) return false; // der Titel ist selbst der Trigger
            if (!Settings.AdAuto || _adRestoreAt.HasValue || _adArmed) return false;
            var st = AdState();
            if (st.State != "due" && st.State != "urgent") return false;
            return TriggerAd(false, next);
        }

        // ══════════════ laut.fm-Nachrichten ══════════════

        public static readonly string[] NewsNames = { "", global::Radiofrog.Core.L.T("Nachrichten + Wetter"), global::Radiofrog.Core.L.T("Nachrichten"), global::Radiofrog.Core.L.T("Wetter") };
        public string NewsStatus { get; private set; } = "";
        public bool NewsLoading { get; private set; }
        static readonly HttpClient NewsHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        public static string NewsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "nachrichten");
        /// <summary>Für Tests umleitbar.</summary>
        public string NewsBaseUrl = "https://api.radioadmin.laut.fm/news/";

        /// <summary>Aktuelle laut.fm-Nachrichten laden und als Nächstes einplanen (now = sofort starten, laufender Titel blendet aus).</summary>
        public async Task<bool> PlayNewsAsync(int kind, bool now)
        {
            if(!LautfmIntegration.Active(Settings)){Say("info",global::Radiofrog.Core.L.T("laut.fm-Funktionen sind ausgeschaltet oder kein laut.fm-Encoder ist eingerichtet."));return false;}
            if (kind < 1 || kind > 3) kind = 1;
            string station, key;
            lock (Sync) { station = LautfmIntegration.Station(Settings); key = (Settings.LautfmKey ?? "").Trim(); }
            if (station.Length == 0 || key.Length == 0) { Say("warn", global::Radiofrog.Core.L.T("Für die laut.fm-Nachrichten unter Systemsteuerung → laut.fm Station und API-Schlüssel eintragen.")); return false; }
            NewsLoading = true; NewsStatus = global::Radiofrog.Core.L.T("lädt …");
            try
            {
                Directory.CreateDirectory(NewsDir);
                var file = Path.Combine(NewsDir, $"laut.fm {NewsNames[kind]}.mp3");
                var req = new HttpRequestMessage(HttpMethod.Get, NewsBaseUrl + kind);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(station + ":" + key)));
                req.Headers.UserAgent.ParseAdd("Radiofrog-Beta/1.0");
                if (File.Exists(file)) req.Headers.IfModifiedSince = File.GetLastWriteTimeUtc(file);
                DateTime stamp;
                using (var res = await NewsHttp.SendAsync(req).ConfigureAwait(false))
                {
                    if ((int)res.StatusCode == 401 || (int)res.StatusCode == 403) throw new IOException(global::Radiofrog.Core.L.T("laut.fm lehnt ab – Station oder API-Schlüssel prüfen"));
                    if (res.StatusCode == System.Net.HttpStatusCode.NotModified && File.Exists(file)) stamp = File.GetLastWriteTime(file);
                    else
                    {
                        if (!res.IsSuccessStatusCode) throw new IOException(global::Radiofrog.Core.L.T("laut.fm antwortet mit HTTP ") + (int)res.StatusCode);
                        var bytes = await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (bytes.Length < 1000) throw new IOException(global::Radiofrog.Core.L.T("laut.fm hat keine Nachrichten geliefert"));
                        // neue Datei → neuer Name für den Analyse-Cache (Größe/Datum ändern sich ohnehin)
                        var tmp = file + ".tmp";
                        File.WriteAllBytes(tmp, bytes);
                        if (File.Exists(file)) File.Delete(file);
                        File.Move(tmp, file);
                        var mod = res.Content.Headers.LastModified;
                        stamp = mod.HasValue ? mod.Value.LocalDateTime : DateTime.Now;
                        try { File.SetLastWriteTime(file, stamp); } catch { }
                    }
                }
                NewsStatus = "Stand " + stamp.ToString("HH:mm");
                Post(() =>
                {
                    if(!LautfmIntegration.Active(Settings))return;
                    var item = MakeItem(file);
                    item.Track.Title = "laut.fm " + NewsNames[kind];
                    item.Track.Artist = "Stand " + stamp.ToString("HH:mm");
                    item.Track.Type = "news";
                    // als Nächstes: vor den ersten Titel, der noch nicht läuft (ein schon geladener rückt nach)
                    int idx = Playlist.FindIndex(i => i.State == ItemState.Pending || (i.State == ItemState.Loaded && PlayerOf(i)?.Pfl != true));
                    Insert(idx, new[] { item });
                    if (now)
                    {
                        Cue(item.Id);
                        var p = Players.FirstOrDefault(x => x.Item == item);
                        if (p != null) StartPlayer(p, fadeOthers: true);
                    }
                    Say("info", $"{item.Track.Title} ({NewsStatus}) {(now ? global::Radiofrog.Core.L.T("läuft") : global::Radiofrog.Core.L.T("kommt als Nächstes"))}.");
                });
                return true;
            }
            catch (Exception ex)
            {
                NewsStatus = global::Radiofrog.Core.L.T("Fehler");
                Say("error", global::Radiofrog.Core.L.T("Nachrichten: ") + (ex is TaskCanceledException ? global::Radiofrog.Core.L.T("laut.fm antwortet nicht") : ex.Message));
                return false;
            }
            finally { NewsLoading = false; }
        }
    }
}
