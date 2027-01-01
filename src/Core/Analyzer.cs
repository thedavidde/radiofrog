using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NAudio.Wave;

namespace Radiofrog.Core
{
    /// <summary>Ergebnis der Pegelanalyse eines Titels (wird zwischengespeichert).</summary>
    public sealed class AnalysisResult
    {
        public string Path;
        public long Size;
        public long Modified;
        public double Duration;
        public double CueIn;
        public double CueOut;
        public double StartNext;
        public double LoudnessDb;
        /// <summary>Integrierte Lautheit nach ITU-R BS.1770 / EBU R128 (LUFS); null = alte Analyse ohne Messung.</summary>
        public double? Lufs;
        public double PeakDb;
        /// <summary>Wellenform: 1000 Spitzenwerte 0…255, Base64.</summary>
        public string Peaks;
    }

    /// <summary>
    /// Automatische Cue-Punkte wie MIDI-Belegung (Auto-Cue): Stille am Anfang/Ende abschneiden,
    /// „Start Next“ dort, wo die Musik am Ende leiser wird. Läuft im Hintergrund, Ergebnisse werden zwischengespeichert.
    /// </summary>
    public sealed class Analyzer : IDisposable
    {
        readonly IDecoderFactory _dec;
        readonly Engine _engine;
        readonly BlockingCollection<string> _queue = new BlockingCollection<string>();
        readonly ConcurrentDictionary<string, AnalysisResult> _mem = new ConcurrentDictionary<string, AnalysisResult>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentQueue<AnalysisResult> _done = new ConcurrentQueue<AnalysisResult>();
        readonly HashSet<string> _queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Thread _thread;
        double _cueInDb = -42, _cueOutDb = -42, _startNextDb = -16, _maxOverlap = 12;
        public static string CacheDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "analyse");
        public int Pending => _queue.Count;

        public Analyzer(IDecoderFactory dec, Engine engine) { _dec = dec; _engine = engine; }

        public void Configure(Settings s)
        {
            _cueInDb = s.CueInDb; _cueOutDb = s.CueOutDb; _startNextDb = s.StartNextDb; _maxOverlap = s.MaxOverlap;
        }

        public void Enqueue(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (_queued) { if (!_queued.Add(path)) return; }
            if (_thread == null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "Radiofrog-Analyse", Priority = ThreadPriority.BelowNormal };
                try { _thread.SetApartmentState(ApartmentState.MTA); } catch { }
                _thread.Start();
            }
            _queue.Add(path);
        }

        void Run()
        {
            foreach (var path in _queue.GetConsumingEnumerable())
            {
                try
                {
                    var r = Cached(path) ?? Analyze(path);
                    if (r != null) _done.Enqueue(r);
                }
                catch { }
                lock (_queued) _queued.Remove(path);
            }
        }

        static string Key(string path)
        {
            using (var sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant()))).Replace("-", "").Substring(0, 24);
        }

        /// <summary>Zwischengespeichertes Ergebnis, wenn die Datei seitdem nicht geändert wurde.</summary>
        public AnalysisResult Cached(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                if (_mem.TryGetValue(path, out var m) && m.Size == fi.Length && m.Modified == fi.LastWriteTimeUtc.Ticks) return m;
                var r = JsonFile.Load<AnalysisResult>(System.IO.Path.Combine(CacheDir, Key(path) + ".json"));
                // Analysen ohne Lautheitsmessung (vor 1.0.5) gelten als veraltet → werden neu erstellt
                if (r != null && r.Lufs.HasValue && r.Size == fi.Length && r.Modified == fi.LastWriteTimeUtc.Ticks) { _mem[path] = r; return r; }
            }
            catch { }
            return null;
        }

        public AnalysisResult Analyze(string path)
        {
            var fi = new FileInfo(path);
            using (var ws = _dec.Open(path))
            {
                var r = Compute(ws.ToSampleProvider(), _cueInDb, _cueOutDb, _startNextDb, _maxOverlap);
                r.Path = path; r.Size = fi.Length; r.Modified = fi.LastWriteTimeUtc.Ticks;
                _mem[path] = r;
                try { JsonFile.Save(System.IO.Path.Combine(CacheDir, Key(path) + ".json"), r); } catch { }
                return r;
            }
        }

        /// <summary>Die eigentliche Analyse (unabhängig von Windows, daher testbar).</summary>
        public static AnalysisResult Compute(NAudio.Wave.ISampleProvider sp, double cueInDb, double cueOutDb, double startNextDb, double maxOverlap)
        {
            int rate = sp.WaveFormat.SampleRate, ch = sp.WaveFormat.Channels;
            int win = Math.Max(1, rate / 20); // 50 ms
            var peaks = new List<float>(); var rms = new List<float>();
            var kms = new List<double>();   // K-gewichtete Leistung je 50-ms-Fenster (Summe über Kanäle)
            var kw = new KWeighting(rate, ch);
            var buf = new float[win * ch];
            float maxPeak = 0;
            while (true)
            {
                int n = sp.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                float pk = 0; double sum = 0;
                for (int i = 0; i < n; i++) { var a = Math.Abs(buf[i]); if (a > pk) pk = a; sum += buf[i] * buf[i]; }
                peaks.Add(pk); rms.Add((float)Math.Sqrt(sum / n));
                kms.Add(kw.Process(buf, n) / Math.Max(1, n / ch));
                if (pk > maxPeak) maxPeak = pk;
                if (n < buf.Length) break;
            }
            double step = win / (double)rate;
            var r = new AnalysisResult { Duration = peaks.Count * step, Lufs = IntegratedLoudness(kms), PeakDb = Math.Round(Gain.ToDb(maxPeak), 2) };
            if (peaks.Count == 0) return r;

            float inTh = Gain.FromDb(cueInDb), outTh = Gain.FromDb(cueOutDb);
            int first = peaks.FindIndex(p => p > inTh);
            int last = peaks.FindLastIndex(p => p > outTh);
            if (first < 0) { first = 0; last = peaks.Count - 1; }
            r.CueIn = Math.Max(0, first * step - 0.02);
            r.CueOut = Math.Min(r.Duration, (last + 1) * step + 0.05);

            // Lautheit (Mittel der lauteren Hälfte) und geglätteter Verlauf (0,5 s)
            var loud = rms.Skip(first).Take(Math.Max(1, last - first + 1)).OrderByDescending(x => x).ToList();
            double avg = loud.Take(Math.Max(1, loud.Count / 2)).Average(x => (double)x);
            r.LoudnessDb = Gain.ToDb(avg);
            double th = Math.Min(Gain.FromDb(startNextDb), avg * Gain.FromDb(-8));
            // letzte Stelle, an der der (über 150 ms geglättete) Pegel noch über der Schwelle liegt
            int sn = last;
            for (int i = last; i >= first; i--)
            {
                double s = 0; int c = 0;
                for (int k = Math.Max(first, i - 1); k <= Math.Min(last, i + 1); k++) { s += rms[k]; c++; }
                if (s / c >= th) { sn = i; break; }
            }
            double startNext = (sn + 1) * step;
            if (startNext < r.CueOut - maxOverlap) startNext = r.CueOut - maxOverlap;
            r.StartNext = startNext >= r.CueOut - 0.3 ? r.CueOut : startNext;

            // Wellenform auf 1000 Punkte verdichten
            var wave = new byte[1000];
            for (int i = 0; i < wave.Length; i++)
            {
                int a = (int)((long)i * peaks.Count / wave.Length), b = (int)((long)(i + 1) * peaks.Count / wave.Length);
                float m = 0;
                for (int k = a; k < Math.Max(a + 1, b) && k < peaks.Count; k++) m = Math.Max(m, peaks[k]);
                wave[i] = (byte)Math.Min(255, Math.Round(Math.Sqrt(Math.Min(1, m)) * 255)); // Wurzel: leise Stellen sichtbarer
            }
            r.Peaks = Convert.ToBase64String(wave);
            return r;
        }

        /// <summary>
        /// Integrierte Lautheit (BS.1770-4): Blöcke à 400 ms mit 75 % Überlappung, absolutes Gate −70 LUFS,
        /// relatives Gate −10 LU. Eingang: K-gewichtete mittlere Leistung je 50-ms-Fenster.
        /// </summary>
        public static double? IntegratedLoudness(List<double> windows)
        {
            if (windows.Count < 8) return windows.Count == 0 ? (double?)null : Math.Round(-0.691 + 10 * Math.Log10(Math.Max(1e-12, windows.Average())), 2);
            var blocks = new List<double>();
            for (int i = 0; i + 8 <= windows.Count; i += 2)
            {
                double s = 0; for (int k = i; k < i + 8; k++) s += windows[k];
                blocks.Add(s / 8);
            }
            double Lk(double ms) => -0.691 + 10 * Math.Log10(Math.Max(1e-12, ms));
            var abs = blocks.Where(b => Lk(b) > -70).ToList();
            if (abs.Count == 0) return -70;
            double rel = Lk(abs.Average()) - 10;
            var gated = abs.Where(b => Lk(b) > rel).ToList();
            return Math.Round(Lk(gated.Count > 0 ? gated.Average() : abs.Average()), 2);
        }

        // ── Von Hand gesetzte Cue-Punkte je Datei merken (Intro, Start Next …) ──
        public sealed class ManualCues { public double CueIn, Intro = -1, FadeOut = -1, StartNext = -1, CueOut = -1, GainDb; public string Type, Album; public long Size, Modified; }
        static string CueFile(string path) => System.IO.Path.Combine(CacheDir, "cues", Key(path) + ".json");

        public void SaveCues(TrackInfo t)
        {
            try
            {
                var fi = new FileInfo(t.Path);
                JsonFile.Save(CueFile(t.Path), new ManualCues { CueIn = t.CueIn, Intro = t.Intro, FadeOut = t.FadeOut, StartNext = t.StartNext, CueOut = t.CueOut, GainDb = t.GainDb, Type = t.Type, Album = t.Album, Size = fi.Exists ? fi.Length : 0, Modified = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0 });
            }
            catch { }
        }

        /// <summary>Gemerkte Cue-Punkte anwenden (nur wenn die Datei seitdem nicht ausgetauscht wurde). true = gefunden.</summary>
        public bool ApplySavedCues(TrackInfo t)
        {
            try
            {
                var c = JsonFile.Load<ManualCues>(CueFile(t.Path));
                if (c == null) return false;
                var fi = new FileInfo(t.Path);
                if (fi.Exists && c.Size != 0 && (c.Size != fi.Length || c.Modified != fi.LastWriteTimeUtc.Ticks)) return false;
                t.CueIn = c.CueIn; t.Intro = c.Intro; t.FadeOut = c.FadeOut; t.StartNext = c.StartNext; t.CueOut = c.CueOut; t.GainDb = c.GainDb;
                if (!string.IsNullOrEmpty(c.Type)) t.Type = c.Type;
                if (c.Album != null) t.Album = c.Album;
                t.Analyzed = true;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Cue-Punkte übernehmen. Manuell gesetzte Werte (Analyzed = true) bleiben unangetastet.</summary>
        public void ApplyCues(TrackInfo t, AnalysisResult r)
        {
            if (t.Analyzed) return;
            if (r.Duration > 0) t.Duration = r.Duration;
            t.CueIn = r.CueIn;
            t.CueOut = r.CueOut;
            t.StartNext = t.Type == "music" ? r.StartNext : r.CueOut;
            t.Analyzed = true;
        }

        /// <summary>Steuer-Thread: fertige Analysen auf Playlist-Einträge übertragen.</summary>
        public void Deliver()
        {
            bool any = false;
            while (_done.TryDequeue(out var r))
            {
                foreach (var it in _engine.Playlist)
                    if (string.Equals(it.Track.Path, r.Path, StringComparison.OrdinalIgnoreCase) && it.Track.Lufs != r.Lufs)
                    {
                        // Lautheit gilt immer – auch bei manuell bearbeiteten Cue-Punkten
                        it.Track.Lufs = r.Lufs;
                        any = true;
                    }
                foreach (var it in _engine.Playlist)
                    if (string.Equals(it.Track.Path, r.Path, StringComparison.OrdinalIgnoreCase) && !it.Track.Analyzed)
                    {
                        // Laufende Titel nicht mehr verschieben (Cue-In) – nur Ende/Start-Next
                        bool running = it.State == ItemState.Playing;
                        double cueIn = it.Track.CueIn;
                        ApplyCues(it.Track, r);
                        if (running) it.Track.CueIn = cueIn;
                        any = true;
                    }
                foreach (var page in _engine.Carts.Pages)
                    foreach (var s in page.Slots)
                        if (string.Equals(s.Path, r.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            if (s.Duration <= 0) { s.Duration = r.Duration; any = true; }
                            if (s.Lufs != r.Lufs) { s.Lufs = r.Lufs; any = true; }
                        }
            }
            if (any) _engine.Changed();
        }

        public void Dispose() { _queue.CompleteAdding(); }
    }

    /// <summary>K-Filter nach ITU-R BS.1770 (Höhenanhebung + Hochpass), Koeffizienten für beliebige Abtastraten.</summary>
    public sealed class KWeighting
    {
        readonly int _ch;
        readonly double b0, b1, b2, a1, a2;      // Stufe 1: High-Shelf
        readonly double c1, c2;                  // Stufe 2: Hochpass (b = 1, −2, 1)
        readonly double[] z1, z2, y1, y2;        // Zustände je Kanal

        public KWeighting(int rate, int channels)
        {
            _ch = Math.Max(1, channels);
            double f0 = 1681.974450955533, G = 3.999843853973347, Q = 0.7071752369554196;
            double K = Math.Tan(Math.PI * f0 / rate), Vh = Math.Pow(10, G / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
            double a0 = 1 + K / Q + K * K;
            b0 = (Vh + Vb * K / Q + K * K) / a0; b1 = 2 * (K * K - Vh) / a0; b2 = (Vh - Vb * K / Q + K * K) / a0;
            a1 = 2 * (K * K - 1) / a0; a2 = (1 - K / Q + K * K) / a0;
            f0 = 38.13547087602444; Q = 0.5003270373238773; K = Math.Tan(Math.PI * f0 / rate);
            double d0 = 1 + K / Q + K * K;
            c1 = 2 * (K * K - 1) / d0; c2 = (1 - K / Q + K * K) / d0;
            z1 = new double[_ch]; z2 = new double[_ch]; y1 = new double[_ch]; y2 = new double[_ch];
        }

        /// <summary>Filtert n Werte (interleaved) und gibt die Summe der Quadrate über alle Kanäle zurück (Kanalgewicht 1, nur L/R).</summary>
        public double Process(float[] buf, int n) => Process(buf, 0, n);

        public double Process(float[] buf, int offset, int n)
        {
            double sum = 0;
            for (int k = 0; k < n; k++)
            {
                int i = offset + k;
                int c = k % _ch;
                if (c > 1) continue; // nur Stereo-Kanäle (bei 5.1 wären die übrigen anders gewichtet)
                double x = buf[i];
                // Stufe 1 (Direktform II transponiert)
                double s1 = b0 * x + z1[c];
                z1[c] = b1 * x - a1 * s1 + z2[c];
                z2[c] = b2 * x - a2 * s1;
                // Stufe 2
                double s2 = s1 + y1[c];
                y1[c] = -2 * s1 - c1 * s2 + y2[c];
                y2[c] = s1 - c2 * s2;
                sum += s2 * s2;
            }
            return sum;
        }
    }
}
