using System;
using System.Collections.Generic;
using NAudio.Wave;

namespace Radiofrog.Core
{
    /// <summary>
    /// Mikrofon- oder Line-Eingang (ein Aufnahmegerät). Das Gerät läuft mit eigenem Takt;
    /// ein kleiner Puffer gleicht das aus und wird auf wenige Millisekunden Latenz begrenzt.
    /// </summary>
    public sealed class InputChannel
    {
        public readonly int Number;
        public string Name;
        public bool On;
        public double Fader = 0.85;
        public double GainDb;
        /// <summary>Senkt bei „An“ die Musik ab (Talkover). Für Gäste-Leitungen oft aus.</summary>
        public bool Ducks = true;
        public bool Connected { get; private set; }
        public string Status = global::Radiofrog.Core.L.T("nicht eingerichtet");
        public readonly Meter Meter = new Meter();
        public Ramp OnRamp;
        /// <summary>Mikrofon-Automatik: hebt leise Stimmen auf Sprechlautstärke (Pausen bleiben leise).</summary>
        public Agc Agc;
        /// <summary>Rauschfilter (Lüfter, Atmen, Tastaturklappern); Stufe 0 = aus. Läuft vor der Automatik.</summary>
        public readonly NoiseFilter Denoise;
        /// <summary>Gäste-Leitung (Wiedergabe mitschneiden, z. B. Discord) – nur für Hinweise.</summary>
        public bool IsLoopback;
        /// <summary>Wie lange der Kanal schon an ist, während Musik läuft (Sekunden, vom Engine-Takt gesetzt).</summary>
        public volatile int OpenWithMusicSeconds;
        /// <summary>Mitschnitt des bearbeiteten Mikrofons (vor Fader/An-Schalter) – für Voicetracks im Studio.</summary>
        public volatile IAudioTap RecordTap;

        readonly int _rate;
        readonly FloatRing _ring;
        StreamConverter _conv;
        bool _primed;

        public InputChannel(int number, int engineRate)
        {
            Number = number; _rate = engineRate;
            Name = number <= 4 ? global::Radiofrog.Core.L.T("Mikro ") + number : "Aux";
            Denoise = new NoiseFilter(engineRate);
            Agc = new Agc(engineRate) { TargetLufs = -18, MaxGainDb = 20, MinGainDb = -10, GateLufs = -50, UpDbPerSec = 3, DownDbPerSec = 8 };
            _ring = new FloatRing(engineRate * 2); // max. 1 s
        }

        /// <summary>Latenzziel (Sekunden): so viel bleibt mindestens im Puffer, damit nichts abreißt.</summary>
        public double TargetLatency = 0.03;

        public void Attach(int inRate, int inChannels)
        {
            _conv = new StreamConverter(inRate, inChannels, _rate);
            _ring.Clear(); _primed = false;
            Connected = true; Status = "verbunden";
        }

        public void Detach(string status = "getrennt")
        {
            Connected = false; Status = status; _conv = null; _ring.Clear();
        }

        /// <summary>Gerätethread: neue Frames (interleaved, Gerätekanäle).</summary>
        public void Feed(float[] samples, int frames)
        {
            var c = _conv;
            if (c == null) return;
            var outBuf = c.Convert(samples, frames, out int n);
            _ring.Write(outBuf, 0, n);
            int max = (int)(_rate * (TargetLatency * 4 + 0.05)) * 2;
            if (_ring.Count > max) _ring.Trim((int)(_rate * TargetLatency) * 2);
        }

        /// <summary>Audio-Thread: liefert count Werte; fehlt etwas, wird mit Stille aufgefüllt.</summary>
        public int Read(float[] buf, int count)
        {
            if (!Connected) { Samples.Zero(buf, 0, count); return 0; }
            if (!_primed)
            {
                if (_ring.Count < (int)(_rate * TargetLatency) * 2) { Samples.Zero(buf, 0, count); return 0; }
                _primed = true;
            }
            int got = _ring.Read(buf, 0, count);
            if (got < count) { Samples.Zero(buf, got, count - got); _primed = false; }
            return count;
        }
    }

    /// <summary>Empfänger des Sendesignals (Stream, Aufnahme, Vorhör-/Abhörausgang). Muss sofort zurückkehren.</summary>
    public interface IAudioTap
    {
        void Write(float[] buf, int count);
    }

    /// <summary>Abgriff, der zu einem Sender gehört (Soundpaket: bekommt zeitweise sein eigenes Signal).</summary>
    public interface ISenderTap : IAudioTap
    {
        string SenderId { get; }
    }

    /// <summary>
    /// Das Software-Mischpult: Player A/B, Cartwall, bis zu 4 Mikrofone + Aux, Talkover, Summen-Limiter.
    /// Der Sendeausgang (bzw. ein Taktgeber ohne Gerät) ruft <see cref="Read"/> auf.
    /// </summary>
    public sealed class Mixer : ISampleProvider
    {
        public WaveFormat WaveFormat { get; }
        public readonly int Rate;
        public readonly PlayerList Players;
        public Player EditorPreview;
        public bool HasCueOutput => _cueTap != null;
        public readonly Cartwall Carts;
        public readonly List<InputChannel> Inputs;

        public double Master = 1;
        /// <summary>Optional Windows effect rack, isolated from the core and the PFL bus.</summary>
        public Action<float[], int, int> ProgramEffects;
        public bool LimiterOn = true;
        public bool ManualTalkover;
        public bool AutoTalkover = true;
        public double TalkoverDb = -12;
        public double TalkoverAttack = 0.15, TalkoverRelease = 0.6;
        public double PflLevel = 0.9;
        /// <summary>Vorhören auch im Sendeausgang hörbar machen, wenn kein eigenes Vorhörgerät da ist.</summary>
        public readonly Meter MasterMeter = new Meter();
        public readonly Meter PflMeter = new Meter();
        public readonly Limiter Limiter = new Limiter();
        /// <summary>Summen-Automatik: ganze Sendung auf Ziel-Lautheit (Stream, Aufnahme, Abhören).</summary>
        public Agc Agc;
        public float DuckLevel { get; private set; } = 1f;
        /// <summary>
        /// Eigene Mikrofone auch im Sendeausgang (Kopfhörer) hören? Aus = verzögerungsfrei über das Interface
        /// (Direct Monitor) hören, sonst kommt die eigene Stimme ~0,1 s zu spät noch einmal (Echo).
        /// </summary>
        public bool MonitorMics;
        /// <summary>Mithören aus: Sendeausgang (Lautsprecher/Kopfhörer) stumm – Stream, Aufnahme, Abhörausgang und Pegel laufen weiter.</summary>
        public bool MonitorMute;
        /// <summary>Optional: Player und Carts nur im Sendeausgang (Kopfhörer/Lautsprecher) leiser, damit man den Screenreader besser hört. Stream, Aufnahme und zweiter Abhörausgang bleiben unberührt; Mikrofone und Gäste-Leitung auch.</summary>
        public bool MonitorMusicDuck;
        public double MonitorMusicDb = -12;
        /// <summary>
        /// Zweiter Abhörausgang als Gast-Feed (z. B. virtuelles Audiokabel → Discord): nur die eigenen Mikrofone (Nr. 1–4, ohne die Gäste-Leitung
        /// Aux, damit der Gast sich nicht selbst hört) und die Musik/Carts NUR, solange <see cref="GuestMusic"/> an ist (Befehl GUESTMUSIC).
        /// Aus = der zweite Ausgang bekommt wie bisher das ganze Programm.
        /// </summary>
        public bool GuestFeedByKey;
        public bool GuestMusic;
        IAudioTap _guestTap;
        public void SetGuestTap(IAudioTap t) => _guestTap = t;
        Ramp _gRamp = new Ramp { Current = 0 };
        float[] _gMusic = new float[0], _gMics = new float[0], _gOut = new float[0];
        readonly Limiter _gLimiter = new Limiter();
        Ramp _monMute = new Ramp { Current = 1 };
        float[] _mon = new float[0];
        readonly Limiter _monLimiter = new Limiter();
        public long FramesRendered { get; private set; }
        /// <summary>Schwelle (linear) und letzter Zeitpunkt (in Frames) mit hörbarem Ton auf Sendung – für den Stille-Alarm.</summary>
        public float SilenceThreshold = Gain.FromDb(-50);
        public long LastSoundFrame { get; private set; }

        volatile IAudioTap[] _taps = new IAudioTap[0];
        volatile IAudioTap _cueTap;
        float[] _tmp = new float[0], _cue = new float[0];
        Ramp _master = new Ramp { Current = 1 };
        // Soundpaket: je Sender der Unterschied zwischen seiner Datei und der Hauptdatei (vor Master/Automatik)
        readonly Dictionary<string, float[]> _delta = new Dictionary<string, float[]>();
        readonly Dictionary<string, Limiter> _deltaLim = new Dictionary<string, Limiter>();
        readonly HashSet<string> _deltaUsed = new HashSet<string>();
        float[] _sendBuf = new float[0], _dlyBuf = new float[0];
        // Soundpaket mit unterschiedlich langen Dateien: Zeitversatz je Sender
        readonly Dictionary<string, SenderDelay> _delays = new Dictionary<string, SenderDelay>();
        readonly Dictionary<string, Limiter> _dlyLim = new Dictionary<string, Limiter>();
        readonly Dictionary<string, float[]> _dlyOut = new Dictionary<string, float[]>();
        readonly HashSet<string> _dlyDone = new HashSet<string>();
        readonly HashSet<string> _dropIds = new HashSet<string>();
        readonly object _delayLock = new object();
        public Dictionary<string, double> DelaySeconds()
        {
            lock (_delayLock) { var r = new Dictionary<string, double>(); foreach (var kv in _delays) r[kv.Key] = kv.Value.DelaySeconds; return r; }
        }
        /// <summary>Alle Sender springen zurück zum laufenden Programm (Puffer verwerfen).</summary>
        public void CatchUpSenders() { lock (_delayLock) foreach (var d in _delays.Values) d.CatchUp(); }
        public void DisposeDelays() { lock (_delayLock) { foreach (var d in _delays.Values) d.Dispose(); _delays.Clear(); } }
        readonly object _tapLock = new object();

        public Mixer(int rate, PlayerList players, Cartwall carts, List<InputChannel> inputs)
        {
            Rate = rate;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
            Agc = new Agc(rate);
            Players = players; Carts = carts; Inputs = inputs;
        }

        public void AddTap(IAudioTap t) { lock (_tapLock) { var l = new List<IAudioTap>(_taps) { t }; _taps = l.ToArray(); } }
        public void RemoveTap(IAudioTap t) { lock (_tapLock) { var l = new List<IAudioTap>(_taps); l.Remove(t); _taps = l.ToArray(); } }
        /// <summary>Ziel für den Vorhör-Bus (PFL). null = kein Vorhörgerät.</summary>
        public void SetCueTap(IAudioTap t) => _cueTap = t;

        /// <summary>Wer gerade die Musik absenkt: Kanalname, „Talkover-Taste“ oder leer.</summary>
        public string DuckBy
        {
            get
            {
                if (ManualTalkover) return global::Radiofrog.Core.L.T("Talkover-Taste");
                if (AutoTalkover) foreach (var i in Inputs) if (i.On && i.Ducks) return i.Name;
                return "";
            }
        }

        public bool AnyMicOn
        {
            get { foreach (var i in Inputs) if (i.On && i.Ducks) return true; return false; }
        }

        [ThreadStatic] static bool _prioritySet;

        public int Read(float[] buffer, int offset, int count)
        {
            // Ausgabe-Thread (WASAPI/Taktgeber) bevorzugen – sonst können UI und GC kurz Aussetzer verursachen
            if (!_prioritySet) { _prioritySet = true; try { System.Threading.Thread.CurrentThread.Priority = System.Threading.ThreadPriority.Highest; } catch { } }
            try { Render(buffer, offset, count); }
            catch { Samples.Zero(buffer, offset, count); } // nie den Ausgabethread abstürzen lassen
            return count;
        }

        void Render(float[] buffer, int offset, int count)
        {
            if (_tmp.Length < count) { _tmp = new float[count]; _cue = new float[count]; }
            Samples.Zero(buffer, offset, count);
            Samples.Zero(_cue, 0, count);
            bool cueUsed = false;

            // Talkover: Musik weich absenken, solange ein Mikro offen ist
            float duckTarget = (ManualTalkover || (AutoTalkover && AnyMicOn)) ? Gain.FromDb(TalkoverDb) : 1f;
            int frames = count / 2;
            float duckStart = DuckLevel;
            float duckStep = (float)(1.0 / (Rate * (duckTarget < DuckLevel ? TalkoverAttack : TalkoverRelease)));
            float duckEnd = duckTarget < duckStart ? Math.Max(duckTarget, duckStart - duckStep * frames) : Math.Min(duckTarget, duckStart + duckStep * frames);

            _deltaUsed.Clear(); _dropIds.Clear(); _dlyDone.Clear();
            // Player
            foreach (var p in Players)
            {
                int n = p.Read(_tmp, count, out bool onAir, out bool onCue);
                if (n == 0) { p.FaderRamp.Current = Gain.Fader(p.Fader); p.Meter.Feed(_tmp, 0, 0); continue; }
                if (onCue) { Add(_cue, 0, _tmp, count, 1f); cueUsed = true; }
                if (!onAir) continue;
                if (p.InsertIds.Count > 0)
                {
                    var ins = p.TakeInserts();
                    if (ins != null)
                        lock (_delayLock)
                            foreach (var kv in ins)
                            {
                                if (!_delays.TryGetValue(kv.Key, out var dl)) _delays[kv.Key] = dl = new SenderDelay(Rate);
                                dl.Insert(kv.Value);
                            }
                    foreach (var id in p.InsertIds) _dropIds.Add(id);
                }
                foreach (var kv in p.AltBuffers)
                {
                    if (!_delta.TryGetValue(kv.Key, out var d) || d.Length < count) { _delta[kv.Key] = d = new float[count]; _deltaLim[kv.Key] = new Limiter(); }
                    if (_deltaUsed.Add(kv.Key)) Samples.Zero(d, 0, count);
                    var alt = kv.Value; float fg = Gain.Fader(p.Fader);
                    for (int i = 0; i < count; i++) alt[i] = (alt[i] - _tmp[i]) * fg;
                    AddDucked(d, 0, alt, count, duckStart, duckEnd);
                }
                p.FaderRamp.Apply(_tmp, 0, count, Gain.Fader(p.Fader), Rate);
                p.Meter.Feed(_tmp, 0, count);
                AddDucked(buffer, offset, _tmp, count, duckStart, duckEnd);
            }

            // Der Cue-Editor hat ausschließlich Zugang zum Vorhörbus – nie zu Stream/Recorder.
            if (EditorPreview != null)
            {
                int n = EditorPreview.Read(_tmp, count, out _, out bool previewCue);
                if (n > 0 && previewCue) { Add(_cue, 0, _tmp, count, 1f); cueUsed = true; }
            }

            // Cartwall
            bool cartsActive = Carts.Read(_tmp, count) > 0;
            if (cartsActive && Carts.Pfl) { Add(_cue, 0, _tmp, count, 1f); cueUsed = true; }
            else if (cartsActive)
            {
                Carts.FaderRamp.Apply(_tmp, 0, count, Gain.Fader(Carts.Fader), Rate);
                Carts.Meter.Feed(_tmp, 0, count);
                AddDucked(buffer, offset, _tmp, count, duckStart, duckEnd);
            }
            DuckLevel = duckEnd;

            // Abhören ohne eigene Mikros: Musik/Carts vor dem Dazumischen der Mikrofone merken
            bool guest = GuestFeedByKey && _guestTap != null;
            if (guest)
            {
                if (_gMusic.Length < count) { _gMusic = new float[count]; _gMics = new float[count]; _gOut = new float[count]; }
                Samples.Copy(buffer, offset, _gMusic, 0, count); // Musik + Carts (nach Talkover-Absenkung)
                Samples.Zero(_gMics, 0, count);
            }
            float monMusic = MonitorMusicDuck ? Gain.FromDb(Math.Min(0, MonitorMusicDb)) : 1f;
            bool monitorWithoutMics = !MonitorMics;
            bool monitorSeparate = monitorWithoutMics || monMusic < 1f; // eigener Abhörmix: ohne eigene Mikros und/oder mit leiserer Musik
            if (monitorSeparate)
            {
                if (_mon.Length < count) _mon = new float[count];
                Samples.Copy(buffer, offset, _mon, 0, count);
                if (monMusic < 1f) for (int i = 0; i < count; i++) _mon[i] *= monMusic;
            }

            // Mikrofone / Aux (werden nie geduckt)
            foreach (var inp in Inputs)
            {
                if (inp.Read(_tmp, count) == 0) continue;
                if (inp.GainDb != 0) { var g = Gain.FromDb(inp.GainDb); for (int i = 0; i < count; i++) _tmp[i] *= g; }
                inp.Denoise.Process(_tmp, 0, count);
                inp.Agc.Process(_tmp, 0, count);
                inp.Meter.Feed(_tmp, 0, count); // Pegel auch bei „Aus“ sichtbar (Mikro-Check)
                inp.RecordTap?.Write(_tmp, count);
                inp.OnRamp.Apply(_tmp, 0, count, inp.On ? Gain.Fader(inp.Fader) : 0f, Rate, 0.03);
                Add(buffer, offset, _tmp, count, 1f);
                if (guest && inp.Number <= 4) Add(_gMics, 0, _tmp, count, 1f); // nur eigene Mikros, nie die Gäste-Leitung
                // Gäste-Leitung (Aux) bleibt im Kopfhörer hörbar – nur die eigenen Mikros fehlen dort
                if (monitorSeparate && (!monitorWithoutMics || inp.Number > 4)) Add(_mon, 0, _tmp, count, 1f);
            }

            _master.Apply(buffer, offset, count, Gain.Fader(Master), Rate);
            Agc.Process(buffer, offset, count);
            ProgramEffects?.Invoke(buffer, offset, count);
            if (LimiterOn) Limiter.Process(buffer, offset, count, Rate);
            MasterMeter.Feed(buffer, offset, count);
            for (int i = offset; i < offset + count; i++) if (buffer[i] > SilenceThreshold || buffer[i] < -SilenceThreshold) { LastSoundFrame = FramesRendered + frames; break; }
            FramesRendered += frames;

            var taps = _taps;
            if (taps.Length > 0)
            {
                // Abgriffe bekommen eine Kopie ab Index 0
                if (offset != 0) { Samples.Copy(buffer, offset, _tmp, 0, count); }
                var src = offset != 0 ? _tmp : buffer;
                float mgs = Gain.Fader(Master) * (Agc.On ? Gain.FromDb(Agc.GainDb) : 1f);
                foreach (var t in taps)
                {
                    if (guest && ReferenceEquals(t, _guestTap)) continue; // bekommt unten den eigenen Gast-Feed
                    float[] sig = src;
                    string id = (t as ISenderTap)?.SenderId;
                    if (id != null && _deltaUsed.Contains(id))
                    {
                        // Soundpaket: dieser Sender hört seine eigene Datei statt der Hauptdatei
                        if (_sendBuf.Length < count) _sendBuf = new float[count];
                        var d = _delta[id];
                        for (int i = 0; i < count; i++) _sendBuf[i] = src[i] + d[i] * mgs;
                        if (LimiterOn) _deltaLim[id].Process(_sendBuf, 0, count, Rate);
                        sig = _sendBuf;
                    }
                    SenderDelay dly = null;
                    if (id != null) lock (_delayLock) _delays.TryGetValue(id, out dly);
                    if (dly != null && (dly.Active || _dropIds.Contains(id)))
                    {
                        // Zeitversatz: erst die eigene längere Datei, das Programm wird gepuffert und danach gespielt
                        // je Sender nur einmal pro Takt rechnen (auch wenn mehrere Abgriffe dieselbe Kennung haben)
                        if (!_dlyOut.TryGetValue(id, out var ob) || ob.Length < count) _dlyOut[id] = ob = new float[count];
                        if (_dlyDone.Add(id))
                        {
                            dly.Process(_dropIds.Contains(id) ? null : sig, count, ob, mgs);
                            if (LimiterOn) { if (!_dlyLim.TryGetValue(id, out var lim)) _dlyLim[id] = lim = new Limiter(); lim.Process(ob, 0, count, Rate); }
                        }
                        t.Write(ob, count);
                    }
                    else t.Write(sig, count);
                }
            }
            if (guest)
            {
                float gg = Gain.Fader(Master) * (Agc.On ? Gain.FromDb(Agc.GainDb) : 1f);
                _gRamp.Apply(_gMusic, 0, count, GuestMusic ? 1f : 0f, Rate, 0.15);   // Musik weich ein-/ausblenden
                for (int i = 0; i < count; i++) _gOut[i] = (_gMics[i] + _gMusic[i]) * gg;
                if (LimiterOn) _gLimiter.Process(_gOut, 0, count, Rate);
                _guestTap.Write(_gOut, count);
            }
            // Sendeausgang (Kopfhörer/Lautsprecher) ohne die eigenen Mikrofone: gleiche Summen-Verstärkung, eigener Limiter.
            // Stream, Aufnahme und zweiter Abhörausgang (Taps oben) bekommen weiterhin alles.
            if (monitorSeparate)
            {
                float mg = Gain.Fader(Master) * (Agc.On ? Gain.FromDb(Agc.GainDb) : 1f);
                for (int i = 0; i < count; i++) _mon[i] *= mg;
                if (LimiterOn) _monLimiter.Process(_mon, 0, count, Rate);
                Samples.Copy(_mon, 0, buffer, offset, count);
            }
            _monMute.Apply(buffer, offset, count, MonitorMute ? 0f : 1f, Rate, 0.05);

            var cueTap = _cueTap;
            if (cueTap != null)
            {
                if (cueUsed)
                {
                    float g = Gain.Fader(PflLevel);
                    for (int i = 0; i < count; i++) _cue[i] *= g;
                    PflMeter.Feed(_cue, 0, count);
                }
                cueTap.Write(_cue, count);
            }
        }

        static void Add(float[] dst, int offset, float[] src, int count, float g)
        {
            for (int i = 0; i < count; i++) dst[offset + i] += src[i] * g;
        }

        static void AddDucked(float[] dst, int offset, float[] src, int count, float from, float to)
        {
            if (from == to) { Add(dst, offset, src, count, from); return; }
            float step = (to - from) / Math.Max(1, count / 2);
            float g = from;
            for (int i = 0; i + 1 < count; i += 2) { g += step; dst[offset + i] += src[i] * g; dst[offset + i + 1] += src[i + 1] * g; }
        }
    }

    /// <summary>Puffer zwischen Mischpult-Takt und einem zweiten Ausgabegerät (Vorhören, zweiter Kopfhörer).</summary>
    public sealed class RingTap : IAudioTap, ISampleProvider
    {
        readonly FloatRing _ring;
        readonly int _keep;
        bool _primed;
        public RingTap(int rate, double latency = 0.06)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
            _ring = new FloatRing(rate * 2);
            _keep = (int)(rate * latency) * 2;
        }
        public WaveFormat WaveFormat { get; }
        public void Write(float[] buf, int count)
        {
            _ring.Write(buf, 0, count);
            if (_ring.Count > _keep * 4) _ring.Trim(_keep);
        }
        public int Read(float[] buffer, int offset, int count)
        {
            if (!_primed) { if (_ring.Count < _keep) { Samples.Zero(buffer, offset, count); return count; } _primed = true; }
            int got = _ring.Read(buffer, offset, count);
            if (got < count) { Samples.Zero(buffer, offset + got, count - got); _primed = false; }
            return count;
        }
    }

    /// <summary>Taktgeber ohne Soundkarte (z. B. nur Stream): ruft das Mischpult in Echtzeit ab.</summary>
    public sealed class TimerClock : IDisposable
    {
        readonly ISampleProvider _src;
        readonly System.Threading.Thread _t;
        volatile bool _run = true;
        public TimerClock(ISampleProvider src)
        {
            _src = src;
            _t = new System.Threading.Thread(Loop) { IsBackground = true, Name = "Radiofrog-Takt", Priority = System.Threading.ThreadPriority.AboveNormal };
            _t.Start();
        }
        void Loop()
        {
            int rate = _src.WaveFormat.SampleRate;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long done = 0;
            var buf = new float[rate / 5 * 2];
            while (_run)
            {
                long due = (long)(sw.Elapsed.TotalSeconds * rate) - done;
                if (due > rate) { done += due - rate / 10; due = rate / 10; } // nach Hängern nicht aufholen
                while (due >= 256)
                {
                    int f = (int)Math.Min(due, buf.Length / 2);
                    _src.Read(buf, 0, f * 2);
                    done += f; due -= f;
                }
                System.Threading.Thread.Sleep(5);
            }
        }
        public void Dispose() { _run = false; }
    }
}
