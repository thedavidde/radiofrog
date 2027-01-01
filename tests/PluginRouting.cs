using System;
using System.Linq;
using NAudio.Wave;
using Radiofrog.Core;

static partial class T
{
    sealed class PluginTap : IAudioTap
    {
        public float[] Last;
        public void Write(float[] buffer, int count) { Last = new float[count]; Samples.Copy(buffer, 0, Last, 0, count); }
    }
    static void PluginRoutingRegressions()
    {
        const int rate = 48000;
        using var engine = new Engine(rate, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        engine.Log.WriteFiles = false;
        var mixer = engine.Mixer; mixer.MonitorMics = true; mixer.LimiterOn = false;
        var tap = new PluginTap(); mixer.AddTap(tap);
        int hookCalls = 0;
        mixer.ProgramEffects = (b, o, n) => { hookCalls++; for (int i = o; i < o + n; i++) b[i] = .25f; };
        var buffer = new float[512]; mixer.Read(buffer, 0, buffer.Length);
        Check(hookCalls == 1 && buffer.All(x => x == .25f) && tap.Last.All(x => x == .25f), "Plugin hook feeds both program and stream/recording taps");
        var cue = new PluginTap(); mixer.SetCueTap(cue);
        var path = Tone("plugin-pfl", rate, 2, 0, 1, 0, 0);
        engine.EditorPreview.Load(new PlaylistItem { Track = new TrackInfo { Path = path, Duration = 1 } }, new Source(new WaveFileReader(path), rate));
        engine.EditorPreview.SetPfl(true); mixer.PflLevel = 1;
        mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.All(x => x == .25f) && cue.Last.Any(x => Math.Abs(x - .25f) > .01f), "PFL retains its own unprocessed signal");
        mixer.ProgramEffects = (b, o, n) => { for (int i = o; i < o + n; i++) b[i] = 4; };
        mixer.LimiterOn = true; mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.Max(Math.Abs) <= Gain.FromDb(-1) + 1e-6, "Final limiter remains after the plugin rack");
        mixer.LimiterOn = false; mixer.MonitorMics = false; mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.All(x => x == 0) && tap.Last.All(x => x == 4), "Mic-free local monitoring remains dry while the full program taps include effects");
        mixer.ProgramEffects = null; mixer.MonitorMics = true; mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.All(x => x == 0) && tap.Last.All(x => x == 0), "Removing the rack restores the unprocessed program path");
        // Mithören aus: Lautsprecher stumm (nach kurzer Rampe), Stream/Aufnahme-Abgriff unverändert
        mixer.ProgramEffects = (b2, o, n) => { for (int i = o; i < o + n; i++) b2[i] = .5f; };
        Check(engine.ExecuteNow("MONITOR OFF") && mixer.MonitorMute, "MONITOR OFF mutes local monitoring");
        for (int i = 0; i < 20; i++) mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.All(x => x == 0) && tap.Last.All(x => x == .5f), "Muted monitor keeps feeding stream and recording");
        Check(engine.ExecuteNow("MONITOR ON/OFF") && !mixer.MonitorMute, "MONITOR ON/OFF toggles back");
        for (int i = 0; i < 20; i++) mixer.Read(buffer, 0, buffer.Length);
        Check(buffer.All(x => x == .5f) && tap.Last.All(x => x == .5f), "Monitoring returns at full level");
        mixer.ProgramEffects = null;
        GuestFeedRegression();
    }

    sealed class PeakTap : IAudioTap
    {
        public float Peak;
        public void Write(float[] buffer, int count) { for (int i = 0; i < count; i++) Peak = Math.Max(Peak, Math.Abs(buffer[i])); }
    }

    /// <summary>Gast-Feed (zweiter Abhörausgang → Discord): Mikro immer, Gäste-Leitung nie, Musik nur nach GUESTMUSIC ON.</summary>
    static void GuestFeedRegression()
    {
        const int rate = 48000;
        using var e = new Engine(rate, new Settings { AutoAnalyze = false, Normalize = false, Agc = false, MicAgc = false, GuestFeedByKey = true }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        e.ApplySettings();
        var m = e.Mixer; m.LimiterOn = false;
        var all = new PeakTap(); var guest = new PeakTap();
        m.AddTap(all); m.AddTap(guest); m.SetGuestTap(guest);
        var mic = e.Inputs[0]; mic.Attach(rate, 1); mic.On = false; mic.TargetLatency = 0.01;
        var aux = e.Inputs[4]; aux.Attach(rate, 1); aux.On = true; aux.TargetLatency = 0.01;
        var sig = new float[480]; for (int i = 0; i < sig.Length; i++) sig[i] = 0.3f * (float)Math.Sin(2 * Math.PI * 300 * i / rate);
        var path = Tone("guest-music", rate, 2, 0, 20, 0, 0, 440, 0.5);
        var slot = e.Carts.Slot(0, 0); slot.Path = path; slot.Duration = 20; e.Carts.Toggle(0, 0);
        var ob = new float[960];
        void Run(int blocks, bool feedMic, bool feedAux) { all.Peak = 0; guest.Peak = 0; for (int k = 0; k < blocks; k++) { if (feedMic) mic.Feed(sig, sig.Length); if (feedAux) aux.Feed(sig, sig.Length); m.Read(ob, 0, ob.Length); } }
        Run(40, false, true);
        Check(all.Peak > 0.2f && guest.Peak < 0.001f, $"Gast-Feed ohne Taste: Programm hat Musik+Aux ({all.Peak:0.00}), der Gast nichts davon ({guest.Peak:0.000})");
        Check(e.ExecuteNow("GUESTMUSIC ON") && m.GuestMusic, "GUESTMUSIC ON schaltet die Musik für den Gast an");
        Run(60, false, false);
        Check(guest.Peak > 0.2f, $"Gast hört die Musik ({guest.Peak:0.00})");
        Check(e.ExecuteNow("GUESTMUSIC ON/OFF") && !m.GuestMusic, "GUESTMUSIC ON/OFF schaltet zurück");
        Run(60, false, false);
        Run(40, false, false);
        Check(guest.Peak < 0.001f, $"Musik für den Gast nach OFF wieder still ({guest.Peak:0.000})");
        mic.On = true;
        Run(40, true, false);
        Check(guest.Peak > 0.1f && guest.Peak < 0.5f, $"Eigenes Mikro kommt immer beim Gast an, ohne Musik ({guest.Peak:0.00})");
        e.Settings.GuestFeedByKey = false; e.ApplySettings();
        Run(40, false, false);
        Check(guest.Peak > 0.1f, $"Funktion aus → zweiter Ausgang bekommt wie bisher alles (Musik, durch offenes Mikro abgesenkt) ({guest.Peak:0.00})");
    }
}
