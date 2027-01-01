using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    /// <summary>Titel-Aktionen (Stream trennen, Aufnahme beenden) und Cue-Datei vorproduzierter Sendungen.</summary>
    static void ItemActionRegressions()
    {
        Console.WriteLine("Titel-Aktionen und Cue-Datei");
        // Cue-Datei: vom Recorder geschrieben, von CueFile gelesen
        var sheet = Recorder.CueSheet("Sendung.mp3", "mp3", new List<Tuple<double, string, string>> { Tuple.Create(0.0, "Band A", "Erster"), Tuple.Create(65.5, (string)null, "Zweiter Titel"), Tuple.Create(200.0, "Band C", "Dritter") });
        var marks = CueFile.Parse(sheet);
        Check(marks.Count == 3 && marks[1].Title == "Zweiter Titel" && Math.Abs(marks[1].Time - 65.5) < 0.02 && marks[0].Artist == "Band A", "Cue-Datei des Recorders wird wieder gelesen");
        Check(CueFile.IndexAt(marks, 0.0) == 0 && CueFile.IndexAt(marks, 65.4) == 0 && CueFile.IndexAt(marks, 65.5) == 1 && CueFile.IndexAt(marks, 999) == 2, "Marke zur aktuellen Position");
        var other = CueFile.Parse("PERFORMER \"Sammler\"\nFILE \"x.wav\" WAVE\n  TRACK 01 AUDIO\n    TITLE \"Eins\"\n    INDEX 01 00:00:00\n  TRACK 02 AUDIO\n    INDEX 01 01:30:37\n  TRACK 03 AUDIO\n    TITLE \"Ohne Zeit\"\n");
        Check(other.Count == 2 && other[1].Title == "Titel 2" && other[1].Artist == "Sammler" && Math.Abs(other[1].Time - 90.5) < 0.02, "Fremde Cue-Dateien: Interpret der Datei, Ersatztitel, Marke ohne Zeit entfällt");

        var dir = Path.Combine(Path.GetTempPath(), "rf-act-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var notices = new List<string>();
            using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false, Recorder = new RecorderConfig { Folder = dir, Format = "wav" } }, new WavDecoders(), new PcmEncoders(), false);
            e.Log.WriteFiles = false;
            e.Notice += (k, t) => notices.Add(t);
            var show = Tone("act-show", 48000, 2, 0, 4, 0, 0, 440);
            File.WriteAllText(Path.ChangeExtension(show, ".cue"), CueFile.SidecarFor(show) == null ? "" : sheet.Replace("Sendung.mp3", Path.GetFileName(show)));
            var end = Tone("act-ende", 48000, 2, 0, 2, 0, 0, 880);
            var a = e.MakeItem(show); var b = e.MakeItem(end); b.EndStream = true; b.EndRecording = true;
            e.Insert(-1, new[] { a, b }); e.Pump();
            e.Recorder.Start();
            e.StartPlayer(e.A);
            RunPeak(e.Mixer, 0.2); e.Pump();
            Check(e.A.CueMarks != null && e.A.CueMarks.Count == 3 && e.A.CueIndex == 0, "Cue-Datei neben der Aufnahme wird beim Start gelesen, erste Marke gilt sofort");
            Check(e.Recorder.Running, "Aufnahme läuft vor dem Signaltitel");
            e.StartPlayer(e.B); e.Pump();
            Check(!e.Recorder.Running, "Titel mit „Aufnahme beenden“ beendet die Aufnahme beim Start");
            Check(notices.Any(n => n.Contains("Aufnahme beendet")) && notices.Any(n => n.Contains("Stream")), "Beide Aktionen werden angesagt (auch wenn kein Stream verbunden war)");
            e.Recorder.Stop();
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
