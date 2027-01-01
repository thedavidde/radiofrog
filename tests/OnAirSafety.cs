using System.Collections.Generic;
using System.IO;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    /// <summary>Auto-Weiter im Assist-Modus und Stille-Alarm bei laufender Aufnahme.</summary>
    static void OnAirSafetyRegressions()
    {
        System.Console.WriteLine("Auto-Weiter und Stille-Alarm");
        var notices = new List<string>();
        var s = new Settings { AutoAnalyze = false, Normalize = false, Agc = false, SilenceSeconds = 3 };
        using var e = new Engine(48000, s, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        e.Notice += (k, t) => notices.Add(k + ":" + t);
        var a = Tone("an-a", 48000, 2, 0, 2, 0, 0); var b = Tone("an-b", 48000, 2, 0, 2, 0, 0); var c = Tone("an-c", 48000, 2, 0, 2, 0, 0);
        var items = new[] { e.MakeItem(a), e.MakeItem(b), e.MakeItem(c) }.ToList();
        e.Insert(-1, items);
        e.ExecuteNow("PLAYLIST 1 NEXT"); e.Pump();
        Check(e.ExecuteNow("AUTONEXT ON") && e.AutoNext, "AUTONEXT ON schaltet Auto-Weiter ein");
        for (int i = 0; i < 200 && items[1].State != ItemState.Playing; i++) { Run(e.Mixer, 0.02); e.Pump(); }
        Check(items[1].State == ItemState.Playing && !e.Automation && !e.AutoNext, "Auto-Weiter startet genau den nächsten Titel und geht wieder aus");
        for (int i = 0; i < 300 && items[1].State == ItemState.Playing; i++) { Run(e.Mixer, 0.02); e.Pump(); }
        Run(e.Mixer, 0.5); e.Pump();
        Check(items[2].State != ItemState.Playing, "Danach kein weiterer automatischer Start (Assist)");

        // Stille-Alarm: Aufnahme läuft, nichts auf Sendung
        s.Recorder = new RecorderConfig { Folder = Path.Combine(Dir, "rec-silence"), Format = "wav" }; e.ApplySettings();
        e.ExecuteNow("RECORD ON");
        for (int i = 0; i < 20; i++) { Run(e.Mixer, 0.25); e.Pump(); }
        Check(e.SilenceAlarmSeconds >= 3 && notices.Any(n => n.StartsWith("error:") && n.Contains("Stille")), "Stille-Alarm nach 3 s Stille bei laufender Aufnahme");
        e.ExecuteNow("PLAYLIST 1 NEXT");
        for (int i = 0; i < 10; i++) { Run(e.Mixer, 0.05); e.Pump(); }
        Check(e.SilenceAlarmSeconds == 0 && notices.Any(n => n.Contains("wieder da")), "Alarm endet, sobald wieder Ton auf Sendung ist");
        e.ExecuteNow("RECORD OFF");

        // Stille-Retter: nur mit verbundenem Encoder; leere Playlist → Titel aus dem Musikordner
        var folder = Path.Combine(Dir, "rescue-music"); Directory.CreateDirectory(folder);
        File.Copy(Tone("rescue-song", 48000, 2, 0, 4, 0, 0), Path.Combine(folder, "rettung.wav"), true);
        s.AutoFillFolder = folder; s.SilenceRescue = true; s.SilenceRescueSeconds = 5; e.ApplySettings();
        e.ExecuteNow("PLAYLIST 1 STOP"); e.Playlist.Clear(); e.Pump();
        for (int i = 0; i < 30; i++) { Run(e.Mixer, 0.25); e.Pump(); }
        Check(!e.Players.Any(p => p.State == PlayerState.Playing), "Ohne Encoder startet der Stille-Retter nichts");
        e.TestEncoderOnline = () => true;
        for (int i = 0; i < 30 && !e.Players.Any(p => p.State == PlayerState.Playing); i++) { Run(e.Mixer, 0.25); e.Pump(); }
        Check(e.Players.Any(p => p.State == PlayerState.Playing && p.Item?.Track.Path?.EndsWith("rettung.wav") == true) && notices.Any(n => n.Contains("Stille-Retter")), "Stille-Retter legt bei leerer Playlist einen Titel dazu und startet ihn");
        e.TestEncoderOnline = null;
    }
}
