using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Core
{
    /// <summary>Ein Rechteck auf dem Rasteranordnung der Bereiche (Spalte, Zeile, Breite, Höhe in Rasterzellen).</summary>
    public struct CellRect
    {
        public int X, Y, W, H;
        public CellRect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public int Right => X + W;
        public int Bottom => Y + H;
        public bool Overlaps(CellRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
        public override string ToString() => X + "," + Y + "," + W + "," + H;
    }

    /// <summary>
    /// Anordnung der fünf Hauptbereiche (Player, Playlist, Cartwall, Bibliothek, Mischpult) auf einem Raster von 24 × 24 Zellen.
    /// Gespeichert als JSON in den Einstellungen; leer = Standardanordnung. Die Prüfung sorgt dafür, dass nichts überlappt oder herausragt.
    /// </summary>
    public static class PaneLayout
    {
        public const int Cols = 24, Rows = 24;
        public static readonly string[] Keys = { "players", "playlist", "carts", "library", "mixer" };

        public static CellRect Min(string key)
        {
            switch (key)
            {
                case "players": return new CellRect(0, 0, 6, 3);
                case "playlist": return new CellRect(0, 0, 6, 4);
                case "carts": return new CellRect(0, 0, 5, 3);
                case "library": return new CellRect(0, 0, 5, 3);
                default: return new CellRect(0, 0, 8, 2); // mixer
            }
        }

        /// <summary>Standardanordnung wie bisher: links Player und Playlist, rechts Cartwall und Bibliothek, unten das Mischpult.</summary>
        public static Dictionary<string, CellRect> Default(bool mixer)
        {
            var d = new Dictionary<string, CellRect>();
            if (mixer)
            {
                d["players"] = new CellRect(0, 0, 13, 5); d["playlist"] = new CellRect(0, 5, 13, 14);
                d["carts"] = new CellRect(13, 0, 11, 11); d["library"] = new CellRect(13, 11, 11, 8);
                d["mixer"] = new CellRect(0, 19, 24, 5);
            }
            else
            {
                d["players"] = new CellRect(0, 0, 13, 6); d["playlist"] = new CellRect(0, 6, 13, 18);
                d["carts"] = new CellRect(13, 0, 11, 14); d["library"] = new CellRect(13, 14, 11, 10);
                d["mixer"] = new CellRect(0, 19, 24, 5); // nicht sichtbar, nur gemerkt
            }
            return d;
        }

        static IEnumerable<string> Visible(bool mixer) => mixer ? Keys : Keys.Where(k => k != "mixer");

        /// <summary>Gültig: alle Bereiche im Raster und nicht kleiner als das Minimum. Überlappung ist erlaubt (sonst ließe sich ein großer Bereich nie an einem anderen vorbeischieben); der später gelistete Bereich liegt oben.</summary>
        public static bool Valid(Dictionary<string, CellRect> l, bool mixer)
        {
            if (l == null || Keys.Any(k => !l.ContainsKey(k))) return false;
            foreach (var k in Keys)
            {
                var r = l[k]; var m = Min(k);
                if (r.X < 0 || r.Y < 0 || r.Right > Cols || r.Bottom > Rows || r.W < m.W || r.H < m.H) return false;
            }
            return true;
        }

        public static string ToJson(Dictionary<string, CellRect> l)
        {
            var o = new JObject();
            foreach (var k in Keys) if (l.ContainsKey(k)) o[k] = new JArray(l[k].X, l[k].Y, l[k].W, l[k].H);
            return o.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>Gespeicherte Anordnung lesen; null bei leerem oder ungültigem Text.</summary>
        public static Dictionary<string, CellRect> Parse(string json, bool mixer)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var o = JObject.Parse(json);
                var d = new Dictionary<string, CellRect>();
                foreach (var k in Keys)
                {
                    var a = o[k] as JArray;
                    if (a == null || a.Count != 4) return null;
                    d[k] = new CellRect((int)a[0], (int)a[1], (int)a[2], (int)a[3]);
                }
                return Valid(d, mixer) ? d : null;
            }
            catch { return null; }
        }

        public static Dictionary<string, CellRect> Resolve(string json, bool mixer) => Parse(json, mixer) ?? Default(mixer);

        /// <summary>Neues Rechteck für einen Bereich setzen, wenn das Ergebnis gültig ist; sonst null.</summary>
        public static Dictionary<string, CellRect> TrySet(Dictionary<string, CellRect> l, string key, CellRect r, bool mixer)
        {
            var c = new Dictionary<string, CellRect>(l); c[key] = r;
            return Valid(c, mixer) ? c : null;
        }

        public static Dictionary<string, CellRect> TryMove(Dictionary<string, CellRect> l, string key, int dx, int dy, bool mixer)
        {
            var r = l[key]; return TrySet(l, key, new CellRect(r.X + dx, r.Y + dy, r.W, r.H), mixer);
        }

        /// <summary>Größe ändern: unten/rechts wächst bzw. schrumpft (Tastatur).</summary>
        public static Dictionary<string, CellRect> TryResize(Dictionary<string, CellRect> l, string key, int dw, int dh, bool mixer)
        {
            var r = l[key]; return TrySet(l, key, new CellRect(r.X, r.Y, r.W + dw, r.H + dh), mixer);
        }

        /// <summary>Nach dem Einrasten: Name der Lage für Screenreader.</summary>
        public static string Describe(string name, CellRect r) =>
            L.F("{0}: Spalte {1}, Zeile {2}, Breite {3}, Höhe {4}", name, r.X + 1, r.Y + 1, r.W, r.H);

        /// <summary>Bereiche, die der Bereich überdeckt (für die Ansage nach dem Verschieben).</summary>
        public static List<string> Covered(Dictionary<string, CellRect> l, string key, bool mixer) =>
            Visible(mixer).Where(k => k != key && l[k].Overlaps(l[key])).ToList();
    }

    /// <summary>Weihnachtslieder erkennen (Titel, Album, Genre), damit „angesagte Hits“ im Dezember nicht nur daraus bestehen.</summary>
    public static class ChristmasFilter
    {
        static readonly System.Text.RegularExpressions.Regex Rx = new System.Text.RegularExpressions.Regex(
            @"\b(christmas\w*|xmas|x-mas|weihnacht\w*|santa|snow ?man|jingle|mistletoe|no[eë]l|navidad|holidays?|holly jolly|sleigh|rudolph|reindeer|silent night|stille nacht|tannenbaum|winter wonderland|let it snow|frosty|drummer boy|advent|bethlehem|nikolaus|underneath the tree|my only wish|kling,? gl[öo]ckchen|leise rieselt|s[üu][ßs]er die glocken|oh du fr[öo]hliche|candy cane|gingerbread|eggnog|sugar ?plum|jingle bells|deck the halls|o holy night|hark|away in a manger|little drummer)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

        public static bool Is(LibraryEntry e)
        {
            if (e == null) return false;
            return Rx.IsMatch((e.Title ?? "") + " | " + (e.Album ?? "") + " | " + e.EffGenre());
        }
    }
}
