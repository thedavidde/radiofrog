using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    public sealed class RotationPlay
    {
        public string Artist, Title, Album;
        public DateTimeOffset At;
    }
    public sealed class RotationFinding { public string Code,Text; public bool Conflict=>Code!="missing-artist"&&Code!="missing-album"&&Code!="partial-albums"; }
    public static class RotationRules
    {
        public static string Key(string s) {
            var decomposed=(s??"").Normalize(NormalizationForm.FormD);
            var plain=new string(decomposed.Where(c=>System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
            return Regex.Replace(plain.ToLowerInvariant().Replace("’", "").Replace("'", ""),@"[^\p{L}\p{N}]+"," ").Trim();
        }
        public static string ArtistKey(string s) => string.Join("|",Regex.Split(s??"",@"\s+(?:feat\.?|featuring|ft\.?)\s+|,|;",RegexOptions.IgnoreCase).Select(Key).Where(x=>x.Length>0).Distinct().OrderBy(x=>x));
        public static string TitleKey(string s) => Key(Regex.Replace(s??"",@"[\(\[](?:(?:feat\.?|ft\.?|featuring)\s+[^)\]]*|(?:radio|single|album|original|explicit)(?: edit| version| mix)?|remaster(?:ed)?(?: \d{4})?)[\)\]]|\s+[-–—]\s+(?:(?:radio|single|album|original)(?: edit| version| mix)|(?:\d{4} )?remaster(?:ed)?)$","",RegexOptions.IgnoreCase));
        public static bool SameArtist(string a,string b) {
            var left=ArtistKey(a).Split('|');var right=ArtistKey(b).Split('|');
            return left.Any(k=>k.Length>0&&right.Contains(k));
        }
        public static List<string> Check(TrackInfo t, IEnumerable<RotationPlay> all, DateTimeOffset at)=>Details(t,all,at).Select(x=>x.Text).ToList();
        public static List<RotationFinding> Details(TrackInfo t,IEnumerable<RotationPlay> all,DateTimeOffset at)
        {
            var result = new List<RotationFinding>();
            void Add(string code,string text)=>result.Add(new RotationFinding{Code=code,Text=text});
            if (t == null || t.Type != "music") return result;
            var rows = all.Where(p => p.At > at.AddHours(-3) && p.At <= at).OrderBy(p => p.At).ToList();
            string artist = ArtistKey(t.Artist), title = TitleKey(t.Title), album = Key(t.Album);
            if (artist.Length == 0) Add("missing-artist",global::Radiofrog.Core.L.T("Interpret fehlt: Künstlergrenzen nicht prüfbar."));
            if (album.Length == 0) Add("missing-album",global::Radiofrog.Core.L.T("Album fehlt: Albumgrenzen nicht prüfbar."));
            if (artist.Length > 0 && title.Length > 0)
            {
                var last = rows.LastOrDefault(p => SameArtist(p.Artist,t.Artist) && TitleKey(p.Title) == title);
                if (last != null) Add("repeat",global::Radiofrog.Core.L.T("Dieser Titel lief bereits um ") + last.At.ToLocalTime().ToString("HH:mm") + global::Radiofrog.Core.L.T(" (innerhalb der letzten 3 Stunden)."));
            }
            if (artist.Length > 0)
            {
                int n = rows.Count(p => SameArtist(p.Artist,t.Artist));
                if (n >= 4) Add("artist-limit",global::Radiofrog.Core.L.T("Künstlergrenze: Mit diesem Titel ") + (n+1) + global::Radiofrog.Core.L.T(" Songs von ") + t.Artist + global::Radiofrog.Core.L.T(" in 3 Stunden (höchstens 4)."));
                if (rows.AsEnumerable().Reverse().TakeWhile(p => SameArtist(p.Artist,t.Artist)).Count() >= 3)
                    Add("artist-sequence",global::Radiofrog.Core.L.T("Reihenfolge: mehr als 3 Songs desselben Interpreten direkt hintereinander."));
            }
            if (album.Length > 0)
            {
                int n = rows.Count(p => Key(p.Album) == album);
                if (n >= 3) Add("album-limit",global::Radiofrog.Core.L.T("Albumgrenze: Mit diesem Titel ") + (n+1) + global::Radiofrog.Core.L.T(" Songs aus „") + t.Album + global::Radiofrog.Core.L.T("“ in 3 Stunden (höchstens 3)."));
                if (rows.AsEnumerable().Reverse().TakeWhile(p => Key(p.Album) == album).Count() >= 2)
                    Add("album-sequence",global::Radiofrog.Core.L.T("Reihenfolge: mehr als 2 Songs desselben Albums direkt hintereinander."));
                if (rows.Any(p => string.IsNullOrWhiteSpace(p.Album))) Add("partial-albums",global::Radiofrog.Core.L.T("Einige gesendete Titel haben keine Albumangabe: Albumprüfung unvollständig."));
            }
            return result;
        }
    }
    public sealed class RotationLedger
    {
        readonly object _lock = new object();
        List<RotationPlay> _rows = new List<RotationPlay>();
        public string Station = "";
        int _revision;
        string _status = global::Radiofrog.Core.L.T("Noch keine Stationshistorie geladen.");
        public int Revision { get { lock (_lock) return _revision; } }
        public string Status { get { lock (_lock) return _status; } set { lock (_lock) if(_status!=value) { _status=value; _revision++; } } }
        public bool Partial = true;
        public List<RotationPlay> Snapshot() { lock (_lock) return _rows.ToList(); }
        public void Merge(IEnumerable<RotationPlay> plays)
        {
            lock (_lock) { _revision++; _rows = _rows.Concat(plays).Where(p => p.At > DateTimeOffset.UtcNow.AddHours(-3) && p.At <= DateTimeOffset.UtcNow.AddMinutes(1))
                .GroupBy(p => p.At.ToUnixTimeSeconds() + "|" + RotationRules.ArtistKey(p.Artist) + "|" + RotationRules.TitleKey(p.Title))
                .Select(g => g.OrderByDescending(p => !string.IsNullOrEmpty(p.Album)).First()).OrderBy(p => p.At).TakeLastCompat(1500).ToList(); }
        }
        public void Reset(string station) { lock (_lock) { _revision++; _rows.Clear(); Station = station; Partial = true; Status = global::Radiofrog.Core.L.T("Verlauf wird geladen …"); } }
        public List<string> Check(TrackInfo t, DateTimeOffset at) => RotationRules.Check(t, Snapshot(), at);
    }
    static class RotationEnumerable
    {
        public static IEnumerable<T> TakeLastCompat<T>(this IEnumerable<T> source, int count) { var list=source.ToList(); return list.Skip(Math.Max(0,list.Count-count)); }
    }
}
