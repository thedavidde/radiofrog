using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    static void MusicDbRegressions()
    {
        Console.WriteLine("Musikdatenbank");
        var dir = Path.Combine(Path.GetTempPath(), "rf-musicdb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Wav(string name)
            {
                var p = Path.Combine(dir, name);
                using (var w = new BinaryWriter(File.Create(p)))
                {
                    int n = 8000 * 2;
                    w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n); w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                    w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16);
                    w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(n); w.Write(new byte[n]);
                }
                return p;
            }
            var a = Wav("a.wav"); var b = Wav("b.wav"); var c = Wav("c.wav");
            var lib = new Library { IndexPath = Path.Combine(dir, "index.json") };
            lib.ReplaceForTest(new List<LibraryEntry>
            {
                new LibraryEntry { Path = a, Title = "Sonne", Artist = "Alpha", Album = "Tag", Genre = "Pop", Year = 1998, Duration = 200, Type = "music", Tagged = true, Ver = Library.EntryVersion },
                new LibraryEntry { Path = b, Title = "Mond", Artist = "Beta", Album = "Nacht", Genre = "Rock", Year = 2005, Duration = 240, Type = "music", Tagged = true, Ver = Library.EntryVersion },
                new LibraryEntry { Path = c, Title = "Sterne", Artist = "Gamma", Album = "Nacht", Genre = "Pop", Year = 2012, Duration = 180, Type = "music", Tagged = true, Ver = Library.EntryVersion },
            });

            Check(lib.Query(new LibraryQuery { Text = "nacht" }).Count == 2, "Suche findet auch im Album");
            Check(lib.Query(new LibraryQuery { Genre = "Pop" }).Count == 2 && lib.Query(new LibraryQuery { Genre = "pop", YearFrom = 2000 }).Single().Title == "Sterne", "Filter Genre und Jahr");
            Check(lib.Query(new LibraryQuery { Sort = "year", Desc = true }).First().Title == "Sterne", "Sortieren nach Jahr absteigend");
            Check(lib.Values(x => x.Genre).SequenceEqual(new[] { "Pop", "Rock" }), "Auswahlliste der Genres ohne Doppelte");

            lib.RecordPlay(a, DateTime.UtcNow.AddDays(-3)); lib.RecordPlay(a, DateTime.UtcNow.AddHours(-1));
            Check(lib.Get(a).Plays == 2 && lib.Get(b).Plays == 0, "Spielzähler zählt je Titel");
            Check(lib.Query(new LibraryQuery { NeverPlayed = true }).Count == 2, "Nur nie gespielte");
            Check(lib.Query(new LibraryQuery { NotPlayedDays = 1 }).All(x => x.Path != a), "Seit einem Tag nicht gespielt: gerade gespielter fehlt");
            Check(lib.Query(new LibraryQuery { NotPlayedDays = 1 }).Count == 2, "Nie gespielte zählen als lange nicht gespielt");

            var r = lib.Edit(new[] { b, c }, new Dictionary<string, string> { { "mood", "ruhig" }, { "rating", "9" }, { "c:Tempo", "langsam" } }, false);
            Check(r.Changed == 2 && r.Errors.Count == 0 && lib.Get(b).Mood == "ruhig" && lib.Get(c).Rating == 5 && lib.Get(b).Custom["Tempo"] == "langsam", "Mehrere Titel gleichzeitig ändern (Stimmung, Bewertung begrenzt, eigenes Feld)");
            Check(lib.Query(new LibraryQuery { Text = "langsam" }).Count == 2 && lib.Query(new LibraryQuery { Mood = "ruhig" }).Count == 2, "Eigenes Feld und Stimmung sind durchsuchbar");
            lib.Edit(new[] { b }, new Dictionary<string, string> { { "c:Tempo", "" } }, false);
            Check(lib.Get(b).Custom == null, "Leeres eigenes Feld wird entfernt");

            r = lib.Edit(new[] { a }, new Dictionary<string, string> { { "title", "Sonne neu" }, { "genre", "Schlager" }, { "year", "1999" } }, true);
            Check(r.Errors.Count == 0 && lib.Get(a).Title == "Sonne neu" && lib.Get(a).Year == 1999, "Tags bearbeiten: Datenbank");
            var back = Library.ReadTags(a);
            Check(back.Title == "Sonne neu" && back.Genre == "Schlager" && back.Year == 1999, "Tags bearbeiten: stehen danach in der Datei");

            r = lib.Edit(new[] { Path.Combine(dir, "fehlt.wav") }, new Dictionary<string, string> { { "mood", "x" } }, false);
            Check(r.Changed == 0 && r.Errors.Count == 1, "Unbekannter Titel meldet einen Fehler statt abzustürzen");

            // Speichern und Laden: eigene Angaben bleiben
            lib.Save();
            var lib2 = new Library { IndexPath = lib.IndexPath }; lib2.LoadIndex();
            Check(lib2.Get(a).Plays == 2 && lib2.Get(b).Mood == "ruhig" && lib2.Count == 3, "Index speichern und laden behält Spielzähler und Stimmung");

            // Neu einlesen: DB-Angaben überleben, Tags kommen frisch aus der Datei
            lib2.Rescan(new List<string> { dir });
            for (int i = 0; i < 100 && lib2.Scanning; i++) System.Threading.Thread.Sleep(100);
            Check(lib2.Count == 3 && lib2.Get(a).Plays == 2 && lib2.Get(a).Genre == "Schlager" && lib2.Get(c).Rating == 5, "Neu einlesen behält Spielzähler und Bewertung");

            // Sendung füllen: Genre, Ruhezeit, lange nicht gespielte zuerst
            var pool = lib.All();
            foreach (var e in pool) e.Duration = 200;
            var f = ShowFiller.MakeFilter("Pop", "", 0, DateTime.UtcNow);
            var res = ShowFiller.Pick(pool, 1000, null, null, new Random(1), null, f);
            Check(res.Songs.All(x => x.Genre == "Pop"), "Füllen: nur das gewählte Genre");
            f = ShowFiller.MakeFilter("", "", 6, DateTime.UtcNow);
            res = ShowFiller.Pick(pool, 1000, null, null, new Random(1), null, f);
            Check(res.Songs.All(x => x.Path != a) && res.Songs.Count == 2, "Füllen: gerade gespielter Titel ruht");
            lib.Get(b).LastPlayed = DateTime.UtcNow.AddDays(-30).Ticks; lib.Get(c).LastPlayed = DateTime.UtcNow.AddDays(-2).Ticks; lib.Get(a).LastPlayed = DateTime.UtcNow.AddDays(-9).Ticks;
            res = ShowFiller.Pick(lib.All(), 200, null, null, new Random(3), null, null, true);
            Check(res.Songs.Count == 1 && res.Songs[0].Path == b, "Füllen: bevorzugt den am längsten nicht gespielten Titel");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
