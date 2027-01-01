using System;
using System.Collections.Generic;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>Spalten der Playlist-Tabelle: Kennungen, Standard und Bereinigung der gespeicherten Liste.</summary>
    public static class PlaylistColumnIds
    {
        /// <summary>Alle möglichen Spalten in der Standardreihenfolge.</summary>
        public static readonly string[] All = { "time", "status", "num", "title", "artist", "album", "type", "len", "flags", "warning", "path" };
        /// <summary>Sichtbar, solange nichts eingestellt wurde.</summary>
        public static readonly string[] Default = { "time", "status", "title", "artist", "type", "len", "flags", "warning" };

        /// <summary>Gespeicherte Liste lesen: unbekannte und doppelte Kennungen fallen weg; leer ergibt den Standard.</summary>
        public static List<string> Parse(string s)
        {
            var list = new List<string>();
            foreach (var p in (s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var id = p.Trim().ToLowerInvariant();
                if (All.Contains(id) && !list.Contains(id)) list.Add(id);
            }
            return list.Count == 0 ? Default.ToList() : list;
        }

        /// <summary>Für die Ablage bereinigen. Eine leere Eingabe bleibt leer (Standard).</summary>
        public static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? "" : string.Join(",", Parse(s));
    }
}
