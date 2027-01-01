using System;
using System.Linq;
using NAudio.Wave;
using Radiofrog.Core;

static partial class T
{
    static void SoundBitesRegressions()
    {
        Console.WriteLine("O-Töne");
        // drei „Antworten“ (Ton) mit 1,5 s Pause dazwischen und einem kurzen Klick in der zweiten Pause
        const int rate = 48000;
        var data = new float[rate * 12 * 2];
        void Fill(double from, double to, float amp) { for (int i = (int)(from * rate); i < (int)(to * rate); i++) { var v = amp * (float)Math.Sin(2 * Math.PI * 300 * i / rate); data[2 * i] = v; data[2 * i + 1] = v; } }
        Fill(0.5, 3.0, .3f); Fill(4.5, 7.0, .3f); Fill(7.6, 7.62, .5f); Fill(8.5, 11.0, .3f);
        var db = SoundBites.Envelope(new RawSource(data, rate));
        var segs = SoundBites.Detect(db, -45, 0.8);
        Check(segs.Count == 3, "Drei O-Töne erkannt (ist " + segs.Count + ")");
        Check(segs.Count == 3 && Math.Abs(segs[0].In - 0.45) < .05 && Math.Abs(segs[2].Out - 11.15) < .05, "Grenzen mit kleinem Vor-/Nachlauf");
        Check(SoundBites.Detect(db, -45, 2.0).Count == 1, "Längere Mindestpause fasst alles zusammen");

        using var e = new Engine(rate, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        var path = Tone("otone", rate, 2, 0, 12, 0, 0);
        var it = e.MakeItem(path); it.Track.Title = "Interview"; e.Insert(-1, new[] { it });
        int n = e.SplitIntoSoundBites(it.Id, segs, true);
        e.Pump();
        Check(n == 3 && e.Playlist.Count == 3 && e.Playlist.All(i => i.Track.Segment > 0 && i.StopAfter), "Eintrag in drei O-Töne aufgeteilt, Stopp nach jedem");
        Check(e.Playlist[1].Track.Title == "Interview – O-Ton 2" && Math.Abs(e.Playlist[1].Track.CueIn - segs[1].In) < 1e-6 && Math.Abs(e.Playlist[1].Track.CueOut - segs[1].Out) < 1e-6, "Titel und Cue-Punkte je O-Ton");
    }

    sealed class RawSource : ISampleProvider
    {
        readonly float[] _d; int _pos;
        public RawSource(float[] d, int rate) { _d = d; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2); }
        public WaveFormat WaveFormat { get; }
        public int Read(float[] buffer, int offset, int count) { int n = Math.Min(count, _d.Length - _pos); Array.Copy(_d, _pos, buffer, offset, n); _pos += n; return n; }
    }
}
