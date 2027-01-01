using System;
using NAudio.Dsp;

namespace Radiofrog.Core
{
    /// <summary>
    /// Rauschfilter für ein Mikrofon oder eine Gäste-Leitung (Discord, Teams, Zoom): nimmt gleichbleibendes
    /// Grundrauschen (Lüfter, Brummen, Leitungsrauschen) per Spektral-Subtraktion heraus und schließt zwischen
    /// den Worten einen weichen Gate, damit Atmen, Tastaturklappern und Mausklicks leiser werden.
    /// Arbeitet stereo (interleaved), mit ca. 6 ms Verzögerung; Stufe 0 = aus (nichts wird verändert).
    /// Grenzen: Geräusche, die GLEICHZEITIG mit der Stimme klingen, bleiben hörbar – der Filter dämpft Pausen.
    /// </summary>
    public sealed class NoiseFilter
    {
        const int N = 512, Hop = N / 2, M = 9; // FFT-Größe 512 (2^9), 50 % Überlappung
        const int Bins = N / 2 + 1;
        const float Bias = 1.6f; // Minimum der geglätteten Leistung liegt etwa so weit unter dem Mittelwert

        /// <summary>0 = aus, 1 = leicht, 2 = mittel, 3 = stark.</summary>
        public int Level;

        readonly int _rate;
        readonly float[] _win = new float[N];
        readonly Chan[] _ch = { new Chan(), new Chan() };
        readonly Complex[] _fft = new Complex[N];
        readonly float[] _q = new float[Hop]; // eine Hop-Portion je Kanal beim Auslesen
        int _inFill;                          // wie viele Frames der aktuellen Hop-Portion schon gesammelt sind
        // Gate (gemeinsam für beide Kanäle)
        double _speech = 1e-4;                // träger Pegel-Spitzenwert der Stimme (RMS, linear)
        double _gate = 1;                     // aktuelle Gate-Verstärkung
        int _hold;                            // Haltezeit nach Sprache (in Hops)

        sealed class Chan
        {
            public readonly float[] In = new float[N];      // letzte N Eingangswerte (nach vorn geschoben)
            public readonly float[] Tail = new float[Hop];  // Überlappungsrest
            public readonly float[] Noise = new float[Bins];
            public readonly float[] Smooth = new float[Bins];
            public readonly float[] Gain = new float[Bins];
            public readonly float[] Out = new float[Hop * 4];
            public int OutCount;
            public bool Primed;
        }

        // Ausgabewarteschlange pro Kanal (Frames)
        readonly float[][] _outQ = { new float[16384], new float[16384] };
        int _outLen;

        public NoiseFilter(int rate)
        {
            _rate = rate;
            for (int i = 0; i < N; i++) _win[i] = (float)Math.Sqrt(0.5 * (1 - Math.Cos(2 * Math.PI * i / N)));
            for (int c = 0; c < 2; c++) for (int k = 0; k < Bins; k++) _ch[c].Gain[k] = 1f;
            _outLen = Hop; // Vorlauf: so viele Nullen, damit nie zu wenig Ausgabe da ist (Latenz = Hop)
        }

        // Parameter je Stufe: Überschätzung des Rauschens, tiefste Abschwächung (dB), Gate-Abstand zur Stimme (dB), Gate-Tiefe (dB)
        static void Params(int level, out double over, out double floorDb, out double gateBelowDb, out double gateDepthDb)
        {
            switch (level)
            {
                case 9: over = 0; floorDb = 0; gateBelowDb = 30; gateDepthDb = 0; break; // nur Test: Durchreichen
                case 1: over = 1.0; floorDb = -9; gateBelowDb = 26; gateDepthDb = -8; break;
                case 2: over = 1.6; floorDb = -15; gateBelowDb = 18; gateDepthDb = -16; break;
                default: over = 2.2; floorDb = -24; gateBelowDb = 14; gateDepthDb = -26; break;
            }
        }

        public void Reset()
        {
            foreach (var c in _ch) { Array.Clear(c.In, 0, N); Array.Clear(c.Tail, 0, Hop); Array.Clear(c.Noise, 0, Bins); c.Primed = false; c.OutCount = 0; for (int k = 0; k < Bins; k++) c.Gain[k] = 1f; }
            _inFill = 0; _outLen = Hop; _speech = 1e-4; _gate = 1; _hold = 0;
            Array.Clear(_outQ[0], 0, _outQ[0].Length); Array.Clear(_outQ[1], 0, _outQ[1].Length);
        }

        /// <summary>Verarbeitet interleaved Stereo-Samples (count = Anzahl Werte, nicht Frames) an Ort und Stelle.</summary>
        public void Process(float[] buf, int offset, int count)
        {
            if (Level <= 0) return;
            // in Stücken, damit die Ausgabewarteschlange nie überläuft
            const int Chunk = 8192; // Frames
            for (int done = 0; done < count; done += Chunk * 2)
                ProcessChunk(buf, offset + done, Math.Min(count - done, Chunk * 2));
        }

        void ProcessChunk(float[] buf, int offset, int count)
        {
            int frames = count / 2;
            for (int f = 0; f < frames; f++)
            {
                float l = buf[offset + 2 * f], r = buf[offset + 2 * f + 1];
                if (float.IsNaN(l) || float.IsInfinity(l)) l = 0;
                if (float.IsNaN(r) || float.IsInfinity(r)) r = 0;
                // neue Werte hinten anfügen (In = N-Fenster, die ältere Hälfte steht vorn)
                _ch[0].In[Hop + _inFill] = l; _ch[1].In[Hop + _inFill] = r;
                _inFill++;
                if (_inFill == Hop) { Frame(); _inFill = 0; }
            }
            // Ausgabe: genau `frames` Frames aus der Warteschlange
            int take = Math.Min(frames, _outLen);
            for (int f = 0; f < take; f++) { buf[offset + 2 * f] = _outQ[0][f]; buf[offset + 2 * f + 1] = _outQ[1][f]; }
            for (int f = take; f < frames; f++) { buf[offset + 2 * f] = 0; buf[offset + 2 * f + 1] = 0; }
            int rest = _outLen - take;
            if (rest > 0) { Array.Copy(_outQ[0], take, _outQ[0], 0, rest); Array.Copy(_outQ[1], take, _outQ[1], 0, rest); }
            _outLen = rest;
        }

        void Frame()
        {
            Params(Level, out double over, out double floorDb, out double gateBelowDb, out double gateDepthDb);
            float gMin = (float)Math.Pow(10, floorDb / 20);
            double energy = 0;
            var tmpOut = _q;
            for (int c = 0; c < 2; c++)
            {
                var ch = _ch[c];
                for (int i = 0; i < N; i++) { _fft[i].X = ch.In[i] * _win[i]; _fft[i].Y = 0; }
                FastFourierTransform.FFT(true, M, _fft);
                for (int k = 0; k < Bins; k++)
                {
                    float p = _fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y;
                    // Rauschschätzung: Leistung zeitlich glätten, dann deren Minimum verfolgen (fällt schnell,
                    // steigt nur sehr langsam – Stimmen zählen so nicht als Rauschen). Ein Minimum liegt unter dem
                    // Mittelwert, deshalb der Ausgleichsfaktor Bias.
                    float sm = ch.Primed ? ch.Smooth[k] + (p - ch.Smooth[k]) * 0.25f : p;
                    ch.Smooth[k] = sm;
                    if (!ch.Primed || sm < ch.Noise[k]) ch.Noise[k] += (sm - ch.Noise[k]) * (ch.Primed ? 0.2f : 1f);
                    else ch.Noise[k] += (sm - ch.Noise[k]) * 0.0004f;
                    float g = p > 1e-20f ? 1f - (float)over * Bias * ch.Noise[k] / p : 1f;
                    if (g < gMin) g = gMin; else if (g > 1f) g = 1f;
                    ch.Gain[k] = g > ch.Gain[k] ? ch.Gain[k] + (g - ch.Gain[k]) * 0.6f : ch.Gain[k] + (g - ch.Gain[k]) * 0.35f;
                }
                ch.Primed = true;
                // Frequenz-Glättung gegen „Zwitschern“ (musical noise), dann anwenden
                float prev = ch.Gain[0];
                for (int k = 0; k < Bins; k++)
                {
                    float cur = ch.Gain[k], next = k + 1 < Bins ? ch.Gain[k + 1] : cur;
                    float gs = 0.25f * prev + 0.5f * cur + 0.25f * next; prev = cur;
                    _fft[k].X *= gs; _fft[k].Y *= gs;
                    if (k > 0 && k < N / 2) { _fft[N - k].X = _fft[k].X; _fft[N - k].Y = -_fft[k].Y; }
                }
                FastFourierTransform.FFT(false, M, _fft);
                for (int i = 0; i < Hop; i++)
                {
                    float o = ch.Tail[i] + _fft[i].X * _win[i];
                    ch.Out[i] = o; energy += o * o;
                    ch.Tail[i] = _fft[Hop + i].X * _win[Hop + i];
                }
                // Fenster weiterschieben: neuere Hälfte nach vorn
                Array.Copy(ch.In, Hop, ch.In, 0, Hop);
            }

            // Gate: Pegel dieser Portion gegen den trägen Sprachpegel
            double rms = Math.Sqrt(energy / (2 * Hop));
            if (rms > _speech) _speech += (rms - _speech) * 0.25;
            else _speech *= 0.99985;                      // ≈ −0,3 dB pro Sekunde
            if (_speech < 3e-3) _speech = 3e-3;           // nie unter etwa −50 dBFS absinken
            double thr = _speech * Math.Pow(10, -gateBelowDb / 20);
            bool open = rms >= thr;
            if (open) _hold = (int)(0.22 * _rate / Hop);
            else if (_hold > 0) { _hold--; open = true; }
            double target = open ? 1.0 : Math.Pow(10, gateDepthDb / 20);
            double step = target > _gate ? 0.35 : 0.04;   // schnell auf, weich zu
            double g0 = _gate; _gate += (target - _gate) * step;
            for (int c = 0; c < 2; c++)
            {
                var ch = _ch[c];
                for (int i = 0; i < Hop; i++)
                {
                    double gg = g0 + (_gate - g0) * (i + 1) / Hop;
                    _outQ[c][_outLen + i] = (float)(ch.Out[i] * gg);
                }
            }
            _outLen += Hop;
        }
    }
}
