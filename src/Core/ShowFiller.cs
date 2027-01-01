using System;
using System.Collections.Generic;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// „Sendung füllen“: so viele zufällige Musiktitel, wie in die Sendezeit passen – abzüglich Moderationen und
    /// schon geplanter Titel. Nur Musik mit Interpret UND Titel in den Metadaten, ohne Doppelte, Interpreten verteilt.
    /// </summary>
    public static class ShowFiller
    {
        public const double MinSong = 60, MaxSong = 15 * 60;

        public sealed class Result
        {
            public List<LibraryEntry> Songs = new List<LibraryEntry>();
            public double Music;      // Sendezeit der gewählten Titel (s)
            public double Target;     // dafür verfügbar (s)
            public int Eligible;      // passende Titel in der Bibliothek
            public double Left => Math.Max(0, Target - Music);
        }

        /// <summary>Kommt der Titel infrage? Musik, Interpret und Titel aus den Metadaten, sinnvolle Länge.</summary>
        public static bool Eligible(LibraryEntry e) =>
            e != null && (e.Type ?? "music") == "music" && e.Tagged == true
            && !string.IsNullOrWhiteSpace(e.Artist) && !string.IsNullOrWhiteSpace(e.Title)
            && e.Duration >= MinSong && e.Duration <= MaxSong;

        /// <param name="air">Sendezeit eines Titels (Cue-In bis Start Next), sonst Dauer.</param>
        /// <param name="exclude">schon in der Playlist (Pfade)</param>
        /// <param name="recentArtists">zuletzt geplante Interpreten (nicht direkt wiederholen)</param>
        public static Result Pick(IEnumerable<LibraryEntry> pool, double target, ISet<string> exclude, IList<string> recentArtists, Random rng, Func<LibraryEntry, double> air = null, Func<LibraryEntry, bool> filter = null, bool preferRested = false)
        {
            air = air ?? (e => e.Duration);
            var res = new Result { Target = Math.Max(0, target) };
            var cand = pool.Where(Eligible).Where(e => filter == null || filter(e)).Where(e => exclude == null || !exclude.Contains(e.Path))
                .GroupBy(e => (Norm(e.Artist) + "\u0001" + Norm(e.Title))).Select(g => g.First()) // dieselbe Aufnahme nur einmal
                .ToList();
            res.Eligible = cand.Count;
            for (int i = cand.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var t = cand[i]; cand[i] = cand[j]; cand[j] = t; }
            // lange nicht gespielte zuerst (nie gespielt = ganz vorn); innerhalb eines Tages bleibt die Zufallsreihenfolge
            if (preferRested) cand = cand.OrderBy(e => e.LastPlayed <= 0 ? 0L : e.LastPlayed / TimeSpan.TicksPerDay).ToList();

            var lastArtists = new List<string>((recentArtists ?? new List<string>()).Select(Norm));
            var used = new HashSet<LibraryEntry>();
            // zwei Durchgänge: erst mit Interpreten-Abstand (letzte 3), dann ohne – damit die Zeit trotzdem voll wird
            foreach (int gap in new[] { 3, 1 })
            {
                foreach (var e in cand)
                {
                    if (res.Left < MinSong) break;
                    if (used.Contains(e)) continue;
                    double a = air(e);
                    if (a <= 0 || a > res.Left) continue;
                    var art = Norm(e.Artist);
                    if (lastArtists.Skip(Math.Max(0, lastArtists.Count - gap)).Contains(art)) continue;
                    res.Songs.Add(e); used.Add(e); res.Music += a; lastArtists.Add(art);
                }
            }
            return res;
        }

        /// <summary>Filter aus den Einstellungen: Genre-/Stimmungsliste und Ruhezeit seit dem letzten Spielen.</summary>
        public static Func<LibraryEntry, bool> MakeFilter(string genres, string moods, int restHours, DateTime nowUtc)
        {
            var g = Split(genres); var m = Split(moods);
            if (g.Count == 0 && m.Count == 0 && restHours <= 0) return null;
            return e =>
                (g.Count == 0 || g.Contains((e.Genre ?? "").Trim().ToLowerInvariant()))
                && (m.Count == 0 || m.Contains((e.Mood ?? "").Trim().ToLowerInvariant()))
                && (restHours <= 0 || e.LastPlayed <= 0 || (nowUtc - new DateTime(e.LastPlayed, DateTimeKind.Utc)).TotalHours >= restHours);
        }
        static HashSet<string> Split(string s) => new HashSet<string>((s ?? "").Split(',', ';').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0));

        /// <summary>Wo die Moderationen hinkommen: nach welchen gewählten Titeln (Index), gleichmäßig verteilt.</summary>
        public static List<int> ModerationSlots(int songs, int moderations)
        {
            var l = new List<int>();
            if (songs <= 0 || moderations <= 0) return l;
            for (int k = 1; k <= moderations; k++)
            {
                int i = (int)Math.Round(k * (double)songs / (moderations + 1)) - 1;
                if (k == moderations && moderations >= songs) i = songs - 1;
                i = Math.Max(0, Math.Min(songs - 1, i));
                if (!l.Contains(i)) l.Add(i);
            }
            return l;
        }

        static string Norm(string s) => (s ?? "").Trim().ToLowerInvariant();
    }
}

namespace Radiofrog.Core
{
    /// <summary>Kategorien für „Sendung füllen“ mit Mischung nach Prozent: nach Jahrzehnt oder nach Genre.</summary>
    public sealed class MixCategories
    {
        public sealed class Cat { public string Key, Label; public int Count; }
        public const string Unknown = "?", Other = "*";
        public const int MaxGenres = 30;
        public readonly string Mode;
        public readonly List<Cat> List = new List<Cat>();
        readonly HashSet<string> _top = new HashSet<string>();

        public MixCategories(IEnumerable<LibraryEntry> pool, string mode)
        {
            Mode = mode == "genre" ? "genre" : "decade";
            var songs = pool.Where(ShowFiller.Eligible).ToList();
            if (Mode == "genre")
            {
                foreach (var g in songs.Select(e => Norm(e.EffGenre())).Where(g => g.Length > 0).GroupBy(g => g).OrderByDescending(g => g.Count()).Take(MaxGenres)) _top.Add(g.Key);
            }
            var groups = songs.GroupBy(Of).ToList();
            foreach (var g in groups.OrderBy(g => Order(g.Key)).ThenBy(g => g.Key, StringComparer.Ordinal))
                List.Add(new Cat { Key = g.Key, Label = Label(g.Key), Count = g.Count() });
        }

        static string Norm(string g) => (g ?? "").Trim().ToLowerInvariant();

        public string Of(LibraryEntry e)
        {
            if (Mode == "genre")
            {
                var g = Norm(e.EffGenre());
                return g.Length == 0 ? Unknown : _top.Contains(g) ? g : Other;
            }
            var y = e.EffYear();
            return y < 1900 || y > 2099 ? Unknown : (y / 10 * 10).ToString();
        }

        int Order(string key) => key == Unknown ? 2 : key == Other ? 1 : 0;

        string Label(string key)
        {
            if (key == Unknown) return Mode == "genre" ? L.T("Ohne Genre") : L.T("Ohne Jahr");
            if (key == Other) return L.T("Sonstige Genres");
            if (Mode == "genre") { var t = key.Split(' ').Select(w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w.Substring(1) : w); return string.Join(" ", t); }
            int d = int.Parse(key);
            return d >= 1950 && d < 2000 ? (d % 100) + "er" : d + "er";
        }
    }
}
