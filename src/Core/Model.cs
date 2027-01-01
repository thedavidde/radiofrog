using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Radiofrog.Core
{
    /// <summary>Ein Titel mit Cue-Punkten (Sekunden ab Dateianfang; &lt; 0 = nicht gesetzt).</summary>
    public sealed class TrackInfo
    {
        public string Path;
        public string Title;
        public string Artist;
        public string Album;
        public string Genre;
        public int Year;
        public double Bpm;
        public string Comment;
        public double Duration;
        public string Type = "music";     // music | jingle | ad | voice | news | other
        public double CueIn;              // Startpunkt
        public double Intro = -1;         // Ende des Intros (Ramp) – Countdown für die Moderation
        public double FadeOut = -1;       // hier beginnt das Ausblenden bis CueOut
        public double StartNext = -1;     // hier startet in der Automation der nächste Titel
        public double CueOut = -1;        // Ende
        public double GainDb;
        public bool Analyzed;
        /// <summary>O-Ton-Nummer, wenn der Eintrag nur einen Ausschnitt der Datei spielt (0 = ganze Datei). Solche Cue-Punkte gelten nicht für die Datei.</summary>
        public int Segment;
        /// <summary>Gemessene Lautheit (LUFS) für den Lautheitsausgleich; null = noch nicht gemessen.</summary>
        public double? Lufs;
        /// <summary>Soundpaket: Sender-ID (Stream) → eigene Datei. Alle Dateien sind gleich lang; <see cref="Path"/> ist die Datei fürs Mithören und die Aufnahme. null = normaler Titel.</summary>
        public Dictionary<string, string> Package;

        [JsonIgnore] public bool IsPackage => Package != null && Package.Count > 0;
        [JsonIgnore] public double EffectiveCueOut => CueOut > 0 && CueOut <= Duration + 0.01 ? CueOut : Duration;
        [JsonIgnore] public double EffectiveStartNext => StartNext > 0 && StartNext < EffectiveCueOut ? StartNext : EffectiveCueOut;
        [JsonIgnore] public double PlayLength => Math.Max(0, EffectiveCueOut - CueIn);
        [JsonIgnore] public double AirLength => Math.Max(0, EffectiveStartNext - CueIn);

        public string Display => string.IsNullOrWhiteSpace(Artist) ? (Title ?? FileName) : Artist + " – " + (Title ?? FileName);
        [JsonIgnore] public string FileName => System.IO.Path.GetFileNameWithoutExtension(Path ?? "");

        public TrackInfo Clone() => (TrackInfo)MemberwiseClone();

        public static readonly string[] AudioExtensions = { ".mp3", ".wav", ".m4a", ".aac", ".mp4", ".wma", ".flac", ".aif", ".aiff", ".ogg", ".opus" };
        public static bool IsAudioFile(string p)
        {
            var e = System.IO.Path.GetExtension(p ?? "").ToLowerInvariant();
            return Array.IndexOf(AudioExtensions, e) >= 0;
        }
    }

    public enum ItemState { Pending, Loaded, Playing, Played, Skipped, Error }

    /// <summary>Eintrag in der Playlist.</summary>
    public sealed class PlaylistItem
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12);
        public TrackInfo Track;
        public ItemState State;
        public string Player;          // "A"/"B", solange geladen
        public DateTime? PlayedAt;
        public string Error;
        /// <summary>Automation hält hier an (wie „Stop“-Markierung in MIDI-Belegung).</summary>
        public bool StopAfter;
        /// <summary>Beim Start dieses Titels: Stream trennen / Aufnahme beenden (zum Beispiel am Ende einer vorproduzierten Sendung).</summary>
        public bool EndStream, EndRecording;
        /// <summary>Fester Startzeitpunkt (hh:mm:ss) – optional, nur Anzeige/Warnung.</summary>
        public string FixedTime;
        [JsonIgnore] public string RotationWarning = "", RotationNote = "";
    }

    /// <summary>Eine Taste der Cartwall.</summary>
    public sealed class CartSlot
    {
        public string Path;
        public string Title;
        public string Color;           // #rrggbb oder leer
        public bool Loop;
        public double GainDb;
        /// <summary>Fader der einzelnen Taste (0…1, wie im Mischpult; 1 = 0 dB).</summary>
        public double Volume = 1;
        public double Duration;
        public double? Lufs;
        /// <summary>Beim erneuten Drücken: stop (Standard) | restart (von vorn).</summary>
        public string Retrigger = "stop";
        /// <summary>Ausblenden beim Stopp in Sekunden (0 = sofort).</summary>
        public double StopFade = 0.3;
        public double CueIn;
        public double CueOut = -1;
        [JsonIgnore] public bool IsEmpty => string.IsNullOrEmpty(Path);

        /// <summary>Nur „#rrggbb“ oder leer – alles andere wird verworfen (landet in der Oberfläche in einem style-Attribut).</summary>
        public static string SafeColor(string c) =>
            !string.IsNullOrEmpty(c) && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c : "";

        public void Sanitize()
        {
            Color = SafeColor(Color);
            if (Retrigger != "restart") Retrigger = "stop";
            if (double.IsNaN(StopFade) || StopFade < 0) StopFade = 0; if (StopFade > 30) StopFade = 30;
            if (double.IsNaN(GainDb)) GainDb = 0; GainDb = Math.Max(-60, Math.Min(24, GainDb));
            if (CueIn < 0 || double.IsNaN(CueIn)) CueIn = 0;
            if (double.IsNaN(Volume)) Volume = 1; Volume = Math.Max(0, Math.Min(1, Volume));
        }
    }

    public sealed class CartPage
    {
        public string Name;
        public CartSlot[] Slots = new CartSlot[64];
        public CartPage() { for (int i = 0; i < Slots.Length; i++) Slots[i] = new CartSlot(); }

        /// <summary>Geladene Seite auf genau 64 gültige Tasten bringen.</summary>
        public static List<CartPage> Normalize(List<CartPage> pages)
        {
            if (pages == null) return null;
            pages.RemoveAll(p => p == null);
            foreach (var p in pages)
            {
                var s = new CartSlot[64];
                for (int i = 0; i < 64; i++) { s[i] = p.Slots != null && i < p.Slots.Length && p.Slots[i] != null ? p.Slots[i] : new CartSlot(); s[i].Sanitize(); }
                p.Slots = s;
            }
            if (pages.Count > 12) pages.RemoveRange(12, pages.Count - 12);
            return pages;
        }
    }

    public static class JsonFile
    {
        public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
        };

        /// <summary>Letzter Fehler beim Laden/Speichern (für Meldung und fehler.log).</summary>
        public static string LastError;
        public static event Action<string> Problem;

        /// <summary>
        /// Lädt die Datei. Liegt daneben eine neuere, gültige „.tmp“ (ein früheres Speichern kam nicht bis zum
        /// Umbenennen), wird diese genommen – so gehen keine Einstellungen verloren.
        /// Eine kaputte Datei wird als „.defekt-…“ beiseitegelegt statt überschrieben.
        /// </summary>
        public static T Load<T>(string path) where T : class
        {
            T main = null, tmp = null;
            DateTime mainAt = DateTime.MinValue, tmpAt = DateTime.MinValue;
            if (File.Exists(path))
            {
                try { main = JsonConvert.DeserializeObject<T>(File.ReadAllText(path), Settings); mainAt = File.GetLastWriteTimeUtc(path); }
                catch (Exception ex)
                {
                    Report(global::Radiofrog.Core.L.F("{0} ist beschädigt ({1}) – beiseitegelegt",System.IO.Path.GetFileName(path),ex.Message));
                    try { File.Move(path, path + ".defekt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); } catch { }
                }
            }
            var t = path + ".tmp";
            if (File.Exists(t))
            {
                try { tmp = JsonConvert.DeserializeObject<T>(File.ReadAllText(t), Settings); tmpAt = File.GetLastWriteTimeUtc(t); } catch { tmp = null; }
            }
            if (tmp != null && (main == null || tmpAt > mainAt))
            {
                // neuere Zwischendatei retten
                try { WriteFinal(t, path); } catch { }
                return tmp;
            }
            return main;
        }

        /// <summary>
        /// Sicher speichern: erst „.tmp“ komplett schreiben, dann an die Stelle der alten Datei bringen.
        /// Klappt das Ersetzen nicht (Windows: Datei kurz von Virenscanner/Indexer gesperrt), wird kopiert bzw.
        /// direkt geschrieben – und ein Fehler NICHT mehr verschluckt.
        /// </summary>
        public static void Save(string path, object value)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var json = JsonConvert.SerializeObject(value, Settings);
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
            {
                w.Write(json);
                w.Flush();
                fs.Flush(true);
            }
            try { WriteFinal(tmp, path); }
            catch (Exception ex)
            {
                try { File.WriteAllText(path, json); try { File.Delete(tmp); } catch { } }
                catch (Exception ex2)
                {
                    Report(global::Radiofrog.Core.L.F("{0} konnte nicht gespeichert werden: {1} (vorher: {2})",System.IO.Path.GetFileName(path),ex2.Message,ex.Message));
                    throw;
                }
            }
        }

        static void WriteFinal(string tmp, string path)
        {
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            for (int i = 0; ; i++)
            {
                try { File.Replace(tmp, path, null); return; }
                catch (Exception) when (i < 3) { System.Threading.Thread.Sleep(60); }
                catch (Exception)
                {
                    // Ersetzen geht nicht → überschreiben per Kopie
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                    return;
                }
            }
        }

        static void Report(string text) { LastError = text; try { Problem?.Invoke(text); } catch { } }
    }
}
