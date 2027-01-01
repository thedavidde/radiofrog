using System;
using System.IO;

namespace Radiofrog.Core
{
    /// <summary>
    /// Zeitversatz eines Senders (Soundpaket mit unterschiedlich langen Dateien). Der Sender spielt zuerst seine eigene,
    /// längere Datei („pending“); das Programm, das in der Zwischenzeit weiterläuft, wird gepuffert und danach abgespielt.
    /// Der Puffer liegt als 16-Bit-Ringpuffer in einer temporären Datei, damit auch eine Stunde Versatz keinen Arbeitsspeicher braucht.
    /// </summary>
    public sealed class SenderDelay : IDisposable
    {
        /// <summary>Längster Versatz in Sekunden; was darüber liegt, wird übersprungen (Sender holt auf).</summary>
        public const int MaxSeconds = 2 * 60 * 60;

        readonly int _rate;
        readonly long _cap;           // Frames
        FileStream _fs;
        string _path;
        long _w, _r;                  // absolut gezählte Frames
        Source _pending;
        byte[] _bytes = new byte[0];
        float[] _p = new float[0];
        readonly object _lock = new object();
        public bool Skipped { get; private set; }

        public SenderDelay(int rate) { _rate = rate; _cap = (long)rate * MaxSeconds; }

        public bool Active { get { lock (_lock) return _pending != null || _w > _r; } }

        /// <summary>Versatz, der übrig bleibt, wenn alles abgespielt ist (Sekunden).</summary>
        public double DelaySeconds
        {
            get
            {
                lock (_lock)
                {
                    double d = (_w - _r) / (double)_rate;
                    if (_pending != null) { try { d += Math.Max(0, _pending.Duration - (_pending.Stream.Position / (double)Math.Max(1, _pending.Stream.WaveFormat.AverageBytesPerSecond))); } catch { } }
                    return d;
                }
            }
        }

        /// <summary>Eine eigene Datei einschieben: sie wird sofort gespielt, das Programm läuft währenddessen in den Puffer.</summary>
        public void Insert(Source src)
        {
            lock (_lock) { _pending?.Dispose(); _pending = src; }
        }

        /// <summary>Alles verwerfen: der Sender springt zurück zum laufenden Programm.</summary>
        public void CatchUp()
        {
            lock (_lock) { _pending?.Dispose(); _pending = null; _r = _w; }
        }

        /// <summary>
        /// Audio-Thread. <paramref name="input"/> (Programm dieses Senders, nach Master/Automatik) wird hinten angehängt, null = nichts anhängen.
        /// Ausgabe: erst die eingeschobene Datei, dann der Puffer, sonst Stille. <paramref name="pendingGain"/> gleicht die eingeschobene Datei an die Summe an.
        /// </summary>
        public void Process(float[] input, int count, float[] output, float pendingGain)
        {
            lock (_lock)
            {
                if (input != null) Append(input, count);
                int got = 0;
                if (_pending != null)
                {
                    try
                    {
                        while (got < count)
                        {
                            if (_p.Length < count) _p = new float[count];
                            int n = _pending.Samples.Read(_p, 0, count - got);
                            if (n <= 0) break;
                            for (int i = 0; i < n; i++) output[got + i] = _p[i] * pendingGain;
                            got += n;
                        }
                    }
                    catch { got = Math.Max(got, 0); }
                    if (got < count) { _pending.Dispose(); _pending = null; }
                }
                if (got < count) got += ReadRing(output, got, count - got);
                if (got < count) Samples.Zero(output, got, count - got);
                if (_pending == null && _w == _r) CloseFile();
            }
        }

        void Append(float[] src, int count)
        {
            if (_fs == null)
            {
                _path = Path.Combine(Path.GetTempPath(), "radiofrog-versatz-" + Guid.NewGuid().ToString("N") + ".tmp");
                _fs = new FileStream(_path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
            }
            int frames = count / 2;
            if (_w - _r + frames > _cap) { _r = _w + frames - _cap; Skipped = true; }
            if (_bytes.Length < count * 2) _bytes = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                float v = src[i]; if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                short s = (short)(v * 32767f);
                _bytes[i * 2] = (byte)s; _bytes[i * 2 + 1] = (byte)(s >> 8);
            }
            long pos = _w % _cap; int first = (int)Math.Min(frames, _cap - pos);
            _fs.Position = pos * 4; _fs.Write(_bytes, 0, first * 4);
            if (first < frames) { _fs.Position = 0; _fs.Write(_bytes, first * 4, (frames - first) * 4); }
            _w += frames;
        }

        int ReadRing(float[] dst, int offset, int want)
        {
            long avail = _w - _r; int frames = (int)Math.Min(want / 2, avail);
            if (frames <= 0 || _fs == null) return 0;
            if (_bytes.Length < frames * 4) _bytes = new byte[frames * 4];
            long pos = _r % _cap; int first = (int)Math.Min(frames, _cap - pos);
            _fs.Position = pos * 4; ReadFull(_bytes, 0, first * 4);
            if (first < frames) { _fs.Position = 0; ReadFull(_bytes, first * 4, (frames - first) * 4); }
            for (int i = 0; i < frames * 2; i++) dst[offset + i] = (short)(_bytes[i * 2] | (_bytes[i * 2 + 1] << 8)) / 32768f;
            _r += frames;
            return frames * 2;
        }

        void ReadFull(byte[] b, int o, int n) { while (n > 0) { int k = _fs.Read(b, o, n); if (k <= 0) break; o += k; n -= k; } }

        void CloseFile() { if (_fs != null) { try { _fs.Dispose(); } catch { } _fs = null; _w = _r = 0; } }

        public void Dispose() { lock (_lock) { _pending?.Dispose(); _pending = null; CloseFile(); } }
    }
}
