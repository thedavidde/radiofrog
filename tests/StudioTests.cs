using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;

static partial class T
{
    static void StudioRegressions()
    {
        Console.WriteLine("Sendungs-Studio");
        var events = new List<object>(); var notices = new List<string>();
        using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false; e.Notice += (k, t) => notices.Add(t);
        var s = new StudioSession(e, new WavDecoders(), o => events.Add(o));
        JObject Cmd(string op, object extra = null) { var j = extra == null ? new JObject() : JObject.FromObject(extra); j["op"] = op; return j; }
        string a = Tone("st-a", 48000, 2, 0, 10, 0, 0), b = Tone("st-b", 48000, 2, 0, 12, 0, 0), voice = Tone("st-v", 48000, 2, 0, 3, 0, 0, 220), jingle = Tone("st-j", 48000, 2, 0, 2, 0, 0, 880);
        s.Handle(Cmd("add", new { paths = new[] { a, b } }));
        Check(s.Project.Items.Count == 2, "Zwei Titel hinzugefügt");
        Check(Math.Abs(s.Project.Compile(null).Duration - (10 + 12 - 3)) < 0.01, "Normaler Übergang (3 s) überlappt die Titel");
        s.Handle(Cmd("transition", new { id = s.Project.Items[0].Id, seconds = 0 }));
        Check(Math.Abs(s.Project.Compile(null).Duration - 22) < 0.01, "Harter Schnitt: keine Überlappung");
        s.Handle(Cmd("defaultTransition", new { seconds = 6 })); s.Handle(Cmd("transition", new { id = s.Project.Items[0].Id, seconds = -1 }));
        Check(Math.Abs(s.Project.Compile(null).Duration - 17) < 0.01, "Voreinstellung 6 s gilt (begrenzt auf die halbe Länge des kürzeren Titels)");
        s.Handle(Cmd("add", new { paths = new[] { voice }, kind = "voice", at = 1 }));
        Check(s.Project.Items[1].Track.Type == "voice" && s.Project.Items[1].Track.CueOut <= 0, "Moderation zwischen den Titeln als voice");
        var seq = s.Project.Compile(null); Check(seq.Clips[1].Start >= seq.Clips[0].End - 1.01, "Moderation beginnt höchstens 1 s vor Musikende");
        s.Handle(Cmd("overMusic", new { id = s.Project.Items[1].Id, on = true }));
        var over = s.Project.Compile(null);
        Check(over.Clips[1].Start < over.Clips[0].End - 1 && over.Clips[1].End <= over.Clips[0].End + 0.01, "Über Musik: Moderation liegt innerhalb der Musik davor");
        Check(over.Clips[2].Start >= over.Clips[0].End - 6.01 && over.Clips[2].Start <= over.Clips[0].End, "Nach „Über Musik“ folgt der nächste Titel an der Musik-Kante");
        s.Handle(Cmd("move", new { id = s.Project.Items[2].Id, by = -2 }));
        Check(s.Project.Items[0].Track.Path == b, "Verschieben ändert die Reihenfolge");
        s.Handle(Cmd("undo")); Check(s.Project.Items[0].Track.Path == a, "Rückgängig stellt die Reihenfolge her");
        s.Handle(Cmd("redo")); Check(s.Project.Items[0].Track.Path == b, "Wiederholen");
        s.Handle(Cmd("undo"));
        var list = s.Project.TrackList(null); Check(list.Contains("1. 00:00") && list.Contains("st-a") == false || list.Contains("1."), "Musikfolge enthält nummerierte Titel");
        var save = Path.Combine(Path.GetTempPath(), "st-proj.json"); s.Handle(Cmd("save", new { path = save })); s.Handle(Cmd("new")); s.Handle(Cmd("load", new { path = save }));
        Check(s.Project.Items.Count == 3, "Speichern und Laden");

        // Zeitleiste: Bausteine frei platzieren, trimmen, Blenden
        s.Handle(Cmd("new")); s.Handle(Cmd("add", new { paths = new[] { a, b } }));
        var idB = s.Project.Items[1].Id;
        s.Handle(Cmd("setStart", new { id = idB, start = 4.0 }));
        var lay = s.Project.Compile(null);
        Check(Math.Abs(lay.Clips[1].Start - 4) < 0.001 && s.Project.Items[1].Manual, "Von Hand gesetzte Startzeit gilt genau");
        Check(Math.Abs(lay.Clips[0].FadeOut - 6) < 0.01 && Math.Abs(lay.Clips[1].FadeIn - 6) < 0.01, "Blenden folgen der Überlappung (10 s − 4 s = 6 s)");
        s.Handle(Cmd("overlap", new { id = idB, seconds = 2.0 }));
        Check(Math.Abs(s.Project.Compile(null).Clips[1].Start - 8) < 0.001, "Übergang „2 s überlappen“ setzt den Start auf 8 s");
        s.Handle(Cmd("nudge", new { id = idB, by = -1.5 }));
        Check(Math.Abs(s.Project.Compile(null).Clips[1].Start - 6.5) < 0.001, "Mit Pfeiltasten verschieben (−1,5 s)");
        s.Handle(Cmd("trim", new { id = idB, cueIn = 2.0, cueOut = 10.0 }));
        Check(Math.Abs(s.Project.Compile(null).Clips[1].Length - 8) < 0.001, "Cue In/Out kürzen den Baustein");
        events.Clear(); s.Handle(Cmd("trim", new { id = idB, cueIn = 5.0, cueOut = 5.1 }));
        Check(events.Any(x => (x.GetType().GetProperty("error")?.GetValue(x) as bool? ?? false)), "Zu kurzer Ausschnitt wird abgelehnt");
        s.Handle(Cmd("fade", new { id = idB, @in = 0.5, @out = 3.0 }));
        var fl = s.Project.Compile(null); Check(Math.Abs(fl.Clips[1].FadeIn - 0.5) < 0.001 && Math.Abs(fl.Clips[1].FadeOut - 3) < 0.001, "Eigene Ein-/Ausblendung gilt");
        s.Handle(Cmd("undo")); s.Handle(Cmd("undo"));
        s.Handle(Cmd("autoArrange"));
        Check(!s.Project.Items.Any(i => i.Manual) && Math.Abs(s.Project.Compile(null).Clips[1].Start - 7) < 0.001, "Automatisch anordnen setzt alles zurück (10 s − 3 s)");
        // Export als WAV-ähnliches MP3 über PcmEncoder: Datei entsteht ohne Echtzeit
        events.Clear(); var mp3 = Path.Combine(Path.GetTempPath(), "st-out.mp3"); var sw = System.Diagnostics.Stopwatch.StartNew();
        s.Handle(Cmd("export", new { path = mp3, kbps = 128 }));
        for (int i = 0; i < 300 && !s.Busy == false; i++) Thread.Sleep(50);
        Thread.Sleep(200);
        Check(File.Exists(mp3) && new FileInfo(mp3).Length > 100000, "Export schreibt die Datei");
        Check(sw.Elapsed.TotalSeconds < 10, "Export läuft schneller als Echtzeit");
        Check(events.Any(x => x.GetType().GetProperty("type")?.GetValue(x)?.ToString() == "studio.done"), "Fertig-Meldung kommt");
        s.Handle(Cmd("add", new { paths = new[] { jingle }, kind = "jingle" }));
        Check(s.Project.Items.Any(i => i.Track.Type == "jingle"), "Jingle als Baustein");
        // Aufnahme ohne Mikrofon: verständliche Meldung statt Absturz
        events.Clear(); s.Handle(Cmd("record"));
        Check(events.Any(x => (x.GetType().GetProperty("error")?.GetValue(x) as bool? ?? false)), "Aufnahme ohne Mikrofon meldet einen Fehler");
        // Aufnahme mit Mikrofon
        var inp = e.Inputs[0]; inp.Attach(48000, 2); s.Handle(Cmd("record"));
        Check(s.Recording, "Aufnahme läuft");
        for (int i = 0; i < 50; i++) { var buf = new float[960]; for (int k = 0; k < buf.Length; k++) buf[k] = (float)(0.2 * Math.Sin(k * 0.1)); inp.Feed(buf, 480); e.Mixer.Read(new float[960], 0, 960); Thread.Sleep(10); }
        int before = s.Project.Items.Count; s.Handle(Cmd("record"));
        Check(!s.Recording && s.Project.Items.Count == before + 1 && s.Project.Items.Any(i => i.Track.Type == "voice" && i.Track.Duration > 0.2), "Aufnahme beenden fügt die Moderation ein");
        s.Dispose();
    }
}
