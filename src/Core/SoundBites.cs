using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// O-Töne in einer Datei finden: Ein Interview am Stück hat zwischen den Antworten Pausen. Die Datei wird einmal
    /// in 20-ms-Fenster zerlegt (Pegel in dB); daraus ergeben sich je nach Schwelle und Mindestpause die einzelnen O-Töne.
    /// Die Datei selbst wird nie verändert – jeder O-Ton ist später ein Playlist-Eintrag mit eigenem Cue-In/Cue-Out.
    /// </summary>
    public static class SoundBites
    {
        public const double Window = 0.02;
        static readonly Dictionary<string, (long Size, long Modified, float[] Db)> Cache = new Dictionary<string, (long, long, float[])>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Pegelverlauf (dBFS je 20 ms) der Datei, zwischengespeichert solange die Datei unverändert ist.</summary>
        public static float[] Envelope(IDecoderFactory decoders, string path)
        {
            var fi = new FileInfo(path);
            lock (Cache) if (Cache.TryGetValue(path, out var c) && c.Size == fi.Length && c.Modified == fi.LastWriteTimeUtc.Ticks) return c.Db;
            float[] db;
            using (var ws = decoders.Open(path)) db = Envelope(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(ws));
            lock (Cache) { if (Cache.Count > 8) Cache.Clear(); Cache[path] = (fi.Length, fi.LastWriteTimeUtc.Ticks, db); }
            return db;
        }

        public static float[] Envelope(NAudio.Wave.ISampleProvider sp)
        {
            int rate = sp.WaveFormat.SampleRate, ch = sp.WaveFormat.Channels;
            var buf = new float[Math.Max(1, (int)(rate * Window)) * ch];
            var list = new List<float>();
            while (true)
            {
                int n = sp.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                double sum = 0;
                for (int i = 0; i < n; i++) sum += buf[i] * buf[i];
                list.Add((float)Gain.ToDb((float)Math.Sqrt(sum / n)));
                if (n < buf.Length) break;
            }
            return list.ToArray();
        }

        /// <summary>
        /// O-Töne aus dem Pegelverlauf: alles unter <paramref name="thresholdDb"/> gilt als Pause; Pausen ab
        /// <paramref name="minGap"/> Sekunden trennen. Kürzere Stücke als <paramref name="minLength"/> (Klicks, Atmer) fallen weg.
        /// </summary>
        public static List<(double In, double Out)> Detect(float[] db, double thresholdDb = -45, double minGap = 0.8, double minLength = 0.6)
        {
            var result = new List<(double, double)>();
            if (db == null || db.Length == 0) return result;
            int gapWin = Math.Max(1, (int)Math.Round(minGap / Window));
            int start = -1, lastLoud = -1;
            for (int i = 0; i <= db.Length; i++)
            {
                bool loud = i < db.Length && db[i] >= thresholdDb;
                if (loud)
                {
                    if (start < 0) start = i;
                    lastLoud = i;
                }
                else if (start >= 0 && (i == db.Length || i - lastLoud >= gapWin))
                {
                    Add(start, lastLoud);
                    start = -1;
                }
            }
            return result;

            void Add(int a, int b)
            {
                double dur = db.Length * Window;
                double from = Math.Max(0, a * Window - 0.05), to = Math.Min(dur, (b + 1) * Window + 0.15);
                if (to - from >= minLength) result.Add((Math.Round(from, 3), Math.Round(to, 3)));
            }
        }
    }
}
