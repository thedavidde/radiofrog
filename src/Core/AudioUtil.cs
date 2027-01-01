using System;
using System.Threading;
using NAudio.Dsp;
using NAudio.Wave;

namespace Radiofrog.Core
{
    /// <summary>Hilfsfunktionen für Pegel und Fader.</summary>
    public static class Gain
    {
        /// <summary>Fader-Stellung 0…1 → linearer Faktor (Audio-Kurve: 1 = 0 dB, 0,5 ≈ −21 dB, 0 = stumm).</summary>
        public static float Fader(double pos)
        {
            if (pos <= 0.005) return 0f;
            if (pos >= 1) return 1f;
            return (float)Math.Pow(10, -60 * Math.Pow(1 - pos, 1.5) / 20);
        }

        public static float FromDb(double db) => (float)Math.Pow(10, db / 20);

        public static double ToDb(double lin) => lin <= 1e-6 ? -120 : 20 * Math.Log10(lin);
    }

    /// <summary>
    /// Lautheitsausgleich: bringt jeden Titel auf denselben Zielwert (LUFS). Laute Masters werden leiser,
    /// leise höchstens um MaxBoost lauter (der Limiter fängt Spitzen ab).
    /// </summary>
    public sealed class Loudness
    {
        public bool On = true;
        public double TargetLufs = -18;
        public double MaxBoost = 6;
        /// <summary>Korrektur in dB für einen gemessenen Titel (0, wenn aus oder noch nicht gemessen).</summary>
        public double CorrectionDb(double? lufs)
        {
            if (!On || !lufs.HasValue || lufs.Value <= -69) return 0;
            return Math.Max(-30, Math.Min(MaxBoost, TargetLufs - lufs.Value));
        }
    }

    /// <summary>
    /// Puffer-Hilfen, die auch mit NAudios „getarnten“ Puffern funktionieren: SampleToWaveProvider reicht einen byte[]
    /// als float[] weiter (WaveBuffer). Array.Clear/Array.Copy rechnen dort in BYTES und löschen nur ein Viertel –
    /// alte Samples blieben stehen und wurden weiter aufaddiert (Radiofrog 1.0.0–1.0.2: stark verzerrter Klang).
    /// Deshalb Ausgabepuffer nur elementweise anfassen.
    /// </summary>
    public static class Samples
    {
        public static void Zero(float[] buf, int offset, int count)
        {
            for (int i = offset, end = offset + count; i < end; i++) buf[i] = 0f;
        }

        public static void Copy(float[] src, int srcOffset, float[] dst, int dstOffset, int count)
        {
            for (int i = 0; i < count; i++) dst[dstOffset + i] = src[srcOffset + i];
        }
    }

    /// <summary>Spitzenpegel eines Kanals (vom Audio-Thread geschrieben, vom Oberflächen-Takt abgeholt).</summary>
    public sealed class Meter
    {
        float _l, _r;
        public void Feed(float[] buf, int offset, int count)
        {
            float l = _l, r = _r;
            for (int i = offset; i + 1 < offset + count; i += 2)
            {
                var a = Math.Abs(buf[i]); if (a > l) l = a;
                var b = Math.Abs(buf[i + 1]); if (b > r) r = b;
            }
            _l = l; _r = r;
        }
        /// <summary>Spitze seit dem letzten Abholen (linear), danach zurückgesetzt.</summary>
        public (float L, float R) Take() { var v = (_l, _r); _l = 0; _r = 0; return v; }
    }

    /// <summary>Gleichmäßige Lautstärkerampe pro Sample (gegen Knackser bei Fader-/Mute-Wechseln).</summary>
    public struct Ramp
    {
        public float Current;
        public void Apply(float[] buf, int offset, int count, float target, int sampleRate, double seconds = 0.02)
        {
            if (Current == target)
            {
                if (target == 1f) return;
                for (int i = offset; i < offset + count; i++) buf[i] *= target;
                return;
            }
            float step = (float)(1.0 / Math.Max(1, sampleRate * seconds));
            for (int i = offset; i + 1 < offset + count; i += 2)
            {
                if (Current < target) Current = Math.Min(target, Current + step);
                else if (Current > target) Current = Math.Max(target, Current - step);
                buf[i] *= Current; buf[i + 1] *= Current;
            }
        }
    }

    /// <summary>
    /// Ringpuffer für Stereo-Float (ein Schreiber, ein Leser). Läuft er über, werden die ältesten Daten verworfen –
    /// so kann ein hängender Encoder nie den Sendeausgang bremsen.
    /// </summary>
    public sealed class FloatRing
    {
        readonly float[] _buf;
        long _write, _read;
        readonly object _lock = new object();
        public FloatRing(int capacity) { _buf = new float[capacity]; }
        public int Capacity => _buf.Length;
        public int Count { get { lock (_lock) return (int)(_write - _read); } }
        public long Dropped { get; private set; }

        public void Write(float[] src, int offset, int count)
        {
            lock (_lock)
            {
                if (count > _buf.Length) { offset += count - _buf.Length; count = _buf.Length; }
                for (int i = 0; i < count; i++) _buf[(_write + i) % _buf.Length] = src[offset + i];
                _write += count;
                if (_write - _read > _buf.Length) { Dropped += _write - _read - _buf.Length; _read = _write - _buf.Length; }
                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>Liest bis zu <paramref name="count"/> Werte; wartet höchstens <paramref name="timeoutMs"/>, bis mindestens <paramref name="min"/> da sind.</summary>
        public int Read(float[] dst, int offset, int count, int min = 1, int timeoutMs = 0)
        {
            lock (_lock)
            {
                if (timeoutMs > 0)
                {
                    var until = Environment.TickCount + timeoutMs;
                    while (_write - _read < min)
                    {
                        var left = until - Environment.TickCount;
                        if (left <= 0 || !Monitor.Wait(_lock, left)) break;
                    }
                }
                int n = (int)Math.Min(count, _write - _read);
                for (int i = 0; i < n; i++) dst[offset + i] = _buf[(_read + i) % _buf.Length];
                _read += n;
                return n;
            }
        }

        /// <summary>Verwirft alles bis auf die jüngsten <paramref name="keep"/> Werte (Latenz begrenzen).</summary>
        public void Trim(int keep)
        {
            lock (_lock) if (_write - _read > keep) { Dropped += _write - _read - keep; _read = _write - keep; }
        }

        public void Clear() { lock (_lock) _read = _write; }
    }

    /// <summary>
    /// Wandelt einen fortlaufenden Eingangsstrom (beliebige Rate, Mono/Stereo/Mehrkanal) in Stereo bei Engine-Rate.
    /// Für Mikrofone/Line-Eingänge, deren Takt nicht der Sendeausgang ist.
    /// </summary>
    public sealed class StreamConverter
    {
        readonly int _inRate, _inChannels, _outRate;
        readonly WdlResampler _rs;
        float[] _stereo = new float[0];
        float[] _out = new float[0];

        public StreamConverter(int inRate, int inChannels, int outRate)
        {
            _inRate = inRate; _inChannels = Math.Max(1, inChannels); _outRate = outRate;
            if (inRate != outRate)
            {
                _rs = new WdlResampler();
                _rs.SetMode(true, 2, false);
                _rs.SetFilterParms();
                _rs.SetFeedMode(true); // wir geben Eingang vor
                _rs.SetRates(inRate, outRate);
            }
        }

        /// <summary>Konvertiert <paramref name="frames"/> Frames; Rückgabe = Puffer und Anzahl Float-Werte (Stereo).</summary>
        public float[] Convert(float[] input, int frames, out int outCount)
        {
            if (_stereo.Length < frames * 2) _stereo = new float[frames * 2];
            for (int f = 0; f < frames; f++)
            {
                if (_inChannels == 1) { _stereo[f * 2] = _stereo[f * 2 + 1] = input[f]; }
                else { _stereo[f * 2] = input[f * _inChannels]; _stereo[f * 2 + 1] = input[f * _inChannels + 1]; }
            }
            if (_rs == null) { outCount = frames * 2; return _stereo; }
            int need = _rs.ResamplePrepare(frames, 2, out var inBuf, out var inOff);
            Array.Copy(_stereo, 0, inBuf, inOff, Math.Min(need, frames) * 2);
            int maxOut = (int)((long)frames * _outRate / _inRate) + 64;
            if (_out.Length < maxOut * 2) _out = new float[maxOut * 2];
            int got = _rs.ResampleOut(_out, 0, Math.Min(need, frames), maxOut, 2);
            outCount = got * 2;
            return _out;
        }

        /// <summary>Rohdaten eines Aufnahmegeräts (16/24/32-bit PCM oder Float) → Float.</summary>
        public static float[] ToFloat(byte[] data, int bytes, WaveFormat wf, ref float[] scratch, out int samples)
        {
            int bps = wf.BitsPerSample / 8;
            samples = bytes / bps;
            if (scratch == null || scratch.Length < samples) scratch = new float[samples];
            bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (wf.Encoding == WaveFormatEncoding.Extensible && wf.BitsPerSample == 32 && IsFloatExtensible(wf));
            if (isFloat) Buffer.BlockCopy(data, 0, scratch, 0, samples * 4);
            else if (bps == 2) for (int i = 0; i < samples; i++) scratch[i] = BitConverter.ToInt16(data, i * 2) / 32768f;
            else if (bps == 3) for (int i = 0; i < samples; i++) scratch[i] = ((data[i * 3] << 8 | data[i * 3 + 1] << 16 | data[i * 3 + 2] << 24) >> 8) / 8388608f;
            else if (bps == 4) for (int i = 0; i < samples; i++) scratch[i] = BitConverter.ToInt32(data, i * 4) / 2147483648f;
            return scratch;
        }

        static bool IsFloatExtensible(WaveFormat wf) =>
            wf is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
    }

    /// <summary>
    /// Automatische Pegelregelung (wie ein Sendeprozessor): misst die Kurzzeit-Lautheit (3 s, K-gewichtet nach
    /// BS.1770) und führt die Verstärkung langsam auf den Zielwert. Unter der Schwelle (Pause, Raumrauschen)
    /// bleibt die Verstärkung stehen – Stille wird nie hochgezogen. Spitzen fängt danach der Limiter ab.
    /// </summary>
    public sealed class Agc
    {
        public bool On = true;
        public double TargetLufs = -14;
        public double MaxGainDb = 12, MinGainDb = -12;
        public double GateLufs = -45;
        public double UpDbPerSec = 2, DownDbPerSec = 6;
        readonly KWeighting _kw;
        readonly int _rate;
        readonly double[] _blocks = new double[30];   // 30 × 100 ms = 3 s
        int _blockFill, _blockCount, _blockIdx, _framesInBlock;
        double _energy;
        double _gainDb;
        public double GainDb => _gainDb;
        /// <summary>Gemessene Kurzzeit-Lautheit vor der Regelung (LUFS).</summary>
        public double Loudness { get; private set; } = -70;

        public Agc(int rate) { _rate = rate; _kw = new KWeighting(rate, 2); }

        public void Process(float[] buf, int offset, int count)
        {
            if (!On) { _gainDb = 0; return; }
            int frames = count / 2;
            // Messen (vor der Verstärkung)
            _energy += _kw.Process(buf, offset, count);
            _framesInBlock += frames;
            int blockFrames = _rate / 10;
            while (_framesInBlock >= blockFrames)
            {
                // Energie anteilig dem fertigen Block zuschlagen (Puffer sind meist kleiner als 100 ms)
                _blocks[_blockIdx] = _energy / _framesInBlock;
                _blockIdx = (_blockIdx + 1) % _blocks.Length;
                if (_blockCount < _blocks.Length) _blockCount++;
                _energy = 0; _framesInBlock = 0;
            }
            double from = _gainDb;
            if (_blockCount >= 5)
            {
                double mean = 0; for (int i = 0; i < _blockCount; i++) mean += _blocks[i]; mean /= _blockCount;
                Loudness = -0.691 + 10 * Math.Log10(Math.Max(1e-12, mean));
                if (Loudness > GateLufs)
                {
                    double want = Math.Max(MinGainDb, Math.Min(MaxGainDb, TargetLufs - Loudness));
                    double dt = frames / (double)_rate;
                    _gainDb = want > _gainDb ? Math.Min(want, _gainDb + UpDbPerSec * dt) : Math.Max(want, _gainDb - DownDbPerSec * dt);
                }
            }
            // Verstärkung weich über den Puffer anwenden
            if (from == 0 && _gainDb == 0) return;
            float g0 = Gain.FromDb(from), g1 = Gain.FromDb(_gainDb);
            for (int f = 0; f < frames; f++)
            {
                float g = g0 + (g1 - g0) * f / Math.Max(1, frames);
                buf[offset + f * 2] *= g; buf[offset + f * 2 + 1] *= g;
            }
        }
    }

    /// <summary>Einfacher Spitzenbegrenzer für den Summenausgang (kein Übersteuern, wenn Musik + mehrere Mikros zusammenkommen).</summary>
    public sealed class Limiter
    {
        float _gain = 1f;
        public float Threshold = Gain.FromDb(-1);
        public double ReleaseSeconds = 0.25;
        public float Reduction => _gain;

        public void Process(float[] buf, int offset, int count, int sampleRate)
        {
            float rel = (float)(1.0 / Math.Max(1, sampleRate * ReleaseSeconds));
            for (int i = offset; i + 1 < offset + count; i += 2)
            {
                float peak = Math.Max(Math.Abs(buf[i]), Math.Abs(buf[i + 1]));
                float g = Math.Min(1f, _gain + rel);
                if (peak * g > Threshold) g = Threshold / peak;
                _gain = g;
                buf[i] *= _gain; buf[i + 1] *= _gain;
            }
        }
    }
}
