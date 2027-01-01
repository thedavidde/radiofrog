using System;
using System.Collections.Generic;
using System.IO;

namespace Radiofrog.Core
{
    /// <summary>Laufende Wiedergabe einer Cart-Taste.</summary>
    sealed class CartVoice
    {
        public int Page, Index;
        public Source Src;
        public CartSlot Slot;
        public long Frames;
        public double Base;
        public float Fade = 1f, FadeStep;
        public bool Stopping, Done;
        public double Position(int rate) => Base + Frames / (double)rate;
    }

    /// <summary>
    /// Cartwall: Seiten zu je 64 Tasten (8×8 wie das APC-Mini-Grid), beliebig viele Carts gleichzeitig.
    /// Alle Carts laufen über einen gemeinsamen Kanal mit eigenem Fader.
    /// </summary>
    public sealed class Cartwall
    {
        readonly int _rate;
        readonly IDecoderFactory _dec;
        readonly object _lock = new object();
        readonly List<CartVoice> _voices = new List<CartVoice>();
        float[] _tmp = new float[0];

        public List<CartPage> Pages = new List<CartPage> { new CartPage { Name = "Seite 1" } };
        public int CurrentPage;
        public double Fader = 1;
        public bool Exclusive;            // nur ein Cart gleichzeitig
        public bool Pfl;                  // Carts nur vorhören statt senden
        public Loudness Loudness = new Loudness { On = false };
        public readonly Meter Meter = new Meter();
        public Ramp FaderRamp = new Ramp { Current = 1 };
        public string LastError;
        /// <summary>Wird aufgerufen, wenn ein Cart startet (für das Sendeprotokoll).</summary>
        public event Action<CartSlot> Started;

        public Cartwall(int rate, IDecoderFactory dec) { _rate = rate; _dec = dec; }

        public CartSlot Slot(int page, int index) =>
            page >= 0 && page < Pages.Count && index >= 0 && index < 64 ? Pages[page].Slots[index] : null;

        /// <summary>Cart 1…64 auf der aktuellen Seite (wie MIDI-Belegung „CARTWALL n“).</summary>
        public void Toggle(int number) => Toggle(CurrentPage, number - 1);

        public void Toggle(int page, int index)
        {
            var slot = Slot(page, index);
            if (slot == null || slot.IsEmpty) return;
            bool playing;
            lock (_lock) playing = _voices.Exists(v => v.Page == page && v.Index == index && !v.Stopping && !v.Done);
            if (playing && slot.Retrigger != "restart") Stop(page, index);
            else Start(page, index);
        }

        public void Start(int page, int index)
        {
            var slot = Slot(page, index);
            if (slot == null || slot.IsEmpty) return;
            Source src;
            try { src = new Source(_dec.Open(slot.Path), _rate); }
            catch (Exception ex) { LastError = slot.Title + ": " + ex.Message; return; }
            if (slot.Duration <= 0) slot.Duration = src.Duration;
            if (slot.CueIn > 0) src.Seek(slot.CueIn);
            lock (_lock)
            {
                foreach (var v in _voices)
                    if ((v.Page == page && v.Index == index) || Exclusive) { v.Done = true; }
                _voices.Add(new CartVoice { Page = page, Index = index, Src = src, Slot = slot, Base = slot.CueIn });
            }
            Started?.Invoke(slot);
            Collect();
        }

        /// <summary>Einzelne Datei abspielen, ohne Taste (z. B. Audio zum Werbe-Trigger).</summary>
        public void PlayFile(string path)
        {
            Source src;
            try { src = new Source(_dec.Open(path), _rate); }
            catch (Exception ex) { LastError = Path.GetFileName(path) + ": " + ex.Message; return; }
            var slot = new CartSlot { Path = path, Title = Path.GetFileNameWithoutExtension(path), Duration = src.Duration, StopFade = 0.3 };
            lock (_lock) _voices.Add(new CartVoice { Page = -1, Index = -1, Src = src, Slot = slot });
        }

        public void Stop(int page, int index, bool immediate = false)
        {
            lock (_lock)
                foreach (var v in _voices)
                    if (v.Page == page && v.Index == index) StopVoice(v, immediate);
            Collect();
        }

        public void StopAll(bool immediate = false)
        {
            lock (_lock) foreach (var v in _voices) StopVoice(v, immediate);
            Collect();
        }

        void StopVoice(CartVoice v, bool immediate)
        {
            if (immediate || v.Slot.StopFade <= 0) v.Done = true;
            else { v.Stopping = true; v.FadeStep = (float)(1.0 / (_rate * v.Slot.StopFade)); }
        }

        /// <summary>Zustand einer Taste: Restzeit und Fortschritt (für Oberfläche + APC-LEDs).</summary>
        public bool TryGetPlaying(int page, int index, out double position, out double length)
        {
            lock (_lock)
            {
                foreach (var v in _voices)
                    if (v.Page == page && v.Index == index && !v.Done)
                    {
                        position = v.Position(_rate) - v.Slot.CueIn;
                        length = (v.Slot.CueOut > 0 ? v.Slot.CueOut : v.Src.Duration) - v.Slot.CueIn;
                        return true;
                    }
            }
            position = length = 0;
            return false;
        }

        public bool AnyPlaying { get { lock (_lock) return _voices.Exists(v => !v.Done); } }

        /// <summary>Audio-Thread: Summe aller laufenden Carts.</summary>
        public int Read(float[] buf, int count)
        {
            Samples.Zero(buf, 0, count);
            bool any = false;
            lock (_lock)
            {
                if (_voices.Count == 0) return 0;
                if (_tmp.Length < count) _tmp = new float[count];
                foreach (var v in _voices)
                {
                    if (v.Done) continue;
                    any = true;
                    int got = 0;
                    for (int guard = 0; got < count && guard < 4; guard++)
                    {
                        double end = v.Slot.CueOut > 0 ? v.Slot.CueOut : double.MaxValue;
                        int want = (int)Math.Max(0, Math.Min((count - got) / 2, Math.Ceiling((end - v.Position(_rate)) * _rate))) * 2;
                        int n = 0;
                        try { if (want > 0) n = v.Src.Samples.Read(_tmp, got, want); } catch { n = 0; }
                        v.Frames += n / 2; got += n;
                        if (n > 0) continue;
                        if (v.Slot.Loop && !v.Stopping)
                        {
                            // Schleife: zurück zum Cue-In und weiterlesen
                            try { v.Src.Seek(v.Slot.CueIn); } catch { }
                            v.Frames = 0; v.Base = v.Slot.CueIn;
                            continue;
                        }
                        v.Done = true;
                        break;
                    }
                    double db = v.Slot.GainDb + Loudness.CorrectionDb(v.Slot.Lufs);
                    float g = (db != 0 ? Gain.FromDb(db) : 1f) * Gain.Fader(v.Slot.Volume);
                    for (int i = 0; i + 1 < got; i += 2)
                    {
                        if (v.Stopping) { v.Fade = Math.Max(0, v.Fade - v.FadeStep); if (v.Fade <= 0) { v.Done = true; got = i; break; } }
                        buf[i] += _tmp[i] * g * v.Fade; buf[i + 1] += _tmp[i + 1] * g * v.Fade;
                    }
                }
            }
            return any ? count : 0;
        }

        /// <summary>Beendete Carts aufräumen (außerhalb des Audio-Threads, da Dispose Zeit kosten kann).</summary>
        public void Collect()
        {
            List<Source> dispose = null;
            lock (_lock)
            {
                for (int i = _voices.Count - 1; i >= 0; i--)
                    if (_voices[i].Done) { (dispose ??= new List<Source>()).Add(_voices[i].Src); _voices.RemoveAt(i); }
            }
            if (dispose != null) foreach (var s in dispose) s.Dispose();
        }
    }
}
