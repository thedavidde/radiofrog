using System;
using System.Collections.Generic;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Radiofrog.Core
{
    /// <summary>Öffnet Audiodateien – unter Windows Media Foundation, in Tests WAV.</summary>
    public interface IDecoderFactory
    {
        WaveStream Open(string path);
    }

    /// <summary>Wandelt eine Datei in Stereo-Float bei Engine-Rate.</summary>
    public sealed class Source : IDisposable
    {
        public readonly WaveStream Stream;
        public readonly ISampleProvider Samples;
        public readonly double Duration;

        public Source(WaveStream ws, int engineRate)
        {
            Stream = ws;
            Duration = ws.TotalTime.TotalSeconds;
            ISampleProvider sp = ws.ToSampleProvider();
            if (sp.WaveFormat.Channels == 1) sp = new MonoToStereoSampleProvider(sp);
            else if (sp.WaveFormat.Channels > 2) sp = new DownmixToStereo(sp);
            if (sp.WaveFormat.SampleRate != engineRate) sp = new WdlResamplingSampleProvider(sp, engineRate);
            Samples = sp;
        }

        public void Seek(double seconds)
        {
            var wf = Stream.WaveFormat;
            long pos = (long)(Math.Max(0, seconds) * wf.AverageBytesPerSecond);
            pos -= pos % Math.Max(1, wf.BlockAlign);
            Stream.Position = Math.Min(pos, Math.Max(0, Stream.Length - wf.BlockAlign));
        }

        public void Dispose() { try { Stream.Dispose(); } catch { } }

        sealed class DownmixToStereo : ISampleProvider
        {
            readonly ISampleProvider _src; readonly int _ch; float[] _buf = new float[0];
            public DownmixToStereo(ISampleProvider src) { _src = src; _ch = src.WaveFormat.Channels; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 2); }
            public WaveFormat WaveFormat { get; }
            public int Read(float[] buffer, int offset, int count)
            {
                int frames = count / 2;
                if (_buf.Length < frames * _ch) _buf = new float[frames * _ch];
                int got = _src.Read(_buf, 0, frames * _ch) / _ch;
                for (int f = 0; f < got; f++)
                {
                    // L, R + Center/2 (5.1-Reihenfolge L R C LFE Ls Rs)
                    float c = _ch > 2 ? _buf[f * _ch + 2] * 0.707f : 0;
                    float l = _buf[f * _ch] + c, r = _buf[f * _ch + 1] + c;
                    if (_ch > 5) { l += _buf[f * _ch + 4] * 0.5f; r += _buf[f * _ch + 5] * 0.5f; }
                    buffer[offset + f * 2] = l; buffer[offset + f * 2 + 1] = r;
                }
                return got * 2;
            }
        }
    }

    public enum PlayerState { Empty, Loaded, Playing, Paused, Stopping, Ended, Error }

    /// <summary>
    /// Ein Player der Playlist (A/B). Der Audio-Thread liest über <see cref="Read"/>, die Steuerung ruft die übrigen
    /// Methoden auf – beides unter <c>_lock</c>, das nur sehr kurz gehalten wird.
    /// </summary>
    public sealed class Player
    {
        public readonly string Name;
        readonly int _rate;
        readonly object _lock = new object();
        Source _src;
        /// <summary>Soundpaket: Quellen je Sender, laufen im Gleichschritt mit <see cref="_src"/>.</summary>
        Dictionary<string, Source> _alts = new Dictionary<string, Source>();
        readonly Dictionary<string, float[]> _altBuf = new Dictionary<string, float[]>();
        public IReadOnlyDictionary<string, float[]> AltBuffers => _altBuf;
        /// <summary>Soundpaket mit abweichender Länge: Quellen, die der Mischer beim Start übernimmt (eigener Zeitversatz je Sender).</summary>
        Dictionary<string, Source> _inserts;
        public IReadOnlyCollection<string> InsertIds { get; private set; } = new string[0];
        public Dictionary<string, Source> TakeInserts()
        {
            lock (_lock) { var r = _inserts; _inserts = null; return r; }
        }
        long _frames;            // seit Start/Seek ausgegebene Frames
        double _base;            // Dateiposition beim letzten Start/Seek
        float _fade = 1f, _fadeTarget = 1f, _fadeStep;
        bool _stopWhenSilent;
        bool _pfl;
        bool _previewPaused;

        public PlayerState State { get; private set; } = PlayerState.Empty;
        public TrackInfo Track { get; private set; }
        public PlaylistItem Item { get; private set; }
        /// <summary>Titelmarken aus einer Cue-Datei neben der Aufnahme (vorproduzierte Sendung) und die zuletzt gemeldete Marke.</summary>
        public List<CueMark> CueMarks; public int CueIndex = -1;
        public string Error { get; private set; }
        public double Fader = 1;
        /// <summary>Lautheitsausgleich (gemeinsam für beide Player, von der Engine gesetzt).</summary>
        public Loudness Loudness = new Loudness { On = false };
        public readonly Meter Meter = new Meter();
        public Ramp FaderRamp = new Ramp { Current = 1 };

        // Ereignisse aus dem Audio-Thread, von der Steuerung abgeholt
        volatile bool _startNextHit, _endHit;
        public DateTime? StartedAt { get; private set; }

        public Player(string name, int engineRate) { Name = name; _rate = engineRate; }

        public double Position { get { lock (_lock) return _base + _frames / (double)_rate; } }
        public bool Pfl { get { lock (_lock) return _pfl; } }
        public bool IsOnAir => State == PlayerState.Playing || State == PlayerState.Stopping;

        public bool TakeStartNext() { if (!_startNextHit) return false; _startNextHit = false; return true; }
        public bool TakeEnded() { if (!_endHit) return false; _endHit = false; return true; }

        /// <summary>Lädt eine bereits geöffnete Quelle (Öffnen passiert außerhalb des Locks).</summary>
        public Source Load(PlaylistItem item, Source src, Dictionary<string, Source> alts = null, Dictionary<string, Source> inserts = null)
        {
            lock (_lock)
            {
                var old = _src;
                foreach (var a in _alts.Values) a.Dispose();
                _alts = alts ?? new Dictionary<string, Source>(); _altBuf.Clear();
                if (_inserts != null) foreach (var a in _inserts.Values) a.Dispose();
                _inserts = inserts; InsertIds = inserts != null ? new List<string>(inserts.Keys) : new List<string>() as IReadOnlyCollection<string>;
                _src = src;
                Item = item;
                Track = item?.Track;
                Error = null;
                _pfl = false; _previewPaused=false;
                _startNextHit = _endHit = false;
                StartedAt = null;
                _fade = _fadeTarget = 1f; _stopWhenSilent = false;
                if (src != null && Track != null)
                {
                    if (Track.Duration <= 0) Track.Duration = src.Duration;
                    SeekLocked(Track.CueIn);
                    State = PlayerState.Loaded;
                }
                else State = PlayerState.Empty;
                return old;
            }
        }

        public void SetError(PlaylistItem item, string message)
        {
            lock (_lock) { Item = item; Track = item?.Track; Error = message; State = PlayerState.Error; }
        }

        public Source Unload() => Load(null, null);

        public void Play()
        {
            lock (_lock)
            {
                if (_src == null) return;
                if (State == PlayerState.Ended) SeekLocked(Track.CueIn);
                if (_pfl && State != PlayerState.Paused) { _pfl = false; SeekLocked(Track.CueIn); }
                _pfl = false;
                _fade = 0f; _fadeTarget = 1f; _fadeStep = 1f / (_rate * 0.005f); // 5 ms gegen Knackser
                _stopWhenSilent = false;
                if (State != PlayerState.Paused) StartedAt = DateTime.Now;
                State = PlayerState.Playing;
            }
        }

        public void Pause()
        {
            lock (_lock) if (State == PlayerState.Playing) State = PlayerState.Paused;
        }

        /// <summary>Stoppt (optional mit Ausblenden). Danach meldet der Player „Ende“.</summary>
        public void Stop(double fadeSeconds = 0)
        {
            lock (_lock)
            {
                if (State == PlayerState.Playing && fadeSeconds > 0)
                {
                    _fadeTarget = 0f; _fadeStep = (float)(1.0 / (_rate * fadeSeconds)); _stopWhenSilent = true;
                    State = PlayerState.Stopping;
                }
                else if (State == PlayerState.Playing || State == PlayerState.Paused || State == PlayerState.Stopping)
                {
                    State = PlayerState.Ended; _endHit = true;
                }
                _pfl = false;
            }
        }

        public void Seek(double seconds)
        {
            lock (_lock) if (_src != null) SeekLocked(Math.Max(0, Math.Min(seconds, Track.EffectiveCueOut - 0.05)));
        }

        public void SetPfl(bool on)
        {
            lock (_lock)
            {
                if (_src == null || on == _pfl) return;
                _pfl = on;
                // Vorhören eines nicht laufenden Players beginnt am Cue-In; beim Abschalten zurück
                if (State == PlayerState.Loaded || State == PlayerState.Ended)
                {
                    SeekLocked(Track.CueIn);
                    if (State == PlayerState.Ended) State = PlayerState.Loaded;
                }
            }
        }

        public void SetPreviewPaused(bool paused) { lock(_lock) _previewPaused=paused; }
        public bool PreviewPaused { get { lock(_lock) return _previewPaused; } }

        void SeekLocked(double seconds)
        {
            try { _src.Seek(seconds); } catch { }
            foreach (var a in _alts.Values) try { a.Seek(seconds); } catch { }
            _base = seconds; _frames = 0;
            _startNextHit = false;
        }

        /// <summary>Audio-Thread: füllt <paramref name="buf"/> (count Float-Werte, Stereo). onAir/onCue sagen, wohin es gehört.</summary>
        public int Read(float[] buf, int count, out bool onAir, out bool onCue)
        {
            onAir = onCue = false;
            lock (_lock)
            {
                bool playing = State == PlayerState.Playing || State == PlayerState.Stopping;
                bool cueOnly = !playing && _pfl && (State == PlayerState.Loaded || State == PlayerState.Paused);
                if (_src == null || (!playing && !cueOnly) || (cueOnly&&_previewPaused)) return 0;
                onAir = playing; onCue = _pfl || cueOnly;

                double pos = _base + _frames / (double)_rate;
                double end = Track.EffectiveCueOut;
                int maxFrames = (int)Math.Max(0, Math.Min(count / 2, Math.Ceiling((end - pos) * _rate)));
                int got = 0;
                try
                {
                    // Resampler/Decoder dürfen weniger liefern als verlangt – erst ein Lesen mit 0 heißt „Dateiende“
                    while (got < maxFrames * 2)
                    {
                        int n = _src.Samples.Read(buf, got, maxFrames * 2 - got);
                        if (n <= 0) break;
                        got += n;
                    }
                }
                catch (Exception ex) { Error = ex.Message; }
                if (got < count) Samples.Zero(buf, got, count - got);
                int frames = got / 2;
                foreach (var kv in _alts)
                {
                    if (!_altBuf.TryGetValue(kv.Key, out var ab) || ab.Length < count) _altBuf[kv.Key] = ab = new float[count];
                    int ag = 0;
                    try { while (ag < frames * 2) { int n = kv.Value.Samples.Read(ab, ag, frames * 2 - ag); if (n <= 0) break; ag += n; } } catch { }
                    if (ag < count) Samples.Zero(ab, ag, count - ag);
                }

                if (playing)
                {
                    // Fade-Out-Marker: von FadeOut bis CueOut auf 0 ausblenden
                    if (Track.FadeOut > 0 && Track.FadeOut < end && pos + frames / (double)_rate > Track.FadeOut && !_stopWhenSilent)
                    {
                        double len = end - Track.FadeOut;
                        for (int f = 0; f < frames; f++)
                        {
                            double t = pos + f / (double)_rate;
                            if (t > Track.FadeOut) { float g = (float)Math.Max(0, 1 - (t - Track.FadeOut) / len); buf[f * 2] *= g; buf[f * 2 + 1] *= g; foreach (var ab in _altBuf.Values) { ab[f * 2] *= g; ab[f * 2 + 1] *= g; } }
                        }
                    }
                    if (_fade != _fadeTarget || _fade != 1f)
                    {
                        for (int f = 0; f < frames; f++)
                        {
                            if (_fade < _fadeTarget) _fade = Math.Min(_fadeTarget, _fade + _fadeStep);
                            else if (_fade > _fadeTarget) _fade = Math.Max(_fadeTarget, _fade - _fadeStep);
                            buf[f * 2] *= _fade; buf[f * 2 + 1] *= _fade;
                            foreach (var ab in _altBuf.Values) { ab[f * 2] *= _fade; ab[f * 2 + 1] *= _fade; }
                        }
                    }
                    double db = Track.GainDb + Loudness.CorrectionDb(Track.Lufs);
                    if (db != 0) { var g = Gain.FromDb(db); for (int i = 0; i < got; i++) buf[i] *= g; foreach (var ab in _altBuf.Values) for (int i = 0; i < got; i++) ab[i] *= g; }
                }
                _frames += frames;
                double now = pos + frames / (double)_rate;

                if (playing)
                {
                    if (!_startNextHit && now >= Track.EffectiveStartNext - 0.0005) _startNextHit = true;
                    if (frames < count / 2 || now >= end - 0.0005 || (_stopWhenSilent && _fade <= 0f))
                    {
                        State = PlayerState.Ended; _endHit = true; _startNextHit = true;
                        _stopWhenSilent = false;
                    }
                }
                else if (cueOnly && (frames < count / 2 || now >= end - 0.0005))
                {
                    _pfl = false; SeekLocked(Track.CueIn);
                }
                return got;
            }
        }
    }
}
