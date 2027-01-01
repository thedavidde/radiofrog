using System;
using Radiofrog.Core;
static partial class T {
 // Synthetisches „Gespräch“: Stimme (Grundton + Obertöne, Silbentakt), Lüfterrauschen, Atmen, Klicks.
 static void NoiseFilterRegressions() {
  const int R = 48000; int secs = 12; int n = R * secs;
  var rnd = new Random(7);
  float[] voice = new float[n], noise = new float[n], breath = new float[n], click = new float[n];
  for (int i = 0; i < n; i++) {
   double t = i / (double)R;
   double sy = Math.Max(0, Math.Sin(2 * Math.PI * 3.5 * t)); // Silben
   bool speaking = (t % 4.0) < 2.0;                           // 2 s reden, 2 s Pause
   double v = 0; for (int h = 1; h <= 6; h++) v += Math.Sin(2 * Math.PI * 140 * h * t) / h;
   voice[i] = speaking ? (float)(0.12 * v * (0.4 + 0.6 * sy)) : 0f;
   noise[i] = (float)((rnd.NextDouble() * 2 - 1) * 0.004 + Math.Sin(2 * Math.PI * 50 * t) * 0.002);
   bool br = (t % 4.0) > 2.6 && (t % 4.0) < 3.1;              // Atmen in der Pause
   breath[i] = br ? (float)((rnd.NextDouble() * 2 - 1) * 0.02 * Math.Sin(Math.PI * ((t % 4.0) - 2.6) / 0.5)) : 0f;
   click[i] = (i % (R * 2) == R / 3 + 700 && !speaking) ? 0.3f : 0f;
  }
  var x = new float[n * 2];
  for (int i = 0; i < n; i++) { float s = voice[i] + noise[i] + breath[i] + click[i]; x[2 * i] = s; x[2 * i + 1] = s; }
  // Referenz „nur Rauschen“ (Pause ohne Atmen) und „nur Stimme“ messen
  Func<float[], double, double, double> rms = (a, t0, t1) => { double e = 0; int c = 0; for (int i = (int)(t0 * R) * 2; i < (int)(t1 * R) * 2; i += 2) { e += a[i] * a[i]; c++; } return Math.Sqrt(e / Math.Max(1, c)); };
  double Db(double v) => 20 * Math.Log10(Math.Max(v, 1e-9));
  foreach (int level in new[] { 0, 9, 1, 2, 3 }) {
   var y = (float[])x.Clone();
   var f = new NoiseFilter(R) { Level = level };
   // in Stücken wie der Audio-Thread (480 Frames)
   for (int o = 0; o < y.Length; o += 960) f.Process(y, o, Math.Min(960, y.Length - o));
   bool bad = false; foreach (var v in y) if (float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 2) { bad = true; break; }
   Check(!bad, $"Noise filter level {level}: no NaN/overflow");
   // zweite Hälfte (eingeschwungen): Pause-Rauschen 6.2–6.5 s, Atmen 6.7–7.0 s, Stimme 8.2–9.8 s
   double noiseIn = rms(x, 6.1, 6.5), noiseOut = rms(y, 6.1, 6.5);
   double breathIn = rms(x, 6.8, 7.0), breathOut = rms(y, 6.8, 7.0);
   double voiceIn = rms(x, 8.3, 9.7), voiceOut = rms(y, 8.3, 9.7);
   Console.WriteLine($"  [noise level {level}] noise {Db(noiseIn):0.0}→{Db(noiseOut):0.0} dB, breath {Db(breathIn):0.0}→{Db(breathOut):0.0} dB, voice {Db(voiceIn):0.0}→{Db(voiceOut):0.0} dB");
   if (level == 9) Check(Math.Abs(Db(voiceOut) - Db(voiceIn)) < 0.1 && Math.Abs(Db(noiseOut) - Db(noiseIn)) < 0.1, "Noise filter pass-through (unity gains) reconstructs the signal");
   else if (level == 0) Check(Math.Abs(Db(voiceOut) - Db(voiceIn)) < 0.01 && Math.Abs(y[12345] - x[12345]) < 1e-9, "Noise filter off leaves audio untouched");
   else {
    Check(Db(voiceOut) > Db(voiceIn) - (level == 3 ? 3.5 : 2.0), $"Noise filter level {level}: voice keeps level (loss {Db(voiceIn) - Db(voiceOut):0.0} dB)");
    Check(Db(noiseOut) < Db(noiseIn) - (level == 1 ? 4 : level == 2 ? 8 : 12), $"Noise filter level {level}: steady noise reduced ({Db(noiseIn) - Db(noiseOut):0.0} dB)");
    if (level >= 2) Check(Db(breathOut) < Db(breathIn) - 6, $"Noise filter level {level}: breathing reduced ({Db(breathIn) - Db(breathOut):0.0} dB)");
   }
  }
 }
}
static partial class T {
 static void MicOpenWarningRegressions() {
  var path = Tone("micwarn", 48000, 2, 0, 20, 0, 0);
  var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, MicOpenWarnSeconds = 2 }, new WavDecoders(), new PcmEncoders(), false);
  e.Log.WriteFiles = false;
  var msgs = new System.Collections.Generic.List<string>();
  e.Notice += (k, t) => msgs.Add(k + ":" + t);
  try {
   e.Inputs[0].Attach(48000, 2); e.Inputs[0].On = true; e.Inputs[0].Name = "Moderation";
   e.Inputs[4].Attach(48000, 2); e.Inputs[4].On = true; e.Inputs[4].Name = "Gast";
   for (int i = 0; i < 4; i++) { System.Threading.Thread.Sleep(300); e.MicOpenTick(); }
   Check(!msgs.Exists(m => m.StartsWith("warn:")), "Mic open without music: no warning");
   e.Playlist.Add(new PlaylistItem { Track = new TrackInfo { Path = path, Duration = 20 } });
   e.Next();
   for (int i = 0; i < 12; i++) { System.Threading.Thread.Sleep(300); e.MicOpenTick(); }
   Check(msgs.Exists(m => m.StartsWith("warn:") && m.Contains("Moderation")), "Open mic during music warns after the configured time");
   Check(!msgs.Exists(m => m.StartsWith("warn:") && m.Contains("Gast")), "Guest line (Aux) never triggers the open-mic warning");
   int n = msgs.FindAll(m => m.StartsWith("warn:")).Count;
   Check(n >= 1 && n <= 2, "Open-mic warning is not repeated every tick");
   e.Inputs[0].On = false; e.MicOpenTick();
   Check(e.Inputs[0].OpenWithMusicSeconds == 0, "Mic off resets the open-mic clock");
  } finally { e.Dispose(); }
 }
}
