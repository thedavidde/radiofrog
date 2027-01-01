using System.Linq;
using Radiofrog.Core;

static partial class T
{
    /// <summary>Musikwunsch „als Nächstes“: vor den bereits im zweiten Player geladenen Titel einfügen – der Wunsch muss als Nächstes starten.</summary>
    static void NextInsertRegressions()
    {
        System.Console.WriteLine("Als Nächstes einfügen");
        using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        var a = Tone("ni-a", 48000, 2, 0, 3, 0, 0); var b = Tone("ni-b", 48000, 2, 0, 3, 0, 0); var w = Tone("ni-wunsch", 48000, 2, 0, 3, 0, 0);
        var items = new[] { e.MakeItem(a), e.MakeItem(b) }.ToList();
        e.Insert(-1, items);
        e.ExecuteNow("PLAYLIST 1 NEXT"); e.Pump();
        int idx = e.Playlist.FindIndex(i => i.State == ItemState.Pending || i.State == ItemState.Loaded); // wie NextInsertIndex in der Oberfläche
        var wish = e.MakeItem(w); e.Insert(idx, new[] { wish }); e.Pump();
        Check(e.NextPlayer()?.Item == wish, "Musikwunsch liegt als Nächstes bereit (vor dem schon geladenen Titel)");
        e.ExecuteNow("PLAYLIST 1 NEXT"); e.Pump();
        Check(e.Players.Any(p => p.Item == wish && p.State == PlayerState.Playing), "Weiter startet den Musikwunsch");
        Check(Library.GuessType("C:/Radio/TLR_Drop1.mp3") == "jingle" && Library.GuessType("C:/Radio/Jingle-03.mp3") == "jingle" && Library.GuessType("C:/Radio/Station ID kurz.mp3") == "jingle", "Drops und Jingles mit Nummer erkannt");
        Check(Library.GuessType("C:/Dropbox/Musik/Queen - Bohemian Rhapsody.mp3") == "music" && Library.GuessType("C:/Musik/Idris - Song.mp3") == "music", "Dropbox und Wörter mit ähnlichem Anfang bleiben Musik");
    }
}
