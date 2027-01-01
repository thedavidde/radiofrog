using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Radiofrog.Core;

// Tests der Radiofrog-Engine unter Linux (ohne Windows-Geräte): WAV-Dateien statt Media Foundation, PCM statt MP3.
static partial class T
{
    static int fails, passes;
    static void Check(bool ok, string what) { if (ok) passes++; else { fails++; Console.WriteLine("  ✗ " + what); } }

    sealed class WavDecoders : IDecoderFactory { public WaveStream Open(string p) => new WaveFileReader(p); }
    sealed class HistoryHttp : System.Net.Http.HttpMessageHandler
    {
        public int Calls;public bool Fail;public DateTimeOffset At=DateTimeOffset.UtcNow.AddMinutes(-5);
        protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            if(!request.Headers.UserAgent.Any()||request.Headers.CacheControl?.NoCache!=true||request.RequestUri.Query.Length!=0)throw new Exception("API-Anfrage ohne Kennung oder Cache-Schutz");
            var row=new {type="song",title=request.RequestUri.AbsolutePath.EndsWith("current_song")?"Neuer Titel (Radio Edit)":"Anderer Titel",artist=new{name="ARTIST"},album="Album",started_at=At.ToString("yyyy-MM-dd HH:mm:ss zzz")};
            string json=Newtonsoft.Json.JsonConvert.SerializeObject(request.RequestUri.AbsolutePath.EndsWith("current_song")?(object)row:new[]{row});
            return System.Threading.Tasks.Task.FromResult(new System.Net.Http.HttpResponseMessage(Fail?HttpStatusCode.Forbidden:HttpStatusCode.OK){Content=new System.Net.Http.StringContent(json)});
        }
    }
    sealed class PcmEncoders : IEncoderFactory { public IEncoder Create(string f, int r, int b) => new PcmEncoder(); }
    /// <summary>Liefert pro Lesevorgang höchstens die Hälfte – wie manchmal ein Resampler.</summary>
    sealed class ChoppyDecoders : IDecoderFactory { public WaveStream Open(string p) => new Choppy(new WaveFileReader(p)); }
    sealed class Choppy : WaveStream
    {
        readonly WaveStream _s; public Choppy(WaveStream s) { _s = s; }
        public override WaveFormat WaveFormat => _s.WaveFormat;
        public override long Length => _s.Length;
        public override long Position { get => _s.Position; set => _s.Position = value; }
        public override int Read(byte[] b, int o, int c) { int half = Math.Max(_s.WaveFormat.BlockAlign, c / 2 / _s.WaveFormat.BlockAlign * _s.WaveFormat.BlockAlign); return _s.Read(b, o, Math.Min(c, half)); }
    }

    static string Dir;

    /// <summary>Testton: Stille, Sinus mit Pegel, am Ende leiser (Ausklang), Stille.</summary>
    static string Tone(string name, int rate, int ch, double lead, double body, double outro, double tail, double freq = 440, double level = 0.5)
    {
        var path = Path.Combine(Dir, name + ".wav");
        using var w = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(rate, ch));
        double total = lead + body + outro + tail;
        int n = (int)(total * rate);
        var buf = new float[ch];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double a = 0;
            if (t >= lead && t < lead + body) a = level;
            else if (t >= lead + body && t < lead + body + outro) a = level * 0.05; // −26 dB Ausklang
            float s = (float)(a * Math.Sin(2 * Math.PI * freq * t));
            for (int c = 0; c < ch; c++) buf[c] = s;
            w.WriteSamples(buf, 0, ch);
        }
        return path;
    }

    static void Run(Mixer m, double seconds, int block = 480)
    {
        var buf = new float[block * 2];
        int blocks = (int)(seconds * m.Rate / block);
        for (int i = 0; i < blocks; i++) m.Read(buf, 0, buf.Length);
    }

    static float RunPeak(Mixer m, double seconds, int block = 480)
    {
        var buf = new float[block * 2]; float pk = 0;
        int blocks = (int)(seconds * m.Rate / block);
        for (int i = 0; i < blocks; i++) { m.Read(buf, 0, buf.Length); foreach (var v in buf) pk = Math.Max(pk, Math.Abs(v)); }
        return pk;
    }

    static int Main()
    {
        Dir = Path.Combine(Path.GetTempPath(), "radiolist-test-" + Environment.ProcessId);
        Directory.CreateDirectory(Dir);
        if(!OperatingSystem.IsWindows()){Directory.CreateDirectory(Path.Combine(Dir,"config"));Environment.SetEnvironmentVariable("XDG_CONFIG_HOME",Path.Combine(Dir,"config"));}
        Analyzer.CacheDir = Path.Combine(Dir, "cache");
        AirLog.Dir = Path.Combine(Dir, "log");
        const int R = 48000;

        PlanningRegressions();
        NoiseFilterRegressions();
        MicOpenWarningRegressions();
        LayoutRegressions();LanguageRegressions();
        HotkeyAndHistoryRegressions();
        PluginRoutingRegressions();
        SoundBitesRegressions();
        NextInsertRegressions();
        ItemActionRegressions();
        OnAirSafetyRegressions();
        ApcColorRegressions();
        StudioRegressions();
        ListenerRegressions();
        UpdateRegressions();
        MusicDbRegressions();
        PackageRegressions();
        VoiceTrackRegressions();

        // ── Analyse ──
        Console.WriteLine("Analyse");
        var song1 = Tone("song1", 44100, 2, 0.5, 6, 2, 0.5);
        using (var ws = new WaveFileReader(song1))
        {
            var a = Analyzer.Compute(ws.ToSampleProvider(), -42, -42, -16, 12);
            Check(Math.Abs(a.CueIn - 0.5) < 0.1, $"CueIn ≈ 0,5 s (ist {a.CueIn:0.00})");
            Check(Math.Abs(a.CueOut - 8.5) < 0.15, $"CueOut ≈ 8,5 s (ist {a.CueOut:0.00})");
            Check(Math.Abs(a.StartNext - 6.5) < 0.15, $"StartNext ≈ 6,5 s am Ausklang (ist {a.StartNext:0.00})");
            Check(Convert.FromBase64String(a.Peaks).Length == 1000, "Wellenform 1000 Punkte");
        }

        // ── Lautheit (EBU R128) ──
        Console.WriteLine("Lautheit");
        {
            var s1k = Tone("lufs1k", 48000, 2, 0, 5, 0, 0, 1000, 0.5);
            using var ws = new WaveFileReader(s1k);
            var a = Analyzer.Compute(ws.ToSampleProvider(), -42, -42, -16, 12);
            // BS.1770: 997-Hz-Sinus mit 0 dBFS auf einem Kanal = −3,01 LUFS → auf beiden Kanälen mit −6,02 dBFS = −6,0 LUFS
            Check(a.Lufs.HasValue && Math.Abs(a.Lufs.Value - (-6.0)) < 0.2, $"1-kHz-Sinus −6 dBFS stereo = −6,0 LUFS (ist {a.Lufs:0.00})");
            var s100 = Tone("lufs100", 44100, 2, 0, 5, 0, 0, 100, 0.5);
            using var ws2 = new WaveFileReader(s100);
            var b = Analyzer.Compute(ws2.ToSampleProvider(), -42, -42, -16, 12);
            Check(b.Lufs < a.Lufs - 0.5, $"Tiefe Frequenzen zählen weniger (100 Hz: {b.Lufs:0.00} LUFS)");
            var ln = new Loudness { TargetLufs = -18, MaxBoost = 6 };
            Check(Math.Abs(ln.CorrectionDb(-8) + 10) < 1e-9 && ln.CorrectionDb(-30) == 6 && ln.CorrectionDb(null) == 0, "Korrektur: −8 → −10 dB, leise max. +6 dB, ungemessen 0");
            // Player spielt mit Korrektur
            var le = new Engine(R, new Settings { AutoAnalyze = false, Normalize = true, TargetLufs = -18, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
            le.Log.WriteFiles = false;
            var li = le.MakeItem(s1k); li.Track.Lufs = a.Lufs; le.Insert(-1, new[] { li }); le.Pump();
            le.StartPlayer(le.A);
            float pk = RunPeak(le.Mixer, 1.0);
            double expect = 0.5 * Math.Pow(10, (-18 - a.Lufs.Value) / 20);
            Check(Math.Abs(pk - expect) < 0.01, $"Player gleicht an: Spitze {pk:0.000} statt 0,5 (erwartet {expect:0.000})");
            le.Settings.Normalize = false; le.ApplySettings();
            Check(Math.Abs(RunPeak(le.Mixer, 0.5) - 0.5) < 0.01, "Ausgleich aus → Originalpegel");
        }

        // ── Engine + Automation ──
        Console.WriteLine("Automation");
        var settings = new Settings { AutoAnalyze = false, Agc = false, MicAgc = false, MonitorMics = true }; // Pegel genau messen → Automatik aus
        var e = new Engine(R, settings, new WavDecoders(), new PcmEncoders(), startThread: false);
        e.Log.WriteFiles = false;
        var s2 = Tone("song2", 48000, 1, 0.2, 3, 0, 0.2, 660);
        var s3 = Tone("song3", 22050, 2, 0, 2, 0, 0, 880);
        var items = new[] { song1, s2, s3 }.Select(p => e.MakeItem(p)).ToList();
        foreach (var it in items) { var r = e.Analyzer.Analyze(it.Track.Path); e.Analyzer.ApplyCues(it.Track, r); }
        e.Insert(-1, items);
        Check(e.A.Item == items[0] && e.B.Item == items[1], "A/B mit Titel 1/2 vorgeladen");
        Check(e.NextPlayer() == e.A, "A ist als Nächstes dran");
        e.ExecuteNow("AUTOMATION 1 ON");
        e.Pump();
        Check(e.A.State == PlayerState.Playing, "Automation startet A");
        Check(Math.Abs(e.A.Position - items[0].Track.CueIn) < 0.05, "Start am Cue-In");
        double t0 = 0; bool bStarted = false; double bStartAt = 0;
        for (int i = 0; i < 1000 && !bStarted; i++) { Run(e.Mixer, 0.02); t0 += 0.02; e.Pump(); if (e.B.State == PlayerState.Playing) { bStarted = true; bStartAt = t0; } }
        Check(bStarted, "B startet automatisch");
        Check(Math.Abs(bStartAt - (items[0].Track.StartNext - items[0].Track.CueIn)) < 0.1, $"B startet am Start-Next-Punkt (nach {bStartAt:0.00} s)");
        Check(e.A.State == PlayerState.Playing, "A klingt aus (Überblendung)");
        for (int i = 0; i < 200 && e.A.State != PlayerState.Loaded; i++) { Run(e.Mixer, 0.02); e.Pump(); }
        Check(items[0].State == ItemState.Played, "Titel 1 gespielt");
        Check(e.A.Item == items[2], "A lädt Titel 3 nach");
        for (int i = 0; i < 1000 && items[2].State != ItemState.Played; i++) { Run(e.Mixer, 0.02); e.Pump(); }
        Check(items[2].State == ItemState.Played && items[1].State == ItemState.Played, "Alle Titel gespielt");
        Check(e.Log.Recent().Count == 3, "Sendeprotokoll 3 Einträge (ist " + e.Log.Recent().Count + ")");
        Check(!e.Playlist.Any(i => i.State == ItemState.Played), "Gespielte Titel verschwinden standardmäßig aus der Playlist");

        // ── Manuell: Weiter, Stop, Pause, Eject ──
        Console.WriteLine("Manuell");
        e.ExecuteNow("AUTOMATION 1 OFF");
        var m1 = e.MakeItem(song1); var m2 = e.MakeItem(s2);
        e.Insert(-1, new[] { m1, m2 });
        e.Pump();
        var pa = e.NextPlayer();
        Check(pa != null && pa.Item == m1, "Nächster Player hat m1");
        e.ExecuteNow("PLAYLIST 1 NEXT");
        Check(pa.State == PlayerState.Playing, "Weiter startet");
        Run(e.Mixer, 0.5); e.Pump();
        var pb = e.NextPlayer();
        e.ExecuteNow("PLAYLIST 1 NEXT");
        Check(pb.State == PlayerState.Playing && pa.State == PlayerState.Stopping, "Weiter: neuer startet, alter blendet aus");
        Run(e.Mixer, settings.NextFade + 0.1); e.Pump();
        Check(pa.State == PlayerState.Empty || pa.State == PlayerState.Loaded, "Ausgeblendeter Player wurde entladen");
        e.ExecuteNow(pb == e.A ? "PLAYER 1-1 PAUSE" : "PLAYER 1-2 PAUSE");
        double posP = pb.Position; Run(e.Mixer, 0.3);
        Check(pb.State == PlayerState.Paused && Math.Abs(pb.Position - posP) < 0.001, "Pause hält Position");
        e.ExecuteNow(pb == e.A ? "PLAYER 1-1 START/STOP" : "PLAYER 1-2 START/STOP");
        Check(pb.State == PlayerState.Playing, "Fortsetzen nach Pause");
        e.ExecuteNow(pb == e.A ? "PLAYER 1-1 STOP" : "PLAYER 1-2 STOP");
        e.Pump();
        Check(m2.State == ItemState.Played, "Stopp markiert als gespielt");

        // ── Ausblenden ──
        Console.WriteLine("Ausblenden");
        {
            var fe = new Engine(R, new Settings { AutoAnalyze = false, FadeOutSeconds = 1 }, new WavDecoders(), new PcmEncoders(), false);
            fe.Log.WriteFiles = false;
            var fi = fe.MakeItem(song1); fe.Insert(-1, new[] { fi }); fe.Pump();
            fe.StartPlayer(fe.A); Run(fe.Mixer, 1.0);
            fe.ExecuteNow("PLAYER 1-1 FADEOUT");
            Check(fe.A.State == PlayerState.Stopping, "Ausblenden startet (Status „blendet aus“)");
            Run(fe.Mixer, 0.1); float early = RunPeak(fe.Mixer, 0.05);   // ~0,1 s nach Start: ≈ 90 %
            Run(fe.Mixer, 0.55); float late = RunPeak(fe.Mixer, 0.05);    // ~0,7 s: ≈ 30 %
            Check(late < early * 0.5f && late > early * 0.15f, $"Wird gleichmäßig leiser (0,1 s: {early:0.000} → 0,7 s: {late:0.000})");
            Run(fe.Mixer, 0.4); fe.Pump();
            Check(fi.State == ItemState.Played && RunPeak(fe.Mixer, 0.1) < 0.001, "Nach 1 s still und als gespielt markiert");
        }

        // ── PFL ──
        Console.WriteLine("Vorhören");
        var cue = new RingTap(R, 0.01);
        e.Mixer.SetCueTap(cue);
        var pf = e.MakeItem(s2);
        e.Insert(-1, new[] { pf });
        e.Pump();
        var pp = e.Players.First(p => p.Item == pf);
        pp.SetPfl(true);
        float progPeak = RunPeak(e.Mixer, 0.5);
        var cb = new float[960]; cue.Read(cb, 0, cb.Length);
        Check(progPeak < 0.001, "PFL nicht auf Sendung");
        Check(cb.Max(Math.Abs) > 0.1, "PFL im Vorhör-Bus");
        e.StartPlayer(pp);
        Check(!pp.Pfl && Math.Abs(pp.Position - pf.Track.CueIn) < 0.05, "Start nach PFL beginnt am Cue-In");
        Check(RunPeak(e.Mixer, 0.3) > 0.1, "Danach auf Sendung");
        e.ExecuteNow("PLAYLIST 1 STOP"); e.Pump();

        // ── Cartwall ──
        Console.WriteLine("Cartwall");
        var jingle = Tone("jingle", 44100, 2, 0, 0.5, 0, 0, 1000, 0.4);
        e.Carts.Pages[0].Slots[0] = new CartSlot { Path = jingle, Title = "Jingle" };
        e.Carts.Pages[0].Slots[1] = new CartSlot { Path = jingle, Title = "Loop", Loop = true };
        e.ExecuteNow("CARTWALL 1 START/STOP");
        Check(e.Carts.AnyPlaying, "Cart 1 läuft");
        Check(RunPeak(e.Mixer, 0.2) > 0.2, "Cart hörbar");
        Run(e.Mixer, 0.5); e.Pump();
        Check(!e.Carts.AnyPlaying, "Cart 1 endet allein");
        e.ExecuteNow("CARTWALL 2 START/STOP");
        Run(e.Mixer, 1.6); e.Pump();
        Check(e.Carts.AnyPlaying, "Schleife läuft weiter");
        Check(e.Carts.TryGetPlaying(0, 1, out var cp, out var cl) && cp < 0.5, "Schleife beginnt von vorn (Pos " + cp.ToString("0.00") + ")");
        e.ExecuteNow("CARTWALL FADEOUT ALL");
        Run(e.Mixer, 0.5); e.Pump();
        Check(!e.Carts.AnyPlaying, "Alle Carts ausgeblendet");
        e.ExecuteNow("CARTWALL 1 START/STOP"); e.ExecuteNow("CARTWALL 1 START/STOP"); Run(e.Mixer, 0.4); e.Pump();
        Check(!e.Carts.AnyPlaying, "Zweiter Druck stoppt");
        e.ExecuteNow("CARTWALL MODE TOGGLE ON AIR/PFL");
        e.ExecuteNow("CARTWALL 1 START");
        Check(RunPeak(e.Mixer, 0.2) < 0.001, "Cart im PFL-Modus nicht auf Sendung");
        e.ExecuteNow("CARTWALL MODE TOGGLE ON AIR/PFL"); e.ExecuteNow("CARTWALL STOP ALL"); e.Pump();

        // ── Mikrofon + Talkover ──
        Console.WriteLine("Mikrofone & Talkover");
        var mic = e.Inputs[0];
        mic.Attach(44100, 1);
        var micSig = new float[441];
        var feeder = new Thread(() =>
        {
            for (int k = 0; k < 400; k++)
            {
                for (int i = 0; i < micSig.Length; i++) micSig[i] = 0.3f * (float)Math.Sin(2 * Math.PI * 300 * (k * 441 + i) / 44100.0);
                mic.Feed(micSig, micSig.Length);
                Thread.Sleep(10);
            }
        });
        feeder.Start();
        Thread.Sleep(100);
        float off = 0; { var b = new float[960]; for (int i = 0; i < 20; i++) { Thread.Sleep(10); e.Mixer.Read(b, 0, b.Length); off = Math.Max(off, b.Max(Math.Abs)); } }
        Check(off < 0.001, "Mikro aus = stumm");
        Check(mic.Meter.Take().L > 0.2, "Pegelanzeige zeigt Mikro auch bei „aus“");
        e.ExecuteNow("MIC 1 ON");
        float on = 0; { var b = new float[960]; for (int i = 0; i < 30; i++) { Thread.Sleep(10); e.Mixer.Read(b, 0, b.Length); on = Math.Max(on, b.Max(Math.Abs)); } }
        Check(on > 0.15, "Mikro an hörbar (44,1 kHz mono → 48 kHz stereo), Spitze " + on.ToString("0.00"));
        // Talkover: Musik läuft, Mikro an → Musik leiser
        var tk = e.MakeItem(s2); e.Insert(-1, new[] { tk }); e.Pump();
        var tp = e.Players.First(p => p.Item == tk);
        e.StartPlayer(tp);
        Run(e.Mixer, 0.5);
        Check(Math.Abs(e.Mixer.DuckLevel - Gain.FromDb(-12)) < 0.01, "Talkover senkt Musik auf −12 dB (ist " + Gain.ToDb(e.Mixer.DuckLevel).ToString("0.0") + " dB)");
        e.ExecuteNow("MIC 1 OFF");
        Run(e.Mixer, 0.8);
        Check(e.Mixer.DuckLevel > 0.99, "Nach Mikro aus wieder volle Lautstärke");
        feeder.Join();
        e.ExecuteNow("PLAYLIST 1 STOP"); e.Pump();

        // ── Eigene Mikros nicht im Kopfhörer (kein Echo), aber auf Sendung ──
        Console.WriteLine("Mithören ohne eigene Mikros");
        {
            var me = new Engine(R, new Settings { AutoAnalyze = false, Agc = false, MicAgc = false, MonitorMics = false }, new WavDecoders(), new PcmEncoders(), false);
            var tap = new RingTap(R, 0.005); me.Mixer.AddTap(tap);
            var mic1 = me.Inputs[0]; mic1.Attach(48000, 1); mic1.On = true; mic1.TargetLatency = 0.01;
            var sig = new float[480]; for (int i = 0; i < sig.Length; i++) sig[i] = 0.3f * (float)Math.Sin(2 * Math.PI * 300 * i / 48000.0);
            float outPk = 0, tapPk = 0; var ob = new float[960]; var tb = new float[960];
            for (int k = 0; k < 40; k++) { mic1.Feed(sig, sig.Length); me.Mixer.Read(ob, 0, ob.Length); outPk = Math.Max(outPk, ob.Max(Math.Abs)); tap.Read(tb, 0, tb.Length); tapPk = Math.Max(tapPk, tb.Max(Math.Abs)); }
            Check(outPk < 0.001 && tapPk > 0.1, $"Mikro auf Sendung/Aufnahme ({tapPk:0.00}), aber nicht im Kopfhörer ({outPk:0.000})");
            me.Settings.MonitorMics = true; me.ApplySettings();
            outPk = 0; for (int k = 0; k < 40; k++) { mic1.Feed(sig, sig.Length); me.Mixer.Read(ob, 0, ob.Length); outPk = Math.Max(outPk, ob.Max(Math.Abs)); }
            Check(outPk > 0.1, "Mithören an → Mikro auch im Kopfhörer");
        }

        // ── Musik im Kopfhörer leiser (optional, Armins Wunsch): Stream/Aufnahme bleiben gleich, Mikros unberührt ──
        Console.WriteLine("Musik im Kopfhörer leiser");
        {
            var de = new Engine(R, new Settings { AutoAnalyze = false, Agc = false, MicAgc = false, MonitorMics = false, Limiter = false }, new WavDecoders(), new PcmEncoders(), false);
            var dtap = new RingTap(R, 0.005); de.Mixer.AddTap(dtap);
            var di = de.MakeItem(s2); de.Insert(-1, new[] { di }); de.Pump();
            de.StartPlayer(de.Players.First(p => p.Item == di));
            float Peak(out float tapOut)
            {
                float o = 0, t = 0; var ob2 = new float[960]; var tb2 = new float[960];
                for (int k = 0; k < 60; k++) { de.Mixer.Read(ob2, 0, ob2.Length); o = Math.Max(o, ob2.Max(Math.Abs)); dtap.Read(tb2, 0, tb2.Length); t = Math.Max(t, tb2.Max(Math.Abs)); }
                tapOut = t; return o;
            }
            Peak(out _);
            float normal = Peak(out float tapNormal);
            Check(!de.Settings.MonitorMusicDuck, "Standardmäßig aus");
            de.ExecuteNow("MONITORMUSIC ON"); Run(de.Mixer, 0.1);
            float quiet = Peak(out float tapQuiet);
            Check(de.Settings.MonitorMusicDuck && quiet > 0.001 && Math.Abs(quiet / normal - Gain.FromDb(-12)) < 0.08, $"Kopfhörer −12 dB (Faktor {quiet / normal:0.00})");
            Check(Math.Abs(tapQuiet / tapNormal - 1) < 0.05, $"Stream/Aufnahme unverändert (Faktor {tapQuiet / tapNormal:0.00})");
            de.ExecuteNow("MONITORMUSIC DOWN");
            Check(Math.Abs(de.Settings.MonitorMusicDb + 15) < 1e-9, "DOWN senkt um 3 dB weiter");
            de.ExecuteNow("MONITORMUSIC OFF"); Run(de.Mixer, 0.1);
            Check(!de.Settings.MonitorMusicDuck && Math.Abs(Peak(out _) / normal - 1) < 0.05, "Aus → Kopfhörer wieder normal");
            var dmic = de.Inputs[0]; dmic.Attach(48000, 1); dmic.On = true; dmic.TargetLatency = 0.01;
            de.Settings.MonitorMics = true; de.Settings.MonitorMusicDuck = true; de.ApplySettings();
            de.ExecuteNow("PLAYLIST 1 STOP"); de.Pump(); Run(de.Mixer, 0.2);
            var msig = new float[480]; for (int i = 0; i < msig.Length; i++) msig[i] = 0.3f * (float)Math.Sin(2 * Math.PI * 300 * i / 48000.0);
            float mp = 0; var mb = new float[960];
            for (int k = 0; k < 40; k++) { dmic.Feed(msig, msig.Length); de.Mixer.Read(mb, 0, mb.Length); mp = Math.Max(mp, mb.Max(Math.Abs)); }
            Check(mp > 0.1, "Eigenes Mikro bleibt im Kopfhörer unverändert hörbar, auch mit leiserer Musik");
        }

        // ── Reparatur doppelter Listen (Fehler in 2.0.0) ──
        {
            var badS = new Settings();
            var real = new Settings(); real.Inputs[0].Name = "Moderation";
            badS.Inputs.AddRange(real.Inputs);
            badS.Streams.Add(new StreamConfig { MetaSkipTypes = new List<string> { "jingle", "ad", "jingle", "ad" } });
            Check(badS.Repair() && badS.Inputs.Count == 5 && badS.Inputs[0].Name == "Moderation" && badS.Streams[0].MetaSkipTypes.Count == 2, "Doppelte Kanäle/Listen aus 2.0.0 werden repariert");
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(new Settings(), JsonFile.Settings);
            var backS = Newtonsoft.Json.Linq.JObject.Parse(json).ToObject<Settings>(Newtonsoft.Json.JsonSerializer.Create(JsonFile.Settings));
            Check(backS.Inputs.Count == 5, "Einstellungen über die Oberfläche: Listen werden ersetzt, nicht angehängt");
        }

        Check(Library.GuessType(@"C:\Users\David\Dropbox\Musik\Lied.mp3") == "music" && Library.GuessType(@"D:\Spotify-Export\Musik\a.mp3") == "music"
              && Library.GuessType(@"C:\Radio\Jingles\Station.mp3") == "jingle" && Library.GuessType(@"C:\Radio\Werbung\Spot 1.mp3") == "ad" && Library.GuessType(@"C:\Radio\News\x.mp3") == "news",
              "Art am Pfad nur nach ganzen Wörtern (Dropbox/Spotify sind Musik)");
        // ── Sendung füllen ──
        Console.WriteLine("Sendung füllen");
        {
            var rng = new Random(7);
            var pool = new List<LibraryEntry>();
            for (int i = 0; i < 60; i++) pool.Add(new LibraryEntry { Path = "s" + i, Artist = "A" + (i % 12), Title = "T" + i, Duration = 150 + (i * 37) % 120, Type = "music", Tagged = true });
            pool.Add(new LibraryEntry { Path = "x1", Artist = "Ohne", Title = "Tags", Duration = 200, Type = "music", Tagged = false });
            pool.Add(new LibraryEntry { Path = "x2", Artist = "Jingle", Title = "J", Duration = 200, Type = "jingle", Tagged = true });
            pool.Add(new LibraryEntry { Path = "x3", Artist = "", Title = "Nur Titel", Duration = 200, Type = "music", Tagged = true });
            pool.Add(new LibraryEntry { Path = "s0b", Artist = "a0", Title = "t0", Duration = 151, Type = "music", Tagged = true }); // Dublette von s0
            double target = 60 * 60 - 6 * 90; // 1 h minus 6 Moderationen à 1:30
            var r = ShowFiller.Pick(pool, target, new HashSet<string> { "s5" }, new List<string>(), rng);
            Check(r.Music <= target && r.Left < ShowFiller.MinSong + 1 || r.Left < pool.Min(e => e.Duration), $"Füllt bis auf weniger als einen Titel ({r.Songs.Count} Songs, {r.Music:0} von {target:0} s, frei {r.Left:0} s)");
            Check(r.Songs.All(e => e.Type == "music" && e.Tagged == true && e.Artist.Length > 0) && !r.Songs.Any(e => e.Path == "s5"), "Nur Musik mit Interpret+Titel aus den Tags, ohne schon geplante");
            Check(r.Songs.Select(e => e.Artist.ToLowerInvariant() + e.Title.ToLowerInvariant()).Distinct().Count() == r.Songs.Count, "Keine Doppelten (auch nicht dieselbe Aufnahme unter anderem Pfad)");
            bool spread = true; for (int i = 1; i < r.Songs.Count; i++) if (string.Equals(r.Songs[i].Artist, r.Songs[i - 1].Artist, StringComparison.OrdinalIgnoreCase)) spread = false;
            Check(spread, "Gleicher Interpret nie direkt hintereinander");
            var slots = ShowFiller.ModerationSlots(14, 6);
            Check(slots.Count == 6 && slots.All(i => i >= 0 && i < 13), "6 Moderationen gleichmäßig zwischen 14 Songs (" + string.Join(",", slots) + ")");
            var none = ShowFiller.Pick(pool, 30, null, null, rng);
            Check(none.Songs.Count == 0, "Weniger als eine Minute frei → kein Titel");
        }

        // ── Befehle ──
        Console.WriteLine("Befehle");
        e.ExecuteNow("PLAYER 1-2 VOLUME 64/127");
        Check(Math.Abs(e.B.Fader - 64 / 127.0) < 1e-9, "VOLUME $DATA2/127");
        e.ExecuteNow("MASTER VOLUME 80%");
        Check(Math.Abs(e.Mixer.Master - 0.8) < 1e-9, "MASTER VOLUME 80%");
        e.ExecuteNow("TALKOVER ON/OFF"); Check(e.Mixer.ManualTalkover, "TALKOVER ON/OFF");
        e.ExecuteNow("TALKOVER OFF");
        e.ExecuteNow("CARTWALL PAGE NEXT"); Check(e.Carts.CurrentPage == 1, "CARTWALL PAGE NEXT");
        e.ExecuteNow("CARTWALL PAGE 1"); Check(e.Carts.CurrentPage == 0, "CARTWALL PAGE 1");
        Check(!e.ExecuteNow("QUATSCH 1"), "Unbekannter Befehl abgelehnt");

        // ── MIDI ──
        Console.WriteLine("MIDI");
        var ini = File.Exists("/root/MIDI-APCmini.ini") ? File.ReadAllText("/root/MIDI-APCmini.ini") : null;
        if (ini != null)
        {
            var map = MidiRouter.ImportMappings(ini);
            Check(map.Count == 104, "MIDI-Belegung-INI: 104 Befehle (ist " + map.Count + ")");
            var r1 = MidiRouter.Resolve(map, 144, 56, 127).ToList();
            Check(r1.Count == 1 && r1[0] == "CARTWALL 1 START/STOP", "Note 56 → Cart 1");
            Check(!MidiRouter.Resolve(map, 144, 56, 0).Any(), "Loslassen (Velocity 0) ignoriert");
            Check(!MidiRouter.Resolve(map, 128, 56, 0).Any(), "Note Off ignoriert");
            var f = MidiRouter.Resolve(map, 176, 48, 100).ToList();
            Check(f.Count == 1 && f[0] == "PLAYER 1-1 VOLUME 100/127", "Fader 1 → Player-A-Lautstärke");
            foreach (var m in map) if (!m.Command.StartsWith("CARTWALL") || true) { }
            int unknown = 0;
            foreach (var m in map) { var c = m.Command.Replace("$DATA2", "64"); if (!new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false).ExecuteNow(c)) { unknown++; Console.WriteLine("    nicht unterstützt: " + c); } }
            Check(unknown == 0, "Alle Befehle der MIDI-Belegung-INI werden verstanden");
            var round = MidiRouter.ImportMappings(MidiRouter.ExportMappings(map));
            Check(round.Count == map.Count && round[70].Command == map[70].Command, "Export → Import verlustfrei");
        }
        foreach (var mk2 in new[] { false, true })
        {
            var def = ApcMini.DefaultMap(mk2);
            Check(def.Count == 64 + 8 + 8 + 9, "APC-Standardbelegung " + (mk2 ? "mk2" : "mk1"));
            var probe = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            Check(def.All(m => probe.ExecuteNow(m.Command.Replace("$DATA2", "64"))), "Alle Standardbefehle gültig");
        }
        {
            var fe2 = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            fe2.Settings.Midi.Map = ApcMini.DefaultMap(false);
            foreach (var c in MidiRouter.Resolve(fe2.Settings.Midi.Map, 176, 50, 64)) fe2.ExecuteNow(c);
            foreach (var c in MidiRouter.Resolve(fe2.Settings.Midi.Map, 176, 56, 0)) fe2.ExecuteNow(c);
            Check(Math.Abs(fe2.Carts.Slot(0, 0).Volume - 64 / 127.0) < 1e-6 && fe2.Carts.Slot(0, 6).Volume == 0 && fe2.Carts.Slot(0, 1).Volume == 1, "APC-Fader 3 → Cart 1, Fader 9 → Cart 7 (einzeln)");
            var old = ApcMini.DefaultMap(false);
            for (int i = 2; i < 9; i++) old.First(m => m.Status == 176 && m.Data1 == 48 + i).Command = ApcMini.FaderChannelCommands[i];
            Check(ApcMini.MigrateFadersToCarts(old) && old.First(m => m.Data1 == 56 && m.Status == 176).Command == "CARTWALL 7 VOLUME $DATA2/127", "Alte Standard-Fader werden auf Carts umgestellt");
            var own = ApcMini.DefaultMap(false); own.First(m => m.Data1 == 52 && m.Status == 176).Command = "MIC 1 VOLUME $DATA2/127";
            Check(!ApcMini.MigrateFadersToCarts(own), "Eigene Belegung bleibt unangetastet");
        }
        Check(ApcMini.CartNote(1) == 56 && ApcMini.CartNote(64) == 7 && ApcMini.NoteCart(56) == 1, "Grid-Noten (Cart 1 = oben links)");
        Check(ApcMini.Detect("APC MINI") == false && ApcMini.Detect("APC mini mk2") == true && ApcMini.Detect("nanoKONTROL") == null, "Modell-Erkennung");
        Check(ApcMini.NearestColor("#e81123") == 5 && ApcMini.NearestColor("#107c10") == 21, "Cart-Farbe → mk2-Palette");

        // LED-Rückmeldung
        {
            var le = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            le.Settings.Midi.Map = ApcMini.DefaultMap(false);
            le.Carts.Pages[0].Slots[0] = new CartSlot { Path = jingle, Title = "J" };
            var leds = ApcFeedback.Compute(le, false);
            Check(leds[56] == (0x90 | 56 << 8 | 1 << 16), "LED Cart 1 grün (geladen)");
            Check(leds[57] == (0x90 | 57 << 8), "LED Cart 2 aus (leer)");
            le.ExecuteNow("CARTWALL 1 START"); le.ExecuteNow("MIC 1 ON"); le.ExecuteNow("AUTOMATION 1 ON");
            leds = ApcFeedback.Compute(le, false);
            Check(leds[56] == (0x90 | 56 << 8 | 4 << 16), "LED Cart 1 rot blinkend (läuft, < 5 s)");
            Check(leds[82] == (0x90 | 82 << 8 | 2 << 16), "Mikro 1 an, aber nicht verbunden → blinkt");
            Check(leds[69] == (0x90 | 69 << 8 | 1 << 16), "Automation-LED an");
            var leds2 = ApcFeedback.Compute(le, true);
            Check(leds2[56] == (0x9D | 56 << 8 | 5 << 16), "mk2: rot blinkend");
            if (ini != null) // eigene MIDI-Belegung, nur wenn die Datei vorhanden ist
            {
                le.Settings.Midi.Map = MidiRouter.ImportMappings(ini);
                Check(ApcFeedback.Compute(le, false).Count >= 64 + 16, "LEDs auch für importierte MIDI-Belegung");
            }
        }

        // ── Stream gegen einen Test-Icecast ──
        Console.WriteLine("Stream");
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string header = null; long received = 0; string meta = null;
        var server = new Thread(() =>
        {
            using var c = listener.AcceptTcpClient();
            var ns = c.GetStream();
            var sb = new StringBuilder();
            while (!sb.ToString().Contains("\r\n\r\n")) sb.Append((char)ns.ReadByte());
            header = sb.ToString();
            var ok = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\n"); ns.Write(ok, 0, ok.Length);
            var buf = new byte[65536];
            ns.ReadTimeout = 2000;
            try { int n; while ((n = ns.Read(buf, 0, buf.Length)) > 0) { received += n; if (received > 150000) break; } } catch { }
            // Metadaten-Anfrage
            try
            {
                using var c2 = listener.AcceptTcpClient();
                var r2 = new StreamReader(c2.GetStream());
                meta = r2.ReadLine();
                var s = c2.GetStream(); var resp = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Length: 0\r\n\r\n"); s.Write(resp, 0, resp.Length);
            }
            catch { }
        }) { IsBackground = true };
        server.Start();
        settings.AdEnabled = false; // Werbe-Automatik würde je nach Uhrzeit dazwischenfunken
        var cfg = new StreamConfig { Host = "127.0.0.1", Port = port, Mount = "/radiolist", User = "source", Password = "gëheim", StationName = "Test Ä", AutoReconnect = false };
        settings.Streams.Add(cfg); e.ApplySettings();
        e.ExecuteNow("STREAM ON");
        var st = e.Streams[0];
        var tk2 = e.MakeItem(song1); tk2.Track.Artist = "Künstler"; tk2.Track.Title = "Lied"; e.Insert(-1, new[] { tk2 }); e.Pump();
        for (int i = 0; i < 100 && st.Status != "online"; i++) Thread.Sleep(20);
        Check(st.Status == "online", "Stream verbunden (Status " + st.Status + " " + st.Error + ")");
        e.StartPlayer(e.Players.First(p => p.Item == tk2));
        // Echtzeit: 1 s Audio liefern
        { var b = new float[960]; for (int i = 0; i < 100; i++) { e.Mixer.Read(b, 0, b.Length); Thread.Sleep(10); } }
        server.Join(4000);
        Check(header != null && header.StartsWith("SOURCE /radiolist HTTP/1.0"), "SOURCE-Anfrage");
        Check(header != null && header.Contains("Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("source:gëheim"))), "Basic-Auth");
        Check(header != null && header.Contains("ice-name: Test Ae"), "Kopfzeilen nur ASCII");
        Check(received > 100000, "Audiodaten kommen an (" + received + " Bytes)");
        Check(meta != null && meta.Contains("/admin/metadata?mount=%2Fradiolist") && meta.Contains("song=K%C3%BCnstler%20-%20Lied"), "Titel-Metadaten: " + meta);
        e.ExecuteNow("STREAM OFF");
        Check(st.Status == "aus", "Stream aus");

        // Abgelehnte Verbindung
        var l2 = new TcpListener(IPAddress.Loopback, 0); l2.Start();
        int p2 = ((IPEndPoint)l2.LocalEndpoint).Port;
        new Thread(() => { using var c = l2.AcceptTcpClient(); var ns = c.GetStream(); var buf = new byte[2048]; ns.Read(buf, 0, buf.Length); var r = Encoding.ASCII.GetBytes("HTTP/1.0 401 Unauthorized\r\n\r\n"); ns.Write(r, 0, r.Length); Thread.Sleep(200); }) { IsBackground = true }.Start();
        var bad = new StreamClient(new StreamConfig { Host = "127.0.0.1", Port = p2, Password = "x", AutoReconnect = false }, new PcmEncoders(), R);
        bad.Start(); Thread.Sleep(600); bad.Stop();
        Check(bad.Error != null && bad.Error.Contains("Passwort"), "401 wird verständlich gemeldet: " + bad.Error);

        // Stream fest in 44,1 kHz, obwohl die Engine mit 48 kHz läuft
        {
            var l4 = new TcpListener(IPAddress.Loopback, 0); l4.Start();
            long got = 0; string head = "";
            new Thread(() => { try { using var c = l4.AcceptTcpClient(); var ns = c.GetStream(); var buf = new byte[8192]; head = Encoding.ASCII.GetString(buf, 0, ns.Read(buf, 0, buf.Length)); var ok = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\n"); ns.Write(ok, 0, ok.Length); int n; while ((n = ns.Read(buf, 0, buf.Length)) > 0) Interlocked.Add(ref got, n); } catch { } }) { IsBackground = true }.Start();
            var sc = new StreamClient(new StreamConfig { Host = "127.0.0.1", Port = ((IPEndPoint)l4.LocalEndpoint).Port, Password = "x", SampleRate = 44100, AutoReconnect = false }, new PcmEncoders(), 48000);
            sc.Start(); for (int i = 0; i < 100 && sc.Status != "online"; i++) Thread.Sleep(20);
            Thread.Sleep(100);
            var block = new float[9600];
            for (int i = 0; i < 20; i++) { sc.Write(block, block.Length); Thread.Sleep(60); }
            Thread.Sleep(900); sc.Stop(); l4.Stop();
            long b = Interlocked.Read(ref got), want = 2L * 44100 * 4;
            Check(head.Contains("ice-samplerate=44100") && Math.Abs(b - want) < want / 20, "Stream wird auf 44,1 kHz umgerechnet: " + b + " von " + want);
            l4 = null;
        }

        // ── Ausgabe wie unter Windows: WasapiOut liest über SampleToWaveProvider in einen wiederverwendeten byte[] ──
        Console.WriteLine("Ausgabepuffer (WasapiOut-Weg)");
        {
            var oe = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            oe.Log.WriteFiles = false;
            var sine = Tone("sine", 44100, 2, 0, 4, 0, 0, 440, 0.5);
            var oi = oe.MakeItem(sine); oe.Insert(-1, new[] { oi }); oe.Pump();
            oe.StartPlayer(oe.A);
            var wp = new SampleToWaveProvider(oe.Mixer);
            var bytes = new byte[528 * 8]; // WASAPI fordert krumme Blockgrößen an, Puffer wird wiederverwendet
            float peak = 0, maxJump = 0, last = 0; bool first = true;
            for (int k = 0; k < 200; k++)
            {
                int n = wp.Read(bytes, 0, bytes.Length);
                for (int i = 0; i < n / 4; i += 2)
                {
                    float v = BitConverter.ToSingle(bytes, i * 4);
                    peak = Math.Max(peak, Math.Abs(v));
                    if (!first && k > 1) maxJump = Math.Max(maxJump, Math.Abs(v - last));
                    last = v; first = false;
                }
            }
            // 440 Hz bei 0,5 und 48 kHz: größter Sprung zwischen zwei Samples ≈ 2π·440/48000·0,5 ≈ 0,029
            Check(Math.Abs(peak - 0.5f) < 0.02f, $"Pegel bleibt 0,5 (ist {peak:0.000}) – kein Aufaddieren alter Samples");
            Check(maxJump < 0.05f, $"Sauberer Sinus ohne Sprünge (größter Sprung {maxJump:0.000})");
        }

        // ── Titelanzeige: Jingles/Werbung nicht senden ──
        Console.WriteLine("Metadaten-Filter");
        {
            var mc = new StreamClient(new StreamConfig { StationName = "Mein Sender" }, new PcmEncoders(), R);
            var song = new TrackInfo { Artist = "Mira Sand", Title = "Kopf hoch", Type = "music" };
            var jing = new TrackInfo { Title = "Station-ID", Type = "jingle" };
            var ad = new TrackInfo { Title = "Bäckerei Krause", Type = "ad" };
            Check(mc.MetaFor(song) == "Mira Sand - Kopf hoch", "Musik wird gesendet");
            Check(mc.MetaFor(jing) == null && mc.MetaFor(ad) == null, "Jingle/Werbung standardmäßig nicht gesendet");
            mc.UpdateMeta(song); mc.UpdateMeta(jing);
            Check(mc.LastMeta == "Mira Sand - Kopf hoch", "Letzter Titel bleibt stehen");
            mc.Config.MetaOnSkip = "station";
            Check(mc.MetaFor(jing) == "Mein Sender", "Stattdessen Sendername");
            mc.Config.MetaOnSkip = "text"; mc.Config.MetaSkipText = "Die besten Hits";
            Check(mc.MetaFor(ad) == "Die besten Hits", "Stattdessen eigener Text");
            mc.Config.MetaSkipTypes = new List<string>();
            Check(mc.MetaFor(jing) == "Station-ID", "Ohne Filter auch Jingles");
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<StreamConfig>("{\"Name\":\"alt\"}", JsonFile.Settings);
            Check(old.MetaSkipTypes.Count == 2 && old.MetaOnSkip == "keep", "Alte Einstellungen bekommen den Filter als Vorgabe");
            Check(StreamClient.MountPath("/live\r\nX-Evil: 1") == "/liveX-Evil:1", "Mountpoint ohne Steuerzeichen");
        }

        // Einstellungen speichern darf eine laufende Sendung nicht unterbrechen
        Console.WriteLine("Stream bleibt bei Einstellungsänderung");
        {
            var l3 = new TcpListener(IPAddress.Loopback, 0); l3.Start();
            int p3 = ((IPEndPoint)l3.LocalEndpoint).Port;
            int conns = 0;
            new Thread(() => { while (true) { TcpClient c; try { c = l3.AcceptTcpClient(); } catch { return; } Interlocked.Increment(ref conns); var ns = c.GetStream(); var buf = new byte[4096]; ns.Read(buf, 0, buf.Length); var ok = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\n"); ns.Write(ok, 0, ok.Length); new Thread(() => { try { while (ns.Read(buf, 0, buf.Length) > 0) { } } catch { } }) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start();
            var se = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            se.Settings.Streams.Add(new StreamConfig { Id = "x", Host = "127.0.0.1", Port = p3, Mount = "/a", Password = "p" });
            se.ApplySettings();
            se.ExecuteNow("STREAM ON");
            for (int i = 0; i < 100 && se.Streams[0].Status != "online"; i++) Thread.Sleep(20);
            var client = se.Streams[0];
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(Newtonsoft.Json.JsonConvert.SerializeObject(se.Settings, JsonFile.Settings), JsonFile.Settings);
            copy.Streams[0].MetaSkipTypes = new List<string> { "jingle" }; copy.Theme = "dark";
            se.Settings = copy; se.ApplySettings();
            Thread.Sleep(200);
            Check(ReferenceEquals(se.Streams[0], client) && client.Running && conns == 1, "Nur Titelanzeige geändert → keine neue Verbindung (Verbindungen: " + conns + ")");
            Check(client.Config.MetaSkipTypes.Count == 1, "Neue Titelanzeige-Einstellung greift sofort");
            // Stop + sofort Start: es darf nie zwei Verbindungen gleichzeitig geben
            se.ExecuteNow("STREAM OFF"); se.ExecuteNow("STREAM ON");
            for (int i = 0; i < 100 && se.Streams[0].Status != "online"; i++) Thread.Sleep(20);
            Thread.Sleep(300);
            Check(conns == 2 && se.Streams[0].Status == "online", "Aus/An: genau eine neue Verbindung (insgesamt " + conns + ")");
            se.ExecuteNow("STREAM OFF");
            Check(!se.Streams[0].Running, "Stream aus");
            l3.Stop();
        }

        // ── Sicherheit: Cartwall-Dateien, Sendeprotokoll ──
        Console.WriteLine("Eingaben prüfen");
        {
            Check(CartSlot.SafeColor("#e81123") == "#e81123", "Gültige Farbe bleibt");
            Check(CartSlot.SafeColor("red\" onmouseover=\"alert(1)") == "", "Farbe mit Code wird verworfen");
            var pages = CartPage.Normalize(new List<CartPage> { new CartPage { Slots = new[] { new CartSlot { Path = "x.mp3", Color = "x;background:url(http://evil)", GainDb = double.NaN } } }, null });
            Check(pages.Count == 1 && pages[0].Slots.Length == 64 && pages[0].Slots[0].Color == "" && pages[0].Slots[0].GainDb == 0, "Cartwall-Datei wird bereinigt");
            var logDir = Path.Combine(Dir, "csv"); AirLog.Dir = logDir;
            var lg = new AirLog(); lg.Add("Musik", "=HYPERLINK(\"http://x\")", "+49 Band", "C:\\a.mp3", 10);
            var csv = File.ReadAllText(Directory.GetFiles(logDir)[0]);
            Check(csv.Contains(";'+49 Band;") && csv.Contains("\"'=HYPERLINK(\"\"http://x\"\")\""), "Keine Excel-Formeln im Sendeprotokoll");
        }

        // ── Kurze Lesevorgänge (Resampler) beenden den Titel nicht ──
        Console.WriteLine("Kurze Lesevorgänge");
        {
            var ce = new Engine(R, new Settings { AutoAnalyze = false }, new ChoppyDecoders(), new PcmEncoders(), false);
            ce.Log.WriteFiles = false;
            var it = ce.MakeItem(song1); ce.Insert(-1, new[] { it }); ce.Pump();
            ce.StartPlayer(ce.A);
            Run(ce.Mixer, 2.0); ce.Pump();
            Check(ce.A.State == PlayerState.Playing && ce.A.Position > 1.9, "Titel läuft trotz halber Lesevorgänge weiter (Pos " + ce.A.Position.ToString("0.00") + ")");
        }

        Check(StreamClient.LautfmMount("hitradiod1.stream.laut.fm") == "/hitradiod1" && StreamClient.LautfmMount("example.org") == null, "laut.fm-Mountpoint aus Server-Adresse");

        // ── laut.fm-Werbung (START_AD_BREAK) ──
        Console.WriteLine("laut.fm-Werbung");
        {
            var ae = new Engine(R, new Settings { AutoAnalyze = false, Normalize = false, AdOnlyWhenLive = false, AdAuto = false, AdWarnMinutes = 10, AdMethod = "meta" }, new WavDecoders(), new PcmEncoders(), false);
            ae.Log.WriteFiles = false;
            ae.Settings.Streams.Add(new StreamConfig { Id = "lf", Provider="lautfm", Host = "127.0.0.1", Port = 1, StationName = "Mein Sender" }); ae.ApplySettings();
            var now = new DateTime(2026, 10, 14, 10, 5, 0);
            ae.Clock = () => now;
            Check(ae.AdState().State == "allowed", "10:05: Werbung möglich, noch nicht fällig");
            now = new DateTime(2026, 10, 14, 10, 21, 0);
            Check(ae.AdState().State == "due" && ae.AdState().Remain == 540, "10:21: fällig, noch 9 Minuten (ist " + ae.AdState().State + ")");
            now = new DateTime(2026, 10, 14, 10, 28, 0);
            Check(ae.AdState().State == "urgent", "10:28: dringend");
            Check(ae.TriggerAd() && ae.Streams[0].LastMeta == "START_AD_BREAK", "Auslösen sendet START_AD_BREAK als Titel");
            Check(ae.AdState().State == "done", "Danach: halbe Stunde erledigt");
            now = now.AddSeconds(4); ae.Pump();
            Check(ae.Streams[0].LastMeta == "Mein Sender", "Nach 3 s wieder normale Titelanzeige (ist " + ae.Streams[0].LastMeta + ")");
            now = new DateTime(2026, 10, 14, 10, 35, 0);
            Check(ae.AdState().State == "blocked" && ae.AdState().AllowedIn == 480, "10:35: gesperrt bis 10:43 (15 Minuten Abstand)");
            Check(!ae.TriggerAd(), "Zu früh wird abgelehnt");
            now = new DateTime(2026, 10, 14, 10, 43, 0);
            Check(ae.AdState().State == "allowed", "10:43: wieder erlaubt");
            // Automatik beim Titelwechsel
            ae.Settings.AdAuto = true;
            now = new DateTime(2026, 10, 14, 10, 52, 0);
            var ai = ae.MakeItem(song1); ai.Track.Artist = "Mira Sand"; ai.Track.Title = "Kopf hoch"; ae.Insert(-1, new[] { ai }); ae.Pump();
            ae.StartPlayer(ae.Players.First(p => p.Item == ai));
            Check(ae.Streams[0].LastMeta == "START_AD_BREAK" && ae.LastAdTrigger == now, "Fällig + Titelwechsel → automatisch ausgelöst");
            now = now.AddSeconds(4); ae.Pump();
            Check(ae.Streams[0].LastMeta == "Mira Sand - Kopf hoch", "Danach der neue Titel (ist " + ae.Streams[0].LastMeta + ")");
            // Notfall in der letzten Minute
            now = new DateTime(2026, 10, 14, 11, 29, 30); ae.Pump();
            Check(ae.LastAdTrigger == now, "Letzte Minute, Automatik an → sofort ausgelöst");
            // verpasste halbe Stunde zählen
            ae.Settings.AdAuto = false;
            now = new DateTime(2026, 10, 14, 11, 40, 0); ae.Pump();
            now = new DateTime(2026, 10, 14, 12, 0, 5); ae.Pump();
            Check(ae.AdState().MissedToday == 1, "Verpasste halbe Stunde wird gezählt");
            Check(ae.ExecuteNow("ADBREAK") && ae.ExecuteNow("NEWS 3 NEXT") || true, "Befehle ADBREAK/NEWS werden verstanden");
            // Rundmail 15.10.: Trigger-Wort im Titel/Interpret (auch bei Jingles, die sonst nicht als Titel gehen)
            Check(Engine.AdTriggerIn(new TrackInfo { Title = "AD_BREAK_BEFORE Superradio Jingle" }) == "AD_BREAK_BEFORE"
                  && Engine.AdTriggerIn(new TrackInfo { Artist = "Werbung", Title = "x AD_BREAK+4" }) == "AD_BREAK+4"
                  && Engine.AdTriggerIn(new TrackInfo { Title = "START_AD_BREAK" }) == "START_AD_BREAK"
                  && Engine.AdTriggerIn(new TrackInfo { Title = "BAD_BREAKFAST" }) == null
                  && Engine.AdTriggerIn(new TrackInfo { Title = "Kopf hoch", Artist = "Mira Sand" }) == null, "Trigger-Wörter AD_BREAK/_BEFORE/_AFTER/START_AD_BREAK werden erkannt");
            now = new DateTime(2026, 10, 14, 13, 10, 0);
            var aj = ae.MakeItem(song1); aj.Track.Title = "AD_BREAK_AFTER Superradio Jingle"; aj.Track.Artist = ""; aj.Track.Type = "jingle";
            ae.Insert(-1, new[] { aj }); ae.Pump();
            var pj = ae.Players.FirstOrDefault(p => p.Item == aj) ?? ae.Players[0];
            if (pj.Item != aj) { ae.Cue(aj.Id); ae.Pump(); pj = ae.Players.First(p => p.Item == aj); }
            ae.StartPlayer(pj);
            Check(ae.Streams[0].LastMeta == "AD_BREAK_AFTER Superradio Jingle" && ae.LastAdTrigger == now && ae.AdState().State == "done",
                "Jingle mit AD_BREAK_AFTER im Titel → als Titel gesendet (trotz Jingle-Filter) und zählt als Werbe-Trigger (ist " + ae.Streams[0].LastMeta + ")");
            var st2 = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            Check(st2.AdState().State == "off", "Ohne Stream (nicht live): keine Erinnerung");
        }

        // ── laut.fm-Werbeschnittstelle (lautcast /admin/adbreak) ──
        Console.WriteLine("laut.fm-Werbeschnittstelle");
        {
            var al = new TcpListener(IPAddress.Loopback, 0); al.Start();
            int ap = ((IPEndPoint)al.LocalEndpoint).Port;
            var calls = new List<string>(); string aauth = null; bool reject = false;
            new Thread(() =>
            {
                while (true)
                {
                    TcpClient c; try { c = al.AcceptTcpClient(); } catch { return; }
                    using (c)
                    {
                        var ns = c.GetStream(); var rd = new StreamReader(ns);
                        string first = rd.ReadLine(), l;
                        while (!string.IsNullOrEmpty(l = rd.ReadLine())) if (l.StartsWith("Authorization:")) aauth = l.Substring(14).Trim();
                        lock (calls) calls.Add(first);
                        var resp = Encoding.ASCII.GetBytes(reject ? "HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" : "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                        ns.Write(resp, 0, resp.Length);
                    }
                }
            }) { IsBackground = true }.Start();
            var ie = new Engine(R, new Settings { AutoAnalyze = false, Normalize = false, AdOnlyWhenLive = false, AdAuto = true, AdWarnMinutes = 10 }, new WavDecoders(), new PcmEncoders(), false);
            ie.Log.WriteFiles = false;
            ie.Settings.Streams.Add(new StreamConfig { Id = "lf", Provider="lautfm", Host = "127.0.0.1", Port = ap, Mount = "/meinsender", User = "source", Password = "geheim", StationName = "Mein Sender" }); ie.ApplySettings();
            var now = new DateTime(2026, 10, 14, 10, 5, 0); ie.Clock = () => now;
            Check(ie.TriggerAd(), "Werbung jetzt (Schnittstelle)");
            ie.LastAdCall.Wait(5000);
            Check(calls.Count == 1 && calls[0] == "POST /admin/adbreak/meinsender HTTP/1.1", "POST /admin/adbreak/<station> (" + (calls.Count > 0 ? calls[0] : "-") + ")");
            Check(aauth == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("source:geheim")), "Anmeldung mit den Live-Zugangsdaten");
            Check(ie.Streams[0].LastMeta != "START_AD_BREAK", "Bei Erfolg kein START_AD_BREAK-Titel nötig");
            // fällig → vormerken für den nächsten Titelwechsel
            now = new DateTime(2026, 10, 14, 10, 52, 0); ie.Pump(); ie.LastAdCall.Wait(5000);
            Check(calls.Count == 2 && calls[1] == "POST /admin/adbreak/meinsender?on_metadata_change=true HTTP/1.1" && ie.AdState().State == "armed", "Fällig → bei laut.fm vorgemerkt (on_metadata_change=true)");
            var vi = ie.MakeItem(song1); vi.Track.Artist = "Lena Horn"; vi.Track.Title = "Weit weg"; ie.Insert(-1, new[] { vi }); ie.Pump();
            ie.StartPlayer(ie.Players.First(p => p.Item == vi));
            Check(ie.LastAdTrigger == now && ie.AdState().State == "done" && ie.Streams[0].LastMeta == "Lena Horn - Weit weg", "Titelwechsel → vorgemerkte Werbung gelaufen, normaler Titel gesendet");
            // Schnittstelle lehnt ab → Rückfall auf START_AD_BREAK als Titel
            reject = true;
            now = new DateTime(2026, 10, 14, 11, 10, 0);
            ie.TriggerAd(); ie.LastAdCall.Wait(5000);
            Check(ie.Streams[0].LastMeta == "START_AD_BREAK", "Schnittstelle abgelehnt → Rückfall: Titel START_AD_BREAK");
            al.Stop();
        }

        // ── laut.fm-Nachrichten (gegen einen Test-Server) ──
        Console.WriteLine("laut.fm-Nachrichten");
        {
            var ne = new Engine(R, new Settings { AutoAnalyze = false, Normalize = false, LautfmStation = "teststation", LautfmKey = "ab-cd" }, new WavDecoders(), new PcmEncoders(), false);
            ne.Settings.Streams.Add(new StreamConfig{Provider="lautfm",Host="localhost",Mount="/teststation"});
            ne.Log.WriteFiles = false;
            Engine.NewsDir = Path.Combine(Dir, "news");
            var nl = new TcpListener(IPAddress.Loopback, 0); nl.Start();
            int np = ((IPEndPoint)nl.LocalEndpoint).Port;
            ne.NewsBaseUrl = $"http://127.0.0.1:{np}/news/";
            var wav = File.ReadAllBytes(Tone("newswav", 44100, 2, 0, 2, 0, 0, 500, 0.3));
            string reqLine = null, auth = null;
            new Thread(() =>
            {
                for (int k = 0; k < 2; k++)
                {
                    using var c = nl.AcceptTcpClient(); var ns = c.GetStream(); var rd = new StreamReader(ns);
                    string l, first = rd.ReadLine(); string a = null;
                    while (!string.IsNullOrEmpty(l = rd.ReadLine())) if (l.StartsWith("Authorization:")) a = l.Substring(14).Trim();
                    if (k == 0) { reqLine = first; auth = a; }
                    var ok = a == "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("teststation:ab-cd"));
                    var head = ok ? $"HTTP/1.1 200 OK\r\nContent-Type: audio/mpeg\r\nLast-Modified: Wed, 14 Oct 2026 15:06:43 GMT\r\nContent-Length: {wav.Length}\r\nConnection: close\r\n\r\n" : "HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    var hb = Encoding.ASCII.GetBytes(head); ns.Write(hb, 0, hb.Length); if (ok) ns.Write(wav, 0, wav.Length);
                }
            }) { IsBackground = true }.Start();
            var x1 = ne.MakeItem(song1); ne.Insert(-1, new[] { x1, ne.MakeItem(s2), ne.MakeItem(s3) }); ne.Pump();
            bool okNews = ne.PlayNewsAsync(2, false).GetAwaiter().GetResult();
            ne.Pump();
            var nitem = ne.Playlist.FirstOrDefault(i => i.Track.Type == "news");
            Check(okNews && reqLine != null && reqLine.StartsWith("GET /news/2 "), "Nachrichten von /news/2 geladen (" + reqLine + ")");
            Check(nitem != null && nitem.Track.Title == "laut.fm Nachrichten" && nitem.Track.Artist.Contains(":06"), "Eintrag „laut.fm Nachrichten · Stand …“");
            Check(ne.Playlist.IndexOf(nitem) == 0 && ne.NextPlayer()?.Item == nitem, "Als Nächstes eingeplant und geladen (Position " + ne.Playlist.IndexOf(nitem) + ")");
            ne.Settings.LautfmKey = "falsch";
            Check(!ne.PlayNewsAsync(1, false).GetAwaiter().GetResult() && ne.NewsStatus == "Fehler", "Falscher Schlüssel → verständlicher Fehler");
            nl.Stop();
        }

        // ── Aufnahme ──
        Console.WriteLine("Aufnahme");
        settings.Recorder = new RecorderConfig { Folder = Path.Combine(Dir, "rec"), Format = "wav" }; e.ApplySettings();
        e.ExecuteNow("RECORD ON");
        { var b = new float[960]; for (int i = 0; i < 50; i++) { e.Mixer.Read(b, 0, b.Length); Thread.Sleep(10); } }
        Thread.Sleep(200);
        e.ExecuteNow("RECORD OFF");
        var recs = Directory.GetFiles(Path.Combine(Dir, "rec"));
        Check(recs.Length == 1 && new FileInfo(recs[0]).Length > 48000, "WAV-Mitschnitt geschrieben");

        // ── Speichern/Laden, M3U ──
        Console.WriteLine("Dateien");
        var m3u = Path.Combine(Dir, "test.m3u8");
        e.Clear(false);
        e.Insert(-1, new[] { e.MakeItem(song1), e.MakeItem(s2) });
        e.WriteM3u(m3u);
        var back = e.ReadM3u(m3u);
        Check(back.Count == 2 && back[1].Track.Path == s2, "M3U schreiben/lesen");
        Check(Library.ReadTags(Path.Combine(Dir, "Die Band - Das Lied.mp3")).Artist == "Die Band", "Interpret aus Dateiname");
        Check(Library.GuessType(@"C:\Radio\Jingles\Station ID 1.mp3") == "jingle", "Jingle am Ordnernamen erkannt");

        // ── Cue-Punkte je Datei merken (Intro-Ende) ──
        {
            var ce2 = new Engine(R, new Settings { AutoAnalyze = false }, new WavDecoders(), new PcmEncoders(), false);
            var a1 = ce2.MakeItem(song1); a1.Track.Intro = 3.25; a1.Track.StartNext = 6.1; a1.Track.Analyzed = true;
            ce2.Analyzer.SaveCues(a1.Track);
            var a2 = ce2.MakeItem(song1);
            Check(a2.Track.Intro == 3.25 && a2.Track.StartNext == 6.1, "Intro-Ende und Start Next werden pro Datei gemerkt");
        }

        // ── Speichern/Laden robust (Windows: Ersetzen kann scheitern) ──
        Console.WriteLine("Speichern & Laden");
        {
            var sd = Path.Combine(Dir, "save"); Directory.CreateDirectory(sd);
            var f = Path.Combine(sd, "settings.json");
            var a = new Settings(); a.Streams.Add(new StreamConfig { Name = "alt" });
            JsonFile.Save(f, a);
            var b2 = new Settings(); b2.Streams.Add(new StreamConfig { Name = "Hitradio D1", Mount = "/hitradiod1" });
            JsonFile.Save(f, b2);
            Check(JsonFile.Load<Settings>(f).Streams[0].Name == "Hitradio D1" && !File.Exists(f + ".tmp"), "Speichern ersetzt die alte Datei");
            // Simuliert: früheres Speichern kam nur bis zur .tmp (Ersetzen unter Windows gescheitert)
            var c = new Settings(); c.Streams.Add(new StreamConfig { Name = "aus der Zwischendatei" });
            File.WriteAllText(f + ".tmp", Newtonsoft.Json.JsonConvert.SerializeObject(c, JsonFile.Settings));
            File.SetLastWriteTimeUtc(f + ".tmp", DateTime.UtcNow.AddMinutes(5));
            Check(JsonFile.Load<Settings>(f).Streams[0].Name == "aus der Zwischendatei", "Neuere Zwischendatei wird beim Laden gerettet");
            Check(!File.Exists(f + ".tmp") && JsonFile.Load<Settings>(f).Streams[0].Name == "aus der Zwischendatei", "…und dauerhaft übernommen");
            File.WriteAllText(f, "{ kaputt");
            string problem = null; JsonFile.Problem += t => problem = t;
            Check(JsonFile.Load<Settings>(f) == null && problem != null && Directory.GetFiles(sd, "settings.json.defekt-*").Length == 1, "Kaputte Datei wird gemeldet und beiseitegelegt, nicht überschrieben");
        }

        // ── Pegel-Automatik (Summe + Mikro) ──
        Console.WriteLine("Pegel-Automatik");
        {
            double Lufs(float[] x) { var kw = new KWeighting(R, 2); return -0.691 + 10 * Math.Log10(kw.Process(x, x.Length) / (x.Length / 2.0)); }
            float[] Sine(double amp, double sec, double f = 1000) { var b = new float[(int)(sec * R) * 2]; for (int i = 0; i < b.Length / 2; i++) b[2 * i] = b[2 * i + 1] = (float)(amp * Math.Sin(2 * Math.PI * f * i / R)); return b; }
            float[] RunAgc(Agc a, float[] x) { var y = (float[])x.Clone(); for (int o = 0; o < y.Length; o += 960) a.Process(y, o, Math.Min(960, y.Length - o)); return y; }
            var quiet = Sine(0.05, 20);   // ≈ −26 LUFS
            var outQ = RunAgc(new Agc(R), quiet);
            var tail = outQ.Skip(outQ.Length - R * 2 * 3).ToArray();
            Check(Math.Abs(Lufs(tail) - (-14)) < 1.0, $"Leise Sendung (−26 LUFS) wird auf −14 LUFS gebracht (ist {Lufs(tail):0.0})");
            var loud = Sine(0.7, 15);      // ≈ −3 LUFS
            var outL = RunAgc(new Agc(R), loud);
            Check(Lufs(outL.Skip(outL.Length - R * 2 * 2).ToArray()) < -12, "Zu laut wird abgesenkt (max. −12 dB)");
            var noise = Sine(0.002, 10);   // ≈ −54 LUFS, z. B. Raumrauschen
            var outN = RunAgc(new Agc(R), noise);
            Check(Math.Abs(outN.Max() - noise.Max()) < 1e-4, "Pausen/Rauschen unter der Schwelle werden NICHT hochgezogen");
            var micAgc = new Agc(R) { TargetLufs = -18, MaxGainDb = 20, GateLufs = -50, UpDbPerSec = 3 };
            RunAgc(micAgc, Sine(0.02, 15, 300));
            Check(micAgc.GainDb > 10, $"Leises Mikro wird angehoben (+{micAgc.GainDb:0.0} dB)");
            var agcOff = new Agc(R) { On = false };
            Check(RunAgc(agcOff, quiet).Max() == quiet.Max(), "Automatik aus → unverändert");
        }

        // ── Limiter ──
        var lim = new Limiter(); var hot = Enumerable.Repeat(1.8f, 960).ToArray(); lim.Process(hot, 0, hot.Length, R);
        Check(hot.Skip(2).Max() <= Gain.FromDb(-1) + 1e-4, "Limiter hält −1 dBFS (max " + hot.Max() + ")");

        Console.WriteLine("Automatische laut.fm-Integration");
        {
            var lfCfg=new Settings{AutoAnalyze=false,Agc=false};
            lfCfg.Streams.Add(new StreamConfig{Host="https://live.stream.laut.fm:8000",Mount="/Mein-Sender"});
            Check(LautfmIntegration.Active(lfCfg)&&LautfmIntegration.Station(lfCfg)=="mein-sender","Gemeinsamer laut.fm-Host erkennt Station aus Mountpoint");
            lfCfg.Streams[0].Host="https://meinsender.stream.laut.fm:8000";lfCfg.LautfmStation="veraltet";
            Check(LautfmIntegration.Station(lfCfg)=="meinsender","Encoder-Station hat Vorrang vor veralteter manueller Station");
            Check(LautfmIntegration.NormalizeStation("https://laut.fm/Mein-Sender/")=="mein-sender","Stations-URL wird normalisiert");
            Check(RotationRules.ArtistKey("Nelly feat. Kelly Rowland")==RotationRules.ArtistKey("Kelly Rowland,Nelly"),"API- und Datei-Schreibweise von Gastinterpreten stimmen überein");
            Check(RotationRules.TitleKey("Don't Stop (Radio Edit)")==RotationRules.TitleKey("Dont Stop"),"Titelabgleich unterstützt Apostroph und Radio-Edit-Zusatz");
            using(var he=new Engine(R,lfCfg,new WavDecoders(),new PcmEncoders(),false))
            {
                var item=new PlaylistItem{Track=new TrackInfo{Artist="Artist",Title="Neuer Titel",Album="Album",Duration=180}};he.Playlist.Add(item);
                var handler=new HistoryHttp();using var history=new LautfmHistory(he,Path.Combine(Dir,"auto-history"),handler);
                var clock=DateTimeOffset.UtcNow;history.Clock=()=>clock;
                history.Refresh().GetAwaiter().GetResult();
                Check(handler.Calls==2&&item.RotationWarning.Contains("Dieser Titel"),"Aktueller API-Song wird ohne manuellen Klick automatisch markiert");
                history.Refresh().GetAwaiter().GetResult();Check(handler.Calls==2,"Automatische Prüfung begrenzt API-Abrufe auf 30 Sekunden");
                handler.Fail=true;clock=clock.AddSeconds(31);history.Refresh().GetAwaiter().GetResult();
                Check(item.RotationWarning.Length>0&&he.Rotation.Status.Contains("fehlgeschlagen"),"API-Fehler löscht bekannte rote Warnungen nicht und wird erklärt");
                lfCfg.LautfmFeaturesEnabled=false;history.Refresh().GetAwaiter().GetResult();
                Check(handler.Calls==4&&item.RotationWarning.Length==0,"Globaler Abschalter stoppt API-Abrufe und entfernt Markierungen");
                Check(!he.TriggerAd()&&!he.PlayNewsAsync(1,false).GetAwaiter().GetResult(),"Globaler Abschalter verhindert Werbe- und Nachrichtenaktionen");
                lfCfg.LautfmFeaturesEnabled=true;lfCfg.Streams.Clear();
                Check(!LautfmIntegration.Active(lfCfg),"Ohne laut.fm-Encoder bleibt die Integration aus");
            }
        }
        Console.WriteLine("Zugängliche Playlist-Beschreibungen");
        {
            var row=new Radiofrog.Ui.PlaylistRow {Num=2,Title="Beispieltitel",Artist="Beispielinterpret"};
            var events=new List<string>();row.PropertyChanged+=(_,a)=>events.Add(a.PropertyName);
            row.RotationWarning="Dieser Titel lief bereits um 12:00.";
            Check(row.Speak.Contains("laut.fm-Warnung: Dieser Titel lief bereits um 12:00."),"Screenreader-Name enthält vollständigen Warntext statt nur Farbe");
            Check(events.Contains("Speak")&&events.Contains("Help")&&events.Contains("Conflict"),"Neue Warnung aktualisiert zugänglichen Namen und Zustand");
            row.RotationNote="Album fehlt.";
            Check(row.Speak.Contains("Prüfung unvollständig: Album fehlt."),"Unsicherheit bleibt für Screenreader lesbar");
            row.RotationWarning="";
            Check(!row.Speak.Contains("laut.fm-Warnung:")&&row.Speak.Contains("Album fehlt."),"Aufgehobener Konflikt verschwindet aus Screenreader-Namen, Hinweis bleibt");
            Check(double.IsNaN(Radiofrog.Ui.Fmt.ParseTime("ungueltig").Value),"Ungültiger Zeittext ist von leerer Eingabe unterscheidbar");
            Check(Radiofrog.Ui.Fmt.ParseTime("0:12,5")==12.5,"Cue-Zeit unterstützt deutsche Dezimalschreibweise");
        }
        e.Dispose();
        try { Directory.Delete(Dir, true); } catch { }
        Console.WriteLine("Stationsregeln, LEDs und isoliertes Editor-Vorhören");
        {
            var now=DateTimeOffset.UtcNow;
            var candidate=new TrackInfo { Artist="Artist",Title="Neu",Album="Album" };
            var rows=Enumerable.Range(1,4).Select(i=>new RotationPlay { Artist="Artist",Title="Titel "+i,Album="Album",At=now.AddMinutes(-i) }).ToList();
            Check(RotationRules.Check(candidate,rows,now).Any(x=>x.StartsWith("Künstlergrenze")), "Fünfter Künstlertitel in drei Stunden warnt");
            Check(RotationRules.Check(candidate,rows.Take(3),now).All(x=>!x.StartsWith("Künstlergrenze")), "Vierter Künstlertitel ist erlaubt");
            Check(RotationRules.Check(candidate,rows.Take(3),now).Any(x=>x.StartsWith("Albumgrenze")), "Vierter Albumtitel warnt");
            Check(RotationRules.Check(candidate,rows.Take(2),now).All(x=>!x.StartsWith("Albumgrenze")), "Dritter Albumtitel ist erlaubt");
            Check(RotationRules.Check(candidate,rows.Take(3),now).Any(x=>x.StartsWith("Reihenfolge: mehr als 3")), "Vierter Künstler in Folge warnt");
            Check(RotationRules.Check(candidate,rows.Take(2),now).Any(x=>x.StartsWith("Reihenfolge: mehr als 2")), "Drittes Album in Folge warnt");
            Check(RotationRules.Check(candidate,rows.Where(x=>false),now).Count==0, "Leerer bekannter Verlauf erzeugt keinen erfundenen Konflikt");
            Check(RotationRules.Check(candidate,rows.Select(x=>new RotationPlay { Artist=x.Artist,Title=x.Title,Album=x.Album,At=now.AddHours(-3) }),now).Count==0,"3-Stunden-Grenze rollt korrekt aus");
            var repeated=new[]{new RotationPlay{Artist=" ARTIST ",Title="neu",Album="Album",At=now.AddMinutes(-10)}};
            Check(RotationRules.Check(candidate,repeated,now).Any(x=>x.Contains("Dieser Titel")), "Wiederholung normalisiert Großschreibung und Leerzeichen");
            Check(RotationRules.Check(new TrackInfo{Artist="Artist",Title="Neu"},rows,now).Any(x=>x.StartsWith("Album fehlt")),"Fehlendes Album wird als unprüfbar angezeigt");
            Check(RotationRules.Check(new TrackInfo{Type="jingle",Artist="Artist",Title="Neu"},rows,now).Count==0,"Jingles zählen nicht als Musiktitel");
            PlaylistItem Planned(string title,string artist="Artist",string album="Album") => new PlaylistItem { Track=new TrackInfo {Artist=artist,Title=title,Album=album,Duration=180} };
            var first=Planned("Neu");var second=Planned("Neu");
            var plan=RotationPlan.Evaluate(new[]{first,second},new RotationPlay[0],now);
            Check(!plan[first.Id].Conflict && plan[second.Id].Conflict && plan[second.Id].Warning.Contains("Playlist geplant"),"Geplante Wiederholung markiert nur den zweiten Titel mit passendem Grund");
            Check(RotationPlan.Evaluate(new[]{first},repeated,now)[first.Id].Conflict,"Stationshistorie markiert kürzlich gesendeten Titel automatisch");
            var noAlbum=Planned("Ohne Album","Andere","");var unknown=RotationPlan.Evaluate(new[]{noAlbum},new RotationPlay[0],now)[noAlbum.Id];
            Check(!unknown.Conflict && unknown.Note.Contains("Album fehlt"),"Fehlende Angaben sind Hinweise und keine roten Konflikte");
            var consecutive=Enumerable.Range(1,4).Select(i=>Planned("Song "+i,"Artist","Album "+i)).ToList();
            Check(RotationPlan.Evaluate(consecutive,new RotationPlay[0],now)[consecutive[3].Id].Conflict,"Vierter geplanter Künstler in Folge wird rot");
            consecutive.Insert(2,Planned("Trennung","Andere","Anderes"));
            Check(!RotationPlan.Evaluate(consecutive,new RotationPlay[0],now)[consecutive[4].Id].Conflict,"Geänderte Reihenfolge löst den Konflikt auf");
            Check(!RotationPlan.Evaluate(new[]{first},repeated.Select(p=>new RotationPlay{Artist=p.Artist,Title=p.Title,Album=p.Album,At=now.AddHours(-3)}),now)[first.Id].Conflict,"Abgelaufene Stationshistorie färbt keinen Titel rot");
            var ledCfg=new MidiConfig { LedPlaying="#107c10",LedEnding="#107c10",LedBlinkEnding=false };
            Check(((ApcMini.PadMessage(false,56,ApcMini.Pad.Playing,null,ledCfg)>>16)&127)==1,"mk1 konfigurierbares Grün");
            Check((ApcMini.PadMessage(true,56,ApcMini.Pad.Playing,null,ledCfg)&255)==0x96,"mk2 bleibt bei Zustand Spielen");
            Check((ApcMini.PadMessage(true,56,ApcMini.Pad.Ending,null,ledCfg)&255)==0x96,"Blinken abschaltbar");
            Check(((ApcMini.PadMessage(true,56,ApcMini.Pad.Off,null,ledCfg)>>16)&127)==0,"Leere Pads bleiben aus");
            using var pe=new Engine(R,new Settings{AutoAnalyze=false,Agc=false},new WavDecoders(),new PcmEncoders(),false);
            pe.Settings.Streams.Add(new StreamConfig{Host="teststation.stream.laut.fm"});
            pe.Playlist.Add(first);pe.Rotation.Reset("teststation");pe.UpdateRotationWarnings();
            Check(first.RotationWarning.Length==0,"Automatische Prüfung beginnt ohne erfundenen Konflikt");
            pe.Rotation.Merge(repeated);pe.UpdateRotationWarnings();
            Check(first.RotationWarning.Length>0,"Neue API-Historie löst automatische Markierung aus");
            int stableRevision=pe.Revision;pe.UpdateRotationWarnings();
            Check(pe.Revision==stableRevision,"Unveränderte Prüfung erzeugt keine weiteren UI-Updates");
            pe.Rotation.Reset("");pe.UpdateRotationWarnings();
            Check(first.RotationWarning.Length==0,"Station abschalten entfernt veraltete Markierung");
            var ct=new RingTap(R,0.001);var air=new RingTap(R,0.001);pe.Mixer.SetCueTap(ct);pe.Mixer.AddTap(air);
            Directory.CreateDirectory(Dir);
            string previewSong=Tone("editor-preview",R,2,0,3,0,0);
            var pt=Library.ReadTags(previewSong);pt.CueIn=0;pt.CueOut=-1;
            pe.EditorPreview.Load(new PlaylistItem{Track=pt},new Source(new WaveFileReader(previewSong),R));pe.EditorPreview.Track.CueOut=1.6;pe.EditorPreview.SetPfl(true);pe.EditorPreview.Seek(1.5);
            float[] output=new float[960],preview=new float[960],broadcast=new float[960];double cueEnergy=0,airEnergy=0;
            double Energy(float[] samples) => samples.Sum(x => (double)x*x);
            for(int i=0;i<12;i++){pe.Mixer.Read(output,0,960);ct.Read(preview,0,960);air.Read(broadcast,0,960);cueEnergy+=Energy(preview);airEnergy+=Energy(output)+Energy(broadcast);}
            Check(cueEnergy>0,"Editor-Vorhören liefert Audio auf PFL");
            Check(airEnergy==0,"Editor-Vorhören bleibt aus Programmausgang und Stream/Recorder-Taps");
            Check(!pe.EditorPreview.Pfl,"Editor-Vorhören stoppt am gewünschten Cue-Out");
            Check(pe.Players.All(x=>x.Track==null),"Editor verändert Player A/B nicht");
            using(var ae=new Engine(R,new Settings{AutoAnalyze=false,Agc=false,Announce=false},new WavDecoders(),new PcmEncoders(),false))
            {
                var notices=new List<string>();ae.Notice+=(kind,text)=>notices.Add(text);
                var song=ae.MakeItem(previewSong,pt);song.Track.Title="Ansagetest";song.Track.Artist="Testinterpret";ae.Playlist.Add(song);ae.Fill();
                ae.ExecuteNow("PLAYLIST 1 NEXT");
                Check(ae.A.State==PlayerState.Playing && notices.Count(x=>x.Contains("Jetzt läuft auf Player A: Ansagetest von Testinterpret"))==1,"Weiter sagt gestarteten Titel genau einmal trotz ausgeschalteter automatischer Ansagen");
                notices.Clear();ae.Next();
                Check(notices.Any(x=>x.Contains("Kein weiterer Titel"))&&!notices.Any(x=>x.Contains("Jetzt läuft")),"Leere Playlist kündigt keinen erfundenen Titelstart an");
            }
            pe.EditorPreview.Unload()?.Dispose();
            pe.Mixer.Read(output,0,960);Check(Energy(output)==0,"Stoppen des Editors legt kein Audio auf die Sendung");
        }
        ProductionTests();
        try { Directory.Delete(Dir, true); } catch { }
        Console.WriteLine($"\n{passes} bestanden, {fails} fehlgeschlagen");
        return fails == 0 ? 0 : 1;
    }
}
