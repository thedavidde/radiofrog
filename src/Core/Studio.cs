using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NAudio.Wave;

namespace Radiofrog.Core
{
    /// <summary>Ein Baustein der Sendung: Musik, Jingle, Moderation (Voicetrack) oder Sonstiges.</summary>
    public sealed class StudioItem
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 10);
        public TrackInfo Track = new TrackInfo();
        /// <summary>Überblendung zum nächsten Baustein in Sekunden; −1 = Voreinstellung der Sendung.</summary>
        public double Transition = -1;
        /// <summary>Nur Moderation: über das Intro der Musik davor sprechen statt dahinter.</summary>
        public bool OverMusic;
        /// <summary>Von Hand auf der Zeitleiste platziert: <see cref="Start"/> gilt dann genau; sonst ordnet das Studio selbst an.</summary>
        public bool Manual;
        public double Start;
        /// <summary>Eigene Ein-/Ausblendung in Sekunden; −1 = aus der Überlappung mit dem Nachbarn ableiten.</summary>
        public double FadeIn = -1, FadeOut = -1;
        [JsonIgnore] public string Kind => Track.Type == "voice" ? global::Radiofrog.Core.L.T("Moderation") : Track.Type == "jingle" ? "Jingle" : Track.Type == "music" ? global::Radiofrog.Core.L.T("Musik") : Track.Type == "ad" ? global::Radiofrog.Core.L.T("Werbung") : global::Radiofrog.Core.L.T("Sonstiges");
    }

    public sealed class StudioProject
    {
        public int FormatVersion = 1;
        public string Title = "Meine Sendung";
        public double DefaultTransition = 3;
        public double MasterDb = -1;
        public bool Normalize = true;
        public List<StudioItem> Items = new List<StudioItem>();

        public static readonly (string Key, string Name, double Seconds)[] Presets =
        {
            ("hart", "Hart (ohne Überblendung)", 0), ("kurz", "Kurz (1 Sekunde)", 1), ("normal", "Normal (3 Sekunden)", 3), ("weich", "Weich (6 Sekunden)", 6), ("lang", "Lang (10 Sekunden)", 10),
        };

        public double TransitionAfter(int i) => Items[i].Transition >= 0 ? Items[i].Transition : DefaultTransition;

        public string TransitionName(int i)
        {
            double t = TransitionAfter(i);
            foreach (var p in Presets) if (Math.Abs(p.Seconds - t) < 0.01) return p.Seconds == 0 ? global::Radiofrog.Core.L.T("harter Schnitt") : global::Radiofrog.Core.L.F("{0} Sekunden", p.Seconds);
            return global::Radiofrog.Core.L.F("{0:0.#} Sekunden", t);
        }

        /// <summary>Baut daraus die zeitliche Anordnung (gleiche Render-Basis wie früher Frogmix). Von Hand gesetzte Startzeiten gelten genau, alles andere ordnet das Studio an.</summary>
        public ProductionProject Compile(Func<double?, double> loudnessCorrection, List<string> warnings = null)
        {
            if (Items.Count == 0) throw new InvalidOperationException(global::Radiofrog.Core.L.T("Die Sendung ist noch leer."));
            var p = new ProductionProject { Title = Title, MasterDb = MasterDb, DuckVoice = true };
            foreach (var it in Items)
            {
                var t = it.Track.Clone();
                if (Normalize && t.Type != "voice") t.GainDb += loudnessCorrection?.Invoke(t.Lufs) ?? 0;
                p.Clips.Add(new ProductionClip { Id = it.Id, Track = t });
            }
            double at = 0;
            for (int i = 0; i < p.Clips.Count; i++)
            {
                var c = p.Clips[i]; c.Start = Items[i].Manual ? Math.Max(0, Items[i].Start) : at;
                double cross = 0;
                if (i + 1 < p.Clips.Count)
                {
                    var next = p.Clips[i + 1];
                    cross = TransitionAfter(i);
                    if (next.Track.Type == "voice") cross = Math.Min(cross, 1);   // Moderation beginnt, während die Musik ausklingt
                    if (c.Track.Type == "voice") cross = Math.Min(cross, 0.3);    // Sprache nie lange überblenden
                    cross = Math.Max(0, Math.Min(cross, Math.Min(c.Length / 2, next.Length / 2)));
                }
                at = Math.Max(0, c.End - cross);
            }
            for (int i = 1; i < p.Clips.Count; i++)
            {
                if (!Items[i].OverMusic || Items[i].Manual || p.Clips[i].Track.Type != "voice") continue;
                var music = p.Clips[i - 1];
                if (music.Track.Type != "music") { warnings?.Add(global::Radiofrog.Core.L.F("„{0}“: Über Musik geht nur nach einem Musiktitel.", Items[i].Track.Display)); continue; }
                if (p.Clips[i].Length > music.Length) { warnings?.Add(global::Radiofrog.Core.L.F("„{0}“ ist länger als die Musik davor und läuft deshalb dahinter.", Items[i].Track.Display)); continue; }
                ProductionEditing.PutVoiceOverMusic(p, i);
                if (i + 1 < p.Clips.Count && !Items[i + 1].Manual)
                {
                    var next = p.Clips[i + 1];
                    double cross = Math.Max(0, Math.Min(TransitionAfter(i - 1), Math.Min(music.Length / 2, next.Length / 2)));
                    double delta = music.End - cross - next.Start;
                    for (int k = i + 1; k < p.Clips.Count; k++) if (!Items[k].Manual) p.Clips[k].Start = Math.Max(0, p.Clips[k].Start + delta);
                }
            }
            // Blenden aus der tatsächlichen Überlappung: wo sich zwei Bausteine überlagern, blendet der frühere aus und der spätere ein
            for (int i = 0; i < p.Clips.Count; i++) { p.Clips[i].FadeIn = 0; p.Clips[i].FadeOut = 0; }
            for (int i = 0; i + 1 < p.Clips.Count; i++)
            {
                var a = p.Clips[i]; var b = p.Clips[i + 1];
                double overlap = Math.Min(a.End - b.Start, Math.Min(a.Length, b.Length));
                if (overlap <= 0.01 || b.Start < a.Start) continue;
                if (b.Track.Type == "voice" && b.End <= a.End + 0.01) continue; // Sprache über Musik: Musik wird per Ducking leiser
                a.FadeOut = Math.Max(a.FadeOut, Math.Min(overlap, a.Length)); b.FadeIn = Math.Max(b.FadeIn, Math.Min(overlap, b.Length));
            }
            for (int i = 0; i < p.Clips.Count; i++)
            {
                var c = p.Clips[i]; var it = Items[i];
                if (it.FadeIn >= 0) c.FadeIn = Math.Min(it.FadeIn, c.Length);
                if (it.FadeOut >= 0) c.FadeOut = Math.Min(it.FadeOut, c.Length);
            }
            p.Validate();
            return p;
        }

        /// <summary>Gesamtlänge der Sendung in Sekunden (0 bei Fehlern).</summary>
        public double TotalSeconds(Func<double?, double> corr) { try { return Compile(corr).Duration; } catch { return 0; } }

        /// <summary>Musikfolge als Text („1. 00:00 Interpret – Titel“), z. B. für Sendeprotokoll oder Beschreibung.</summary>
        public string TrackList(Func<double?, double> corr)
        {
            var p = Compile(corr);
            var sb = new StringBuilder();
            sb.AppendLine(Title); sb.AppendLine();
            int n = 0;
            for (int i = 0; i < p.Clips.Count; i++)
            {
                var c = p.Clips[i];
                if (c.Track.Type != "music") continue;
                sb.AppendLine(++n + ". " + TimeSpan.FromSeconds(Math.Max(0, c.Start)).ToString(p.Duration >= 3600 ? @"h\:mm\:ss" : @"mm\:ss") + "  " + c.Track.Display);
            }
            return sb.ToString();
        }
    }

    /// <summary>Nimmt eine Moderation (Mikrofon-Eingang) als WAV auf – ohne Musik, ohne Umweg über die Sendung.</summary>
    public sealed class VoiceRecorder : IAudioTap
    {
        readonly int _rate; readonly FloatRing _ring; Thread _thread; volatile bool _stop;
        public string File { get; private set; }
        public double Seconds { get; private set; }
        public string Error { get; private set; }
        public bool Running => _thread != null;
        /// <summary>Spitzenpegel seit dem letzten Abfragen (0…1) – für die Pegelanzeige.</summary>
        public float Peak { get { var p = _peak; _peak = 0; return p; } }
        float _peak;

        public VoiceRecorder(int rate) { _rate = rate; _ring = new FloatRing(rate * 2 * 20); }

        public static string DefaultFolder()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Radiofrog Moderationen");
            Directory.CreateDirectory(dir); return dir;
        }

        public void Write(float[] buf, int count)
        {
            if (!Running) return;
            float pk = 0; for (int i = 0; i < count; i++) { var a = Math.Abs(buf[i]); if (a > pk) pk = a; }
            if (pk > _peak) _peak = pk;
            _ring.Write(buf, 0, count);
        }

        public string Start(string folder = null, string name = null)
        {
            if (Running) return File;
            Error = null; Seconds = 0; _stop = false; _ring.Clear();
            var dir = string.IsNullOrWhiteSpace(folder) ? DefaultFolder() : folder; Directory.CreateDirectory(dir);
            File = Path.Combine(dir, (string.IsNullOrWhiteSpace(name) ? "Moderation " : name + " ") + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            var path = File;
            _thread = new Thread(() => Run(path)) { IsBackground = true, Name = "Radiofrog-Voicetrack" };
            try { _thread.SetApartmentState(ApartmentState.MTA); } catch { }
            _thread.Start();
            return path;
        }

        void Run(string path)
        {
            try
            {
                var buf = new float[_rate / 10 * 2];
                using (var w = new WaveFileWriter(path, new WaveFormat(_rate, 16, 2)))
                {
                    long frames = 0;
                    while (!_stop || _ring.Count > 0)
                    {
                        int n = _ring.Read(buf, 0, buf.Length, 2, 200);
                        if (n <= 0) { if (_stop) break; continue; }
                        w.WriteSamples(buf, 0, n); frames += n / 2; Seconds = frames / (double)_rate;
                    }
                }
            }
            catch (Exception ex) { Error = ex.Message; }
        }

        /// <summary>Beendet die Aufnahme; gibt den Dateipfad zurück (null bei Fehler oder fast leerer Aufnahme).</summary>
        public string Stop()
        {
            var t = _thread; if (t == null) return null;
            _stop = true; t.Join(5000); _thread = null;
            if (Error != null || Seconds < 0.3) { try { if (System.IO.File.Exists(File)) System.IO.File.Delete(File); } catch { } return null; }
            return File;
        }
    }

    /// <summary>MP3-Ausgabe aus einer fertig gerenderten WAV-Datei. Plattformen können <see cref="FileEncoder"/> ersetzen (Linux: ffmpeg direkt).</summary>
    public static class StudioExport
    {
        public static Action<string, string, int, CancellationToken> FileEncoder;

        public static void ToMp3(IEncoderFactory encoders, string wav, string mp3, int kbps, int rate, CancellationToken cancel)
        {
            var temp = mp3 + ".tmp";
            try
            {
                if (FileEncoder != null) FileEncoder(wav, temp, kbps, cancel);
                else
                {
                    using (var enc = encoders.Create("mp3", rate, kbps))
                    using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write))
                    using (var r = new WaveFileReader(wav))
                    {
                        var sp = r.ToSampleProvider(); var buf = new float[rate / 2 * 2];
                        int n;
                        while ((n = sp.Read(buf, 0, buf.Length)) > 0) { cancel.ThrowIfCancellationRequested(); var b = enc.Encode(buf, n); fs.Write(b, 0, b.Length); }
                        // Windows-Encoder geben den Rest erst nach weiterem Input frei: kurzer Stille-Nachlauf
                        var silence = new float[rate * 2];
                        for (int k = 0; k < 3; k++) { var b = enc.Encode(silence, silence.Length); fs.Write(b, 0, b.Length); }
                    }
                }
                if (File.Exists(mp3)) File.Delete(mp3);
                File.Move(temp, mp3);
            }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
        }
    }
}
