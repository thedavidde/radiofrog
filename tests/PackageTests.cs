using System;
using System.Collections.Generic;
using System.Linq;
using Radiofrog.Core;

static partial class T
{
    sealed class SenderProbe : ISenderTap
    {
        public string SenderId { get; set; }
        public double Peak;
        public void Write(float[] buf, int count) { for (int i = 0; i < count; i++) Peak = Math.Max(Peak, Math.Abs(buf[i])); }
    }

    static void PackageRegressions()
    {
        Console.WriteLine("Soundpaket");
        var s = new Settings { AutoAnalyze = false, Normalize = false, Agc = false, Limiter = false };
        s.Streams.Clear();
        s.Streams.Add(new StreamConfig { Id = "tlr", Name = "TechLiveRadio", Enabled = false });
        s.Streams.Add(new StreamConfig { Id = "d1", Name = "Hitradio D1", Enabled = false });
        using var e = new Engine(48000, s, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        var jt = Tone("pk-tlr", 48000, 2, 0, 1.0, 0, 0, 440, 0.2);
        var jd = Tone("pk-d1", 48000, 2, 0, 1.0, 0, 0, 440, 0.6);
        var lang = Tone("pk-lang", 48000, 2, 0, 2.0, 0, 0, 440, 0.6);
        var pkg = e.CreatePackage("Endlich Montag Jingle", new Dictionary<string, string> { ["tlr"] = jt, ["d1"] = jd }, out var err);
        Check(pkg != null && err == null && pkg.Track.IsPackage && pkg.Track.Path == jt, "Soundpaket mit zwei gleich langen Dateien wird angelegt");
        Check(e.CreatePackage("x", new Dictionary<string, string> { ["tlr"] = jt }, out err) == null, "Ein Sender allein ist kein Soundpaket");

        var main = e.MakeItem(Tone("pk-main", 48000, 2, 0, 3, 0, 0, 440, 0.4));
        e.Insert(-1, new[] { pkg, main }); e.Pump();
        var tl = new SenderProbe { SenderId = "tlr" }; var d1 = new SenderProbe { SenderId = "d1" }; var other = new SenderProbe { SenderId = "x" };
        e.Mixer.AddTap(tl); e.Mixer.AddTap(d1); e.Mixer.AddTap(other);
        e.ExecuteNow("PLAYLIST 1 NEXT"); e.Pump();
        var buf = new float[4800 * 2];
        for (int i = 0; i < 8; i++) e.Mixer.Read(buf, 0, buf.Length); // 0,8 s des Pakets
        Check(Math.Abs(tl.Peak - 0.2) < 0.02 && Math.Abs(d1.Peak - 0.6) < 0.02, "Jeder Sender hört nur seine eigene Datei (0,2 / 0,6)");
        Check(Math.Abs(other.Peak - 0.2) < 0.02, "Ein Abgriff ohne eigene Datei hört die Hauptdatei");
        Check(pkg.Track.Display != null && e.Players.Any(p => p.Item == pkg), "Paket läuft wie ein normaler Eintrag");

        // unterschiedlich lang: TechLiveRadio 1 s, Hitradio D1 2 s → D1 spielt seine Datei zu Ende, danach zeitversetzt
        var e2 = e; e2.Mixer.RemoveTap(tl); e2.Mixer.RemoveTap(d1);
        using var f = new Engine(48000, s, new WavDecoders(), new PcmEncoders(), false);
        f.Log.WriteFiles = false;
        var longPkg = f.CreatePackage("Lang", new Dictionary<string, string> { ["tlr"] = jt, ["d1"] = lang }, out err);
        Check(longPkg != null && longPkg.Track.Path == jt, "Verschieden lange Dateien sind erlaubt, die kürzeste bestimmt, wann das Programm weitergeht");
        var prog = f.MakeItem(Tone("pk-prog", 48000, 2, 0, 5, 0, 0, 440, 0.4));
        f.Insert(-1, new[] { longPkg, prog }); f.Pump();
        var t2 = new SenderProbe { SenderId = "tlr" }; var d2 = new SenderProbe { SenderId = "d1" };
        f.Mixer.AddTap(t2); f.Mixer.AddTap(d2);
        f.ExecuteNow("PLAYLIST 1 NEXT"); f.Pump();
        for (int i = 0; i < 8; i++) f.Mixer.Read(buf, 0, buf.Length);
        Check(Math.Abs(t2.Peak - 0.2) < 0.02 && Math.Abs(d2.Peak - 0.6) < 0.02, "Im Paket hört jeder Sender seine Datei");
        t2.Peak = d2.Peak = 0;
        for (int i = 0; i < 4; i++) f.Mixer.Read(buf, 0, buf.Length);// bis 1,2 s: Paket (1 s) ist vorbei
        f.Pump();
        Check(d2.Peak > 0.5, "Hitradio D1 spielt seine längere Datei zu Ende");
        var delays = f.Mixer.DelaySeconds();
        Check(delays.TryGetValue("d1", out var dsec) && dsec > 0.9 && dsec < 1.1, "Hitradio D1 meldet eine Sekunde Zeitversatz (2 s statt 1 s Datei), gemessen " + dsec);
        f.CatchUpSenders();
        t2.Peak = d2.Peak = 0;
        f.Mixer.Read(buf, 0, buf.Length);
        Check(f.Mixer.DelaySeconds()["d1"] < 0.01, "Aufholen verwirft den Versatz");
    }
}
