using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Radiofrog.Core
{
    /// <summary>Ein Titel einer Cue-Datei: ab dieser Sekunde läuft er in der langen Aufnahme.</summary>
    public sealed class CueMark { public double Time; public string Artist, Title; }

    /// <summary>
    /// Standard-Cue-Sheet (FILE/TRACK/TITLE/PERFORMER/INDEX 01 mm:ss:ff) neben einer Aufnahme einer vorproduzierten Sendung.
    /// Radiofrog liest sie beim Abspielen und schickt die Titel an die Stream-Anzeige, obwohl nur eine einzige Datei läuft.
    /// </summary>
    public static class CueFile
    {
        public static string SidecarFor(string audioPath) => string.IsNullOrEmpty(audioPath) ? null : Path.ChangeExtension(audioPath, ".cue");

        /// <summary>Titelmarken zur Audiodatei, oder null, wenn keine (lesbare) Cue-Datei daneben liegt.</summary>
        public static List<CueMark> Read(string audioPath)
        {
            try
            {
                var p = SidecarFor(audioPath);
                if (p == null || !File.Exists(p) || new FileInfo(p).Length > 1024 * 1024) return null;
                var bytes = File.ReadAllBytes(p);
                string text;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
                else { try { text = new UTF8Encoding(false, true).GetString(bytes); } catch { text = Encoding.GetEncoding(1252).GetString(bytes); } }
                var marks = Parse(text);
                return marks.Count > 0 ? marks : null;
            }
            catch { return null; }
        }

        static string Unquote(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && s[0] == '"') { int e = s.LastIndexOf('"'); if (e > 0) s = s.Substring(1, e - 1); }
            return s.Trim();
        }

        public static List<CueMark> Parse(string text)
        {
            var list = new List<CueMark>();
            string globalPerformer = "", titleOfFile = "";
            CueMark cur = null; int n = 0;
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                var m = Regex.Match(line, @"^(\w+)\s*(.*)$");
                if (!m.Success) continue;
                var key = m.Groups[1].Value.ToUpperInvariant(); var rest = m.Groups[2].Value;
                switch (key)
                {
                    case "TRACK": cur = new CueMark { Time = -1, Title = "", Artist = "" }; n++; list.Add(cur); break;
                    case "TITLE": if (cur != null) cur.Title = Unquote(rest); else titleOfFile = Unquote(rest); break;
                    case "PERFORMER": if (cur != null) cur.Artist = Unquote(rest); else globalPerformer = Unquote(rest); break;
                    case "INDEX":
                        var im = Regex.Match(rest, @"^0*1\s+(\d+):(\d{1,2}):(\d{1,2})");
                        if (cur != null && im.Success)
                            cur.Time = int.Parse(im.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(im.Groups[2].Value, CultureInfo.InvariantCulture) + int.Parse(im.Groups[3].Value, CultureInfo.InvariantCulture) / 75.0;
                        break;
                }
            }
            int i = 0;
            foreach (var c in list) { i++; if (string.IsNullOrWhiteSpace(c.Artist)) c.Artist = globalPerformer; if (string.IsNullOrWhiteSpace(c.Title)) c.Title = "Titel " + i; }
            return list.Where(c => c.Time >= 0).OrderBy(c => c.Time).ToList();
        }

        /// <summary>Index der Marke, die bei dieser Position läuft (letzte mit Time ≤ pos), sonst -1.</summary>
        public static int IndexAt(IList<CueMark> marks, double pos)
        {
            int idx = -1;
            for (int i = 0; i < marks.Count; i++) { if (marks[i].Time <= pos + 0.02) idx = i; else break; }
            return idx;
        }
    }
}
