using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Radiofrog.Core
{
    public sealed class LibraryEntry
    {
        public string Path;
        public string Title;
        public string Artist;
        public double Duration;
        public string Type;
        public long Modified;
        /// <summary>Titel UND Interpret stehen in den Tags (nicht aus dem Dateinamen geraten). null = alter Index, Tags neu lesen.</summary>
        public bool? Tagged;

        // ── Musikdatenbank ──
        public string Album;
        public string Genre;
        public int Year;
        public double Bpm;
        public string Comment;
        /// <summary>Nur in der Datenbank (nicht in der Datei): Stimmung, Bewertung 0–5, eigene Felder, Spielzähler.</summary>
        public string Mood;
        public int Rating;
        public Dictionary<string, string> Custom;
        public int Plays;
        /// <summary>Zuletzt gespielt (UTC-Ticks), 0 = nie.</summary>
        public long LastPlayed;
        /// <summary>Online ergänzt (nur in der Datenbank, die Datei bleibt unverändert): Jahr/Genre, wenn die Tags sie nicht haben. OnTried = schon nachgeschlagen.</summary>
        public int OnYear;
        public string OnGenre;
        public bool OnTried;
        /// <summary>Quellenversion des Nachschlagens (für ältere Bibliotheksdateien).</summary>
        public int OnTriedV;
        public int EffYear() => Year > 0 ? Year : OnYear;
        public string EffGenre() => !string.IsNullOrWhiteSpace(Genre) ? Genre.Trim() : (OnGenre ?? "");
        /// <summary>Version der gelesenen Felder; ältere Indexe werden einmal neu gelesen.</summary>
        public int Ver;
    }

    /// <summary>Suchanfrage an die Musikdatenbank: Freitext plus Filter und Sortierung.</summary>
    public sealed class LibraryQuery
    {
        public string Text = "";
        public string Type = "";
        public string Genre = "";
        public string Mood = "";
        public int YearFrom, YearTo;
        /// <summary>Nur Titel, die seit so vielen Tagen nicht gespielt wurden (nie gespielte zählen mit). 0 = egal.</summary>
        public int NotPlayedDays;
        public bool NeverPlayed;
        public int MinRating;
        /// <summary>artist | title | album | genre | year | bpm | duration | plays | last | rating</summary>
        public string Sort = "artist";
        public bool Desc;
    }

    /// <summary>Musikarchiv: Ordner einlesen (Tags per TagLib), durchsuchen. Index wird zwischengespeichert.</summary>
    public sealed class Library
    {
        List<LibraryEntry> _entries = new List<LibraryEntry>();
        readonly object _lock = new object();
        Thread _scan;
        public string Status { get; private set; } = "";
        public bool Scanning => _scan != null;
        public int Count { get { lock (_lock) return _entries.Count; } }
        public event Action Updated;
        public const int EntryVersion = 2;
        /// <summary>Wo der Index liegt (Tests nehmen einen eigenen Pfad).</summary>
        public string IndexPath = IndexFile;
        public static string IndexFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "bibliothek.json");

        public void LoadIndex()
        {
            var l = JsonFile.Load<List<LibraryEntry>>(IndexPath);
            if (l != null) lock (_lock) _entries = l;
        }

        /// <summary>Nur für Tests: Einträge direkt setzen.</summary>
        public void ReplaceForTest(List<LibraryEntry> entries) { lock (_lock) _entries = entries; }

        /// <summary>Index speichern (ohne Fehlermeldung, wenn der Ordner gesperrt ist).</summary>
        public void Save()
        {
            List<LibraryEntry> copy;
            lock (_lock) copy = _entries.ToList();
            try { JsonFile.Save(IndexPath, copy); } catch { }
        }

        Timer _saveTimer;
        void SaveSoon()
        {
            lock (_lock)
            {
                if (_saveTimer != null) return;
                _saveTimer = new Timer(_ => { lock (_lock) { _saveTimer?.Dispose(); _saveTimer = null; } Save(); }, null, 5000, Timeout.Infinite);
            }
        }

        static void CopyOwn(LibraryEntry from, LibraryEntry to)
        {
            to.OnYear = from.OnYear; to.OnGenre = from.OnGenre; to.OnTried = from.OnTried; to.OnTriedV = from.OnTriedV; to.Mood = from.Mood; to.Rating = from.Rating; to.Custom = from.Custom; to.Plays = from.Plays; to.LastPlayed = from.LastPlayed;
        }

        public LibraryEntry Get(string path)
        {
            lock (_lock) return _entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Online gefundene Angaben speichern (Datei bleibt unverändert).</summary>
        public void SetOnline(string path, int year, string genre)
        {
            lock (_lock)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                if (e == null) return;
                e.OnTried = true; e.OnTriedV = 2;
                if (year > 0 && year < 3000) e.OnYear = year;
                if (!string.IsNullOrWhiteSpace(genre)) e.OnGenre = genre.Trim();
            }
            SaveSoon();
        }

        /// <summary>Ein Titel wurde gesendet: Zähler hoch, „zuletzt gespielt“ setzen.</summary>
        public void RecordPlay(string path, DateTime? whenUtc = null)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (_lock)
            {
                var e = _entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                if (e == null) return;
                e.Plays++; e.LastPlayed = (whenUtc ?? DateTime.UtcNow).Ticks;
            }
            SaveSoon();
        }

        /// <summary>Verschiedene Werte eines Feldes (Genre, Stimmung) für Auswahllisten, alphabetisch.</summary>
        public List<string> Values(Func<LibraryEntry, string> pick)
        {
            lock (_lock) return _entries.Select(pick).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static bool Passes(LibraryEntry e, LibraryQuery q, DateTime nowUtc)
        {
            if (!string.IsNullOrEmpty(q.Type) && !string.Equals(e.Type ?? "music", q.Type, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(q.Genre) && !string.Equals(e.Genre ?? "", q.Genre, StringComparison.CurrentCultureIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(q.Mood) && !string.Equals(e.Mood ?? "", q.Mood, StringComparison.CurrentCultureIgnoreCase)) return false;
            if (q.YearFrom > 0 && (e.Year <= 0 || e.Year < q.YearFrom)) return false;
            if (q.YearTo > 0 && (e.Year <= 0 || e.Year > q.YearTo)) return false;
            if (q.MinRating > 0 && e.Rating < q.MinRating) return false;
            if (q.NeverPlayed && e.Plays > 0) return false;
            if (q.NotPlayedDays > 0 && e.LastPlayed > 0 && (nowUtc - new DateTime(e.LastPlayed, DateTimeKind.Utc)).TotalDays < q.NotPlayedDays) return false;
            return true;
        }

        /// <summary>Freitext über alle Felder plus Filter, sortiert.</summary>
        public List<LibraryEntry> Query(LibraryQuery q, int limit = 500)
        {
            q = q ?? new LibraryQuery();
            var words = (q.Text ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var now = DateTime.UtcNow;
            List<LibraryEntry> r;
            lock (_lock) r = _entries.Where(e => Passes(e, q, now) && (words.Length == 0 || Matches(e, words))).ToList();
            return Sort(r, q.Sort, q.Desc).Take(limit).ToList();
        }

        public static IEnumerable<LibraryEntry> Sort(IEnumerable<LibraryEntry> r, string sort, bool desc)
        {
            var cmp = StringComparer.CurrentCultureIgnoreCase;
            IOrderedEnumerable<LibraryEntry> o;
            switch (sort)
            {
                case "title": o = Ord(r, e => e.Title ?? "", cmp, desc); break;
                case "album": o = Ord(r, e => e.Album ?? "", cmp, desc); break;
                case "genre": o = Ord(r, e => e.Genre ?? "", cmp, desc); break;
                case "year": o = Ord(r, e => e.Year, Comparer<int>.Default, desc); break;
                case "bpm": o = Ord(r, e => e.Bpm, Comparer<double>.Default, desc); break;
                case "duration": o = Ord(r, e => e.Duration, Comparer<double>.Default, desc); break;
                case "plays": o = Ord(r, e => e.Plays, Comparer<int>.Default, desc); break;
                case "last": o = Ord(r, e => e.LastPlayed, Comparer<long>.Default, desc); break;
                case "rating": o = Ord(r, e => e.Rating, Comparer<int>.Default, desc); break;
                default: o = Ord(r, e => e.Artist ?? "", cmp, desc); break;
            }
            return o.ThenBy(e => e.Artist ?? "", cmp).ThenBy(e => e.Title ?? "", cmp);
        }
        static IOrderedEnumerable<LibraryEntry> Ord<K>(IEnumerable<LibraryEntry> r, Func<LibraryEntry, K> key, IComparer<K> c, bool desc) => desc ? r.OrderByDescending(key, c) : r.OrderBy(key, c);

        /// <summary>Angaben ändern. Schlüssel: title, artist, album, genre, year, bpm, comment (auch in die Datei), mood, rating, „c:Name“ (nur Datenbank). Es wird nur geändert, was im Patch steht.</summary>
        public EditResult Edit(IEnumerable<string> paths, IDictionary<string, string> patch, bool writeTags)
        {
            var res = new EditResult();
            var tagKeys = new[] { "title", "artist", "album", "genre", "year", "bpm", "comment" };
            foreach (var path in paths)
            {
                LibraryEntry e;
                lock (_lock) e = _entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                if (e == null) { res.Errors.Add(path + ": " + global::Radiofrog.Core.L.T("nicht in der Bibliothek")); continue; }
                lock (_lock)
                {
                    foreach (var kv in patch)
                    {
                        var v = (kv.Value ?? "").Trim();
                        switch (kv.Key)
                        {
                            case "title": e.Title = v; break;
                            case "artist": e.Artist = v; break;
                            case "album": e.Album = v; break;
                            case "genre": e.Genre = v; break;
                            case "comment": e.Comment = v; break;
                            case "year": e.Year = int.TryParse(v, out var y) && y > 0 && y < 3000 ? y : 0; break;
                            case "bpm": e.Bpm = double.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b) && b > 0 ? Math.Round(b) : 0; break;
                            case "mood": e.Mood = v; break;
                            case "rating": e.Rating = int.TryParse(v, out var rt) ? Math.Max(0, Math.Min(5, rt)) : 0; break;
                            default:
                                if (kv.Key.StartsWith("c:"))
                                {
                                    var name = kv.Key.Substring(2);
                                    if (e.Custom == null) e.Custom = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
                                    if (v.Length == 0) e.Custom.Remove(name); else e.Custom[name] = v;
                                    if (e.Custom.Count == 0) e.Custom = null;
                                }
                                break;
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(e.Title) && !string.IsNullOrWhiteSpace(e.Artist)) e.Tagged = e.Tagged == true || writeTags;
                }
                res.Changed++;
                if (writeTags && patch.Keys.Any(k => tagKeys.Contains(k)))
                {
                    try { WriteTags(e, patch.Keys); lock (_lock) { e.Modified = File.GetLastWriteTimeUtc(e.Path).Ticks; } }
                    catch (Exception ex) { res.Errors.Add(System.IO.Path.GetFileName(path) + ": " + FriendlyError(ex)); }
                }
            }
            Save();
            Updated?.Invoke();
            return res;
        }

        public sealed class EditResult { public int Changed; public List<string> Errors = new List<string>(); }

        static void WriteTags(LibraryEntry e, IEnumerable<string> keys)
        {
            var ks = new HashSet<string>(keys);
            using (var f = TagLib.File.Create(e.Path))
            {
                if (ks.Contains("title")) f.Tag.Title = string.IsNullOrEmpty(e.Title) ? null : e.Title;
                if (ks.Contains("artist")) f.Tag.Performers = string.IsNullOrEmpty(e.Artist) ? new string[0] : new[] { e.Artist };
                if (ks.Contains("album")) f.Tag.Album = string.IsNullOrEmpty(e.Album) ? null : e.Album;
                if (ks.Contains("genre")) f.Tag.Genres = string.IsNullOrEmpty(e.Genre) ? new string[0] : new[] { e.Genre };
                if (ks.Contains("year")) f.Tag.Year = (uint)Math.Max(0, e.Year);
                if (ks.Contains("bpm")) f.Tag.BeatsPerMinute = (uint)Math.Max(0, e.Bpm);
                if (ks.Contains("comment")) f.Tag.Comment = string.IsNullOrEmpty(e.Comment) ? null : e.Comment;
                f.Save();
            }
        }

        public void Rescan(IList<string> folders)
        {
            if (_scan != null) return;
            var list = folders.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
            _scan = new Thread(() => Scan(list)) { IsBackground = true, Name = global::Radiofrog.Core.L.T("Radiofrog-Bibliothek"), Priority = ThreadPriority.BelowNormal };
            _scan.Start();
        }

        void Scan(List<string> folders)
        {
            try
            {
                Dictionary<string, LibraryEntry> old;
                lock (_lock) old = _entries.GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var result = new List<LibraryEntry>();
                int n = 0;
                foreach (var folder in folders)
                {
                    if (!Directory.Exists(folder)) { Status = global::Radiofrog.Core.L.T("Ordner fehlt: ") + folder; continue; }
                    foreach (var f in SafeEnumerate(folder))
                    {
                        if (!TrackInfo.IsAudioFile(f)) continue;
                        long mod = 0;
                        try { mod = File.GetLastWriteTimeUtc(f).Ticks; } catch { }
                        if (old.TryGetValue(f, out var e) && e.Modified == mod && e.Tagged.HasValue && e.Ver >= EntryVersion) { e.Type = GuessType(f); result.Add(e); }
                        else
                        {
                            var t = ReadTags(f, out var tagged);
                            var ne = new LibraryEntry { Path = f, Title = t.Title, Artist = t.Artist, Album = t.Album, Genre = t.Genre, Year = t.Year, Bpm = t.Bpm, Comment = t.Comment, Duration = t.Duration, Type = t.Type, Modified = mod, Tagged = tagged, Ver = EntryVersion };
                            result.Add(ne);
                        }
                        if (++n % 200 == 0) { Status = n + global::Radiofrog.Core.L.T(" Titel gelesen …"); }
                    }
                }
                lock (_lock)
                {
                    // Eigene Angaben (Stimmung, Bewertung, Spielzähler …) bleiben auch bei neu gelesenen Dateien erhalten, auch wenn sie während des Einlesens geändert wurden
                    var cur = _entries.GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                    foreach (var ne in result)
                        if (cur.TryGetValue(ne.Path, out var c) && !ReferenceEquals(c, ne)) CopyOwn(c, ne);
                    _entries = result;
                }
                Status = result.Count + global::Radiofrog.Core.L.T(" Titel");
                Save();
            }
            catch (Exception ex) { Status = global::Radiofrog.Core.L.T("Fehler: ") + ex.Message; }
            finally { _scan = null; Updated?.Invoke(); }
        }

        static IEnumerable<string> SafeEnumerate(string root)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                string[] files = new string[0], dirs = new string[0];
                try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); } catch { }
                foreach (var f in files) yield return f;
                foreach (var d in dirs) stack.Push(d);
            }
        }

        /// <summary>Alle Suchwörter kommen vor. „Wellenreitern“ findet auch „Wellenreiter“, „Scorpions“ auch „Scorpion“ (Endung -n/-s, ab 6 Buchstaben).</summary>
        public static bool Matches(LibraryEntry e, string[] words)
        {
            var hay = ((e.Artist ?? "") + " " + (e.Title ?? "") + " " + System.IO.Path.GetFileName(e.Path ?? "") + " " + (e.Album ?? "") + " " + (e.Genre ?? "") + " " + (e.Mood ?? "") + " " + (e.Comment ?? "")
                + (e.Year > 0 ? " " + e.Year : "") + (e.Custom != null ? " " + string.Join(" ", e.Custom.Values) : "")).ToLowerInvariant();
            return words.All(w => hay.Contains(w) || (w.Length > 5 && (w.EndsWith("n") || w.EndsWith("s")) && hay.Contains(w.Substring(0, w.Length - 1))));
        }

        public List<LibraryEntry> Search(string q, int limit = 300)
        {
            var words = (q ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            lock (_lock)
            {
                IEnumerable<LibraryEntry> r = _entries;
                if (words.Length > 0)
                    r = r.Where(e => Matches(e, words));
                return r.OrderBy(e => e.Artist ?? "", StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.Title ?? "", StringComparer.CurrentCultureIgnoreCase).Take(limit).ToList();
            }
        }

        /// <summary>Alle Einträge (Kopie).</summary>
        public List<LibraryEntry> All() { lock (_lock) return _entries.ToList(); }

        /// <summary>Titel/Interpret/Dauer aus den Tags; fehlt etwas, aus „Interpret - Titel.mp3“.</summary>
        public static TrackInfo ReadTags(string path) => ReadTags(path, out _);

        /// <summary>tagged = Titel und Interpret stehen beide in den Metadaten.</summary>
        public static TrackInfo ReadTags(string path, out bool tagged)
        {
            tagged = false;
            var t = new TrackInfo { Path = path };
            try
            {
                using (var f = TagLib.File.Create(path))
                {
                    t.Title = Clean(f.Tag.Title);
                    t.Album = Clean(f.Tag.Album);
                    t.Genre = Clean(f.Tag.FirstGenre);
                    t.Year = (int)f.Tag.Year;
                    t.Bpm = f.Tag.BeatsPerMinute;
                    t.Comment = Clean(f.Tag.Comment);
                    t.Artist = Clean(f.Tag.FirstPerformer ?? f.Tag.FirstAlbumArtist);
                    t.Duration = f.Properties?.Duration.TotalSeconds ?? 0;
                    tagged = !string.IsNullOrEmpty(t.Title) && !string.IsNullOrEmpty(t.Artist);
                }
            }
            catch { }
            if (string.IsNullOrEmpty(t.Title))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                var i = name.IndexOf(" - ", StringComparison.Ordinal);
                if (i > 0 && string.IsNullOrEmpty(t.Artist)) { t.Artist = name.Substring(0, i).Trim(); t.Title = name.Substring(i + 3).Trim(); }
                else t.Title = name;
            }
            t.Type = GuessType(path);
            return t;
        }

        static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Replace("\0", "");

        /// <summary>Art anhand des Ordner-/Dateinamens (Jingles, Werbung …).</summary>
        public static string GuessType(string path)
        {
            // ganze Wörter im Pfad – „Dropbox“, „Spotify“ oder „Newsletter“ sind keine Jingles/Werbung/Nachrichten
            var p = " " + System.Text.RegularExpressions.Regex.Replace(path.ToLowerInvariant(), @"[^a-zäöüß0-9]+", " ") + " ";
            // ganzes Wort, auch mit angehängter Nummer („Drop1“, „Jingle 03“ → „drop1“, „jingle 03“)
            bool Has(params string[] words) => words.Any(w => System.Text.RegularExpressions.Regex.IsMatch(p, " " + System.Text.RegularExpressions.Regex.Escape(w) + @"\d* "));
            if (Has("jingle", "jingles", "sweeper", "sweepers", "drop", "drops", "station id", "stationid", "stationids", "trenner", "liner", "liners",
                    "sounder", "sounders", "bumper", "bumpers", "opener", "openers", "closer", "promo", "promos", "teaser", "sfx", "soundeffekt", "soundeffekte", "id", "ids", "jingle-hit", "stinger", "stingers", "shotgun", "shotguns", "bett", "betten", "bed", "beds")) return "jingle";
            if (Has("werbung", "spot", "spots", "commercial", "commercials", "ads")) return "ad";
            if (Has("nachrichten", "news")) return "news";
            if (Has("moderation", "moderationen", "voicetrack", "voicetracks", "wortbeitrag", "wortbeiträge")) return "voice";
            return "music";
        }

        public static string FriendlyError(Exception ex)
        {
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return global::Radiofrog.Core.L.T("Datei nicht gefunden");
            if (ex is UnauthorizedAccessException) return global::Radiofrog.Core.L.T("Kein Zugriff auf die Datei");
            if (ex is COMException c)
            {
                switch ((uint)c.HResult)
                {
                    case 0xC00D36C4: return global::Radiofrog.Core.L.T("Dateiformat wird nicht unterstützt");
                    case 0xC00D36E6: return global::Radiofrog.Core.L.T("Datei ist beschädigt oder leer");
                    case 0x80070002: return global::Radiofrog.Core.L.T("Datei nicht gefunden");
                    case 0x80070020: return global::Radiofrog.Core.L.T("Datei wird von einem anderen Programm benutzt");
                }
            }
            return ex.Message;
        }
    }

    /// <summary>Sendeprotokoll: was lief wann (CSV je Tag in Dokumente\Radiofrog\Sendeprotokoll).</summary>
    public sealed class AirLog
    {
        public sealed class Entry { public DateTime Time; public string Kind, Title, Artist, Path; public double Length; }
        readonly List<Entry> _recent = new List<Entry>();
        public static string Dir = ResolveDir();
        /// <summary>Ordner „Dokumente\Radiofrog\Sendeprotokoll“; ein früherer Ordner unter altem Namen wird einmalig umgezogen.</summary>
        static string ResolveDir()
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var target = System.IO.Path.Combine(docs, "Radiofrog");
            try
            {
                foreach (var legacy in new[] { "Sendewerk", "Radiolist" })
                {
                    var old = System.IO.Path.Combine(docs, legacy);
                    if (System.IO.Directory.Exists(old) && !System.IO.Directory.Exists(target)) { System.IO.Directory.Move(old, target); break; }
                }
            }
            catch { }
            return System.IO.Path.Combine(target, "Sendeprotokoll");
        }
        public bool WriteFiles = true;

        public void Add(string kind, string title, string artist, string path, double length = 0)
        {
            var e = new Entry { Time = DateTime.Now, Kind = kind, Title = title, Artist = artist, Path = path, Length = length };
            lock (_recent) { _recent.Add(e); if (_recent.Count > 300) _recent.RemoveAt(0); }
            if (!WriteFiles) return;
            try
            {
                Directory.CreateDirectory(Dir);
                var file = System.IO.Path.Combine(Dir, e.Time.ToString("yyyy-MM-dd") + ".csv");
                bool head = !File.Exists(file);
                var sb = new StringBuilder();
                if (head) sb.Append(global::Radiofrog.Core.L.T("Zeit;Art;Interpret;Titel;Dauer;Datei\r\n"));
                sb.Append(e.Time.ToString("HH:mm:ss")).Append(';').Append(Csv(kind)).Append(';').Append(Csv(artist)).Append(';').Append(Csv(title)).Append(';')
                  .Append(length > 0 ? TimeSpan.FromSeconds(length).ToString(@"m\:ss") : "").Append(';').Append(Csv(path)).Append("\r\n");
                File.AppendAllText(file, sb.ToString(), new UTF8Encoding(head));
            }
            catch { }
        }

        static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            // Formel-Einschleusung verhindern: Titel wie „=HYPERLINK(…)“ würde Excel sonst ausführen
            if ("=+-@\t".IndexOf(s[0]) >= 0) s = "'" + s;
            return s.IndexOfAny(new[] { ';', '"' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        public List<Entry> Recent(int n = 100) { lock (_recent) return _recent.Skip(Math.Max(0, _recent.Count - n)).Reverse().ToList(); }
    }
}
